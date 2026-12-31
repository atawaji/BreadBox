namespace Bread.Application.Integrations;

using System.ComponentModel;
using System.IO.Pipes;
using System.Text;
using Bread.Integrations.Protocol;
using Microsoft.Win32.SafeHandles;

/// <summary>
/// Local Windows named pipe implementation of <see cref="IExternalInputTransport"/>.
/// The listener is created when <see cref="StartAsync"/> runs (so a busy or denied pipe name
/// fails there), one server instance serves each accepted client, and every connection is
/// restricted to the current user with <see cref="PipeOptions.CurrentUserOnly"/>.
/// </summary>
public sealed class NamedPipeExternalInputTransport : IExternalInputTransport
{
    private const int BufferSize = 4096;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private readonly int _maxConnections;
    private readonly Func<string, int, NamedPipeServerStream> _listenerFactory;
    private readonly Lock _gate = new();
    private readonly List<NamedPipeExternalInputConnection> _connections = new();
    private readonly HashSet<Task> _handlers = new();

    private CancellationTokenSource? _stopCts;
    private Task? _acceptTask;
    private NamedPipeServerStream? _listener;
    private long _runToken;
    private bool _started;

    /// <summary>Creates a transport listening on <paramref name="pipeName"/>.</summary>
    /// <param name="pipeName">Local pipe name, for example from <see cref="BreadPipeName"/>.</param>
    /// <param name="maxConnections">Maximum concurrently connected clients.</param>
    public NamedPipeExternalInputTransport(
        string pipeName,
        int maxConnections = IntegrationProtocol.MaxConnections)
        : this(pipeName, maxConnections, static (name, instances) => CreatePipe(name, instances))
    {
    }

    /// <summary>Creates a transport with an explicit listener factory (used by tests to force listener failures).</summary>
    internal NamedPipeExternalInputTransport(
        string pipeName,
        int maxConnections,
        Func<string, int, NamedPipeServerStream> listenerFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConnections, 1);
        ArgumentNullException.ThrowIfNull(listenerFactory);
        PipeName = pipeName;
        _maxConnections = maxConnections;
        _listenerFactory = listenerFactory;
    }

    /// <inheritdoc />
    public string PipeName { get; }

    /// <inheritdoc />
    public event Action<Exception>? Faulted;

    /// <summary>Gets the number of handler tasks still running for accepted connections.</summary>
    internal int ActiveHandlerCount
    {
        get
        {
            lock (_gate)
            {
                return _handlers.Count;
            }
        }
    }

    /// <inheritdoc />
    public Task StartAsync(
        Func<IExternalInputConnection, CancellationToken, Task> onConnection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onConnection);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_started)
            {
                throw new InvalidOperationException("Transport is already started.");
            }

            // One instance is the accepting listener, the rest are connected clients.
            var listener = CreateListener();
            var previousCts = _stopCts;
            var run = ++_runToken;
            var runCts = new CancellationTokenSource();
            _listener = listener;
            _stopCts = runCts;
            _started = true;
            _acceptTask = AcceptLoopAsync(listener, onConnection, runCts, run);
            previousCts?.Dispose();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        CancellationTokenSource? stopCts;
        Task? acceptTask;
        NamedPipeServerStream? listener;
        NamedPipeExternalInputConnection[] connections;
        Task[] handlers;

        lock (_gate)
        {
            if (!_started)
            {
                return;
            }

            _started = false;
            _runToken++;
            stopCts = _stopCts;
            acceptTask = _acceptTask;
            listener = _listener;
            connections = _connections.ToArray();
            handlers = _handlers.ToArray();
            _stopCts = null;
            _acceptTask = null;
            _listener = null;
            _connections.Clear();
            _handlers.Clear();
        }

        try
        {
            stopCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A concurrent Fault already cancelled and disposed this run's CTS.
        }

        DisposeQuietly(listener);

        foreach (var connection in connections)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        await WaitBoundedAsync(acceptTask).ConfigureAwait(false);
        await WaitBoundedAsync(Task.WhenAll(handlers)).ConfigureAwait(false);

        stopCts?.Dispose();
    }

    private static NamedPipeServerStream CreatePipe(string pipeName, int instances)
    {
        return new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            instances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
            inBufferSize: BufferSize,
            outBufferSize: BufferSize);
    }

    private NamedPipeServerStream CreateListener()
    {
        // The extra instance is the listener itself; connected clients each hold one instance.
        return _listenerFactory(PipeName, _maxConnections + 1);
    }

    private async Task AcceptLoopAsync(
        NamedPipeServerStream firstListener,
        Func<IExternalInputConnection, CancellationToken, Task> onConnection,
        CancellationTokenSource runCts,
        long run)
    {
        var stopToken = runCts.Token;
        var listener = firstListener;
        try
        {
            while (!stopToken.IsCancellationRequested)
            {
                var current = listener;
                listener = null;
                try
                {
                    await current.WaitForConnectionAsync(stopToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
                {
                    DisposeQuietly(current);
                    break;
                }
                catch (IOException)
                {
                    // The client vanished between connect and accept; keep listening.
                    DisposeQuietly(current);
                    if (stopToken.IsCancellationRequested)
                    {
                        break;
                    }

                    listener = TryCreateListener(run, out var recreateError);
                    if (listener is null)
                    {
                        if (recreateError is not null)
                        {
                            Fault(run, runCts, recreateError);
                        }

                        break;
                    }

                    continue;
                }

                var connection = new NamedPipeExternalInputConnection(current);
                lock (_gate)
                {
                    if (!_started || run != _runToken)
                    {
                        DisposeQuietly(current);
                        break;
                    }

                    _connections.Add(connection);
                    var handlerTask = RunHandlerAsync(connection, onConnection, stopToken);
                    _handlers.Add(handlerTask);
                    _ = handlerTask.ContinueWith(
                        task => RemoveHandler(task),
                        CancellationToken.None,
                        TaskContinuationOptions.RunContinuationsAsynchronously,
                        TaskScheduler.Default);
                }

                if (stopToken.IsCancellationRequested)
                {
                    break;
                }

                listener = TryCreateListener(run, out var createError);
                if (listener is null)
                {
                    if (createError is not null)
                    {
                        Fault(run, runCts, createError);
                    }

                    break;
                }
            }
        }
        finally
        {
            DisposeQuietly(listener);
        }
    }

    private NamedPipeServerStream? TryCreateListener(long run, out Exception? error)
    {
        error = null;
        try
        {
            var listener = CreateListener();
            lock (_gate)
            {
                if (!_started || run != _runToken)
                {
                    DisposeQuietly(listener);
                    return null;
                }

                _listener = listener;
            }

            return listener;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            error = ex;
            return null;
        }
    }

    private void Fault(long run, CancellationTokenSource runCts, Exception exception)
    {
        bool faulted;
        lock (_gate)
        {
            faulted = _started && run == _runToken;
            if (faulted)
            {
                _started = false;
                _listener = null;
                if (ReferenceEquals(_stopCts, runCts))
                {
                    _stopCts = null;
                }
            }
        }

        if (!faulted)
        {
            return;
        }

        try
        {
            runCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        // StopAsync returns early once _started is cleared, so the faulted run's CTS is
        // disposed here rather than being left for the next StartAsync.
        runCts.Dispose();

        try
        {
            Faulted?.Invoke(exception);
        }
        catch (Exception)
        {
        }
    }

    private void RemoveHandler(Task task)
    {
        lock (_gate)
        {
            _handlers.Remove(task);
        }
    }

    private async Task RunHandlerAsync(
        NamedPipeExternalInputConnection connection,
        Func<IExternalInputConnection, CancellationToken, Task> onConnection,
        CancellationToken stopToken)
    {
        try
        {
            // Resolving the client identity reads and hashes the executable image, so it runs
            // off the accept loop. The bridge receives the connection only after the identity
            // (or its failure, as null) is known.
            await Task.Run(connection.ResolveIdentity).ConfigureAwait(false);
            await onConnection(connection, stopToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // A handler failure is confined to its own connection.
        }
        finally
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            lock (_gate)
            {
                _connections.Remove(connection);
            }
        }
    }

    private static async Task WaitBoundedAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }

        // Teardown must never hang on a stuck client; the bound is generous for a local pipe.
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private static void DisposeQuietly(NamedPipeServerStream? stream)
    {
        if (stream is null)
        {
            return;
        }

        try
        {
            stream.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    private sealed class NamedPipeExternalInputConnection : IExternalInputConnection
    {
        private readonly NamedPipeServerStream _stream;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly byte[] _readBuffer = new byte[BufferSize];
        private int _readStart;
        private int _readEnd;
        private int _disposed;
        private IntegrationClientIdentity? _clientIdentity;
        private SafeProcessHandle? _processHandle;

        public NamedPipeExternalInputConnection(NamedPipeServerStream stream)
        {
            _stream = stream;
        }

        public string RemoteLabel => "pipe";

        public IntegrationClientIdentity? ClientIdentity => _clientIdentity;

        /// <summary>
        /// Resolves the peer executable identity once and keeps the process handle open until
        /// the connection is disposed, so the process object behind the captured identity
        /// cannot be recycled. Any failure leaves <see cref="ClientIdentity"/> null (fail closed).
        /// </summary>
        public void ResolveIdentity()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            IntegrationClientIdentity? identity;
            SafeProcessHandle? handle;
            try
            {
                identity = ClientProcessIdentity.TryResolve(_stream.SafePipeHandle, out handle, out _);
            }
            catch (Exception)
            {
                identity = null;
                handle = null;
            }

            if (Volatile.Read(ref _disposed) != 0)
            {
                handle?.Dispose();
                return;
            }

            _clientIdentity = identity;
            _processHandle = handle;

            // DisposeAsync may have raced with the assignment above and seen no handle yet.
            if (Volatile.Read(ref _disposed) != 0)
            {
                Interlocked.Exchange(ref _processHandle, null)?.Dispose();
            }
        }

        public async Task<string?> ReadLineAsync(int maxBytes, CancellationToken cancellationToken)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            // One extra byte above the payload budget is allowed before the newline so a
            // payload of exactly maxBytes can carry its optional trailing CR.
            var rawBudget = maxBytes + 1;
            var line = new byte[maxBytes + 2];
            var lineLength = 0;

            while (true)
            {
                var pending = _readEnd - _readStart;
                if (pending > 0)
                {
                    var newline = Array.IndexOf(_readBuffer, (byte)'\n', _readStart, pending);
                    if (newline >= 0)
                    {
                        var segmentLength = newline - _readStart;
                        if (lineLength + segmentLength > rawBudget)
                        {
                            throw new IntegrationLineTooLargeException(maxBytes);
                        }

                        Buffer.BlockCopy(_readBuffer, _readStart, line, lineLength, segmentLength);
                        lineLength += segmentLength;
                        _readStart = newline + 1;
                        if (_readStart == _readEnd)
                        {
                            _readStart = 0;
                            _readEnd = 0;
                        }

                        var length = lineLength;
                        if (length > 0 && line[length - 1] == (byte)'\r')
                        {
                            length--;
                        }

                        if (length > maxBytes)
                        {
                            throw new IntegrationLineTooLargeException(maxBytes);
                        }

                        try
                        {
                            return StrictUtf8.GetString(line, 0, length);
                        }
                        catch (DecoderFallbackException ex)
                        {
                            throw new InvalidDataException("line is not valid UTF-8.", ex);
                        }
                    }

                    if (lineLength + pending > rawBudget)
                    {
                        throw new IntegrationLineTooLargeException(maxBytes);
                    }

                    Buffer.BlockCopy(_readBuffer, _readStart, line, lineLength, pending);
                    lineLength += pending;
                    _readStart = 0;
                    _readEnd = 0;
                }

                int read;
                try
                {
                    read = await _stream.ReadAsync(_readBuffer.AsMemory(0, _readBuffer.Length), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    throw new InvalidDataException("pipe read failed: " + ex.Message, ex);
                }

                if (read == 0)
                {
                    // End of stream: an unterminated partial line is discarded.
                    return null;
                }

                _readStart = 0;
                _readEnd = read;
            }
        }

        public async Task WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(line);
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(IntegrationProtocol.WriteTimeout);
                try
                {
                    await _stream.WriteAsync(bytes.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                    await _stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException("pipe write timed out.", ex);
                }
            }
            finally
            {
                try
                {
                    _writeLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // The connection was disposed while a write was in flight.
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return ValueTask.CompletedTask;
            }

            try
            {
                _stream.Dispose();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
            }

            try
            {
                _writeLock.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                Interlocked.Exchange(ref _processHandle, null)?.Dispose();
            }
            catch (Exception)
            {
            }

            return ValueTask.CompletedTask;
        }
    }
}

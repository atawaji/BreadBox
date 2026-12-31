namespace Bread.Application.Tests;

using System.Text;
using System.Threading.Channels;
using Bread.Application;
using Bread.Application.Integrations;
using Bread.Core.Profiles;
using Bread.Integrations.Protocol;

internal sealed class FakeExternalInputTransport : IExternalInputTransport
{
    private readonly object _lock = new();
    private readonly List<FakeExternalInputConnection> _connections = new();
    private CancellationTokenSource? _stopCts;

    public string PipeName { get; set; } = "Bread.Integrations.v1.0123456789abcdef";

    public Func<IExternalInputConnection, CancellationToken, Task>? OnConnection { get; private set; }

    public CancellationToken LastCancellationToken { get; private set; }

    public Exception? StartException { get; set; }

    /// <summary>When set, StartAsync signals <see cref="StartEntered"/> and waits for this gate before completing.</summary>
    public TaskCompletionSource? StartBlocker { get; set; }

    /// <summary>
    /// Optional hook invoked at the end of StartAsync after any blocker completes. Tests use
    /// it to raise a fault in the window right after the transport start returns.
    /// </summary>
    public Action? AfterStartAsync { get; set; }

    public TaskCompletionSource StartEntered { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, StopAsync signals <see cref="StopEntered"/> and waits for this gate before completing.</summary>
    public TaskCompletionSource? StopBlocker { get; set; }

    public TaskCompletionSource StopEntered { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int StartCount { get; private set; }

    public int StopCount { get; private set; }

    private readonly List<Action<Exception>> _faultHandlers = new();

    public event Action<Exception>? Faulted
    {
        add
        {
            if (value is not null)
            {
                lock (_lock)
                {
                    _faultHandlers.Add(value);
                }
            }
        }

        remove
        {
            if (value is not null)
            {
                lock (_lock)
                {
                    _faultHandlers.Remove(value);
                }
            }
        }
    }

    /// <summary>Gets the currently subscribed fault handlers (a stale one can be invoked by a test).</summary>
    public IReadOnlyList<Action<Exception>> FaultHandlers
    {
        get
        {
            lock (_lock)
            {
                return _faultHandlers.ToArray();
            }
        }
    }

    public void RaiseFaulted(Exception exception)
    {
        Action<Exception>[] handlers;
        lock (_lock)
        {
            handlers = _faultHandlers.ToArray();
        }

        foreach (var handler in handlers)
        {
            handler(exception);
        }
    }

    public IReadOnlyList<FakeExternalInputConnection> Connections
    {
        get
        {
            lock (_lock)
            {
                return _connections.ToArray();
            }
        }
    }

    public async Task StartAsync(
        Func<IExternalInputConnection, CancellationToken, Task> onConnection,
        CancellationToken cancellationToken)
    {
        Task? blocker;
        lock (_lock)
        {
            StartCount++;
            if (StartException is not null)
            {
                throw StartException;
            }

            OnConnection = onConnection;
            _stopCts = new CancellationTokenSource();
            LastCancellationToken = cancellationToken;
            blocker = StartBlocker?.Task;
        }

        StartEntered.TrySetResult();
        if (blocker is not null)
        {
            await blocker.ConfigureAwait(false);
        }

        AfterStartAsync?.Invoke();
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? blocker;
        lock (_lock)
        {
            StopCount++;
            cts = _stopCts;
            _stopCts = null;
            blocker = StopBlocker?.Task;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        StopEntered.TrySetResult();
        if (blocker is not null)
        {
            await blocker.ConfigureAwait(false);
        }
    }

    public FakeExternalInputConnection Connect() => Connect(FakeExternalInputConnection.DefaultIdentity);

    /// <summary>
    /// Connects a fake client whose resolved executable identity is <paramref name="identity"/>;
    /// pass null to simulate a peer whose identity could not be resolved.
    /// </summary>
    public FakeExternalInputConnection Connect(IntegrationClientIdentity? identity)
    {
        Func<IExternalInputConnection, CancellationToken, Task>? callback;
        CancellationToken token;
        lock (_lock)
        {
            callback = OnConnection ?? throw new InvalidOperationException("Transport is not started.");
            token = _stopCts?.Token ?? CancellationToken.None;
        }

        var connection = new FakeExternalInputConnection { ClientIdentity = identity };
        lock (_lock)
        {
            _connections.Add(connection);
        }

        connection.HandlerTask = Task.Run(() => callback(connection, token));
        return connection;
    }
}

internal sealed class FakeExternalInputConnection : IExternalInputConnection
{
    private readonly object _lock = new();
    private readonly Channel<string> _inbound = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly List<string> _outbound = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private TaskCompletionSource _signal = NewSignal();
    private int _disposed;

    /// <summary>Synthetic executable identity used by fake connections unless a test overrides it.</summary>
    public static IntegrationClientIdentity DefaultIdentity { get; } = IntegrationClientIdentity.TryCreate(
        @"C:\Fake\bread-fake-client.exe",
        new string('a', IntegrationClientIdentity.Sha256HexLength),
        123456)!;

    public IntegrationClientIdentity? ClientIdentity { get; set; } = DefaultIdentity;

    public Task HandlerTask { get; set; } = Task.CompletedTask;

    public string RemoteLabel => "fake";

    public bool Disposed => Volatile.Read(ref _disposed) != 0;

    public IReadOnlyList<string> OutboundLines
    {
        get
        {
            lock (_lock)
            {
                return _outbound.ToArray();
            }
        }
    }

    public void Enqueue(string line) => _inbound.Writer.TryWrite(line);

    public void Enqueue(IntegrationWireMessage message)
    {
        if (!IntegrationWireCodec.TryEncode(message, out var line))
        {
            throw new InvalidOperationException("Test message could not be encoded.");
        }

        Enqueue(line);
    }

    public void EnqueueRaw(string rawLine) => Enqueue(rawLine);

    public void CompleteInbound() => _inbound.Writer.TryComplete();

    public async Task<string?> ReadLineAsync(int maxBytes, CancellationToken cancellationToken)
    {
        if (Disposed)
        {
            return null;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        try
        {
            if (!await _inbound.Reader.WaitToReadAsync(linked.Token).ConfigureAwait(false))
            {
                return null;
            }

            if (!_inbound.Reader.TryRead(out var line))
            {
                return null;
            }

            if (Encoding.UTF8.GetByteCount(line) > maxBytes)
            {
                throw new IntegrationLineTooLargeException(maxBytes);
            }

            return line;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Disposed)
        {
            throw new ObjectDisposedException(nameof(FakeExternalInputConnection));
        }

        lock (_lock)
        {
            _outbound.Add(line);
            var previous = _signal;
            _signal = NewSignal();
            previous.TrySetResult();
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<IntegrationWireMessage> DecodedOutbound()
    {
        var result = new List<IntegrationWireMessage>();
        foreach (var line in OutboundLines)
        {
            if (IntegrationWireCodec.TryDecode(Encoding.UTF8.GetBytes(line), out var message, out _)
                && message is not null)
            {
                result.Add(message);
            }
        }

        return result;
    }

    public async Task<IntegrationWireMessage> WaitForOutboundAsync(
        Func<IntegrationWireMessage, bool> predicate,
        int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            foreach (var message in DecodedOutbound())
            {
                if (predicate(message))
                {
                    return message;
                }
            }

            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException(
                    "Expected outbound message not seen. Outbound: "
                    + string.Join(" | ", OutboundLines));
            }

            await WaitForChangeAsync(10).ConfigureAwait(false);
        }
    }

    public async Task WaitForOutboundCountAsync(int count, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (OutboundLines.Count < count)
        {
            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException(
                    $"Expected at least {count} outbound lines, saw {OutboundLines.Count}.");
            }

            await WaitForChangeAsync(10).ConfigureAwait(false);
        }
    }

    public async Task WaitForDisposedAsync(int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!Disposed)
        {
            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException("Connection was not disposed in time.");
            }

            await WaitForChangeAsync(10).ConfigureAwait(false);
        }
    }

    public async Task WaitForHandlerAsync(int timeoutMs = 3000)
    {
        try
        {
            await HandlerTask.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException("Connection handler did not finish in time.");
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
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _inbound.Writer.TryComplete();
        TaskCompletionSource signal;
        lock (_lock)
        {
            signal = _signal;
            _signal = NewSignal();
        }

        signal.TrySetResult();
        return ValueTask.CompletedTask;
    }

    private Task WaitForChangeAsync(int timeoutMs)
    {
        Task wait;
        lock (_lock)
        {
            wait = _signal.Task;
        }

        return Task.WhenAny(wait, Task.Delay(timeoutMs));
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _lock = new();
    private readonly List<ManualTimeEntry> _timers = new();
    private DateTimeOffset _utcNow = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _utcNow;
        }
    }

    public override long GetTimestamp()
    {
        lock (_lock)
        {
            return _utcNow.UtcTicks;
        }
    }

    /// <summary>When non-zero, the CreateTimer call with this 1-based number throws.</summary>
    public int ThrowOnCreateTimerCall { get; set; }

    public int CreatedTimerCount
    {
        get
        {
            lock (_lock)
            {
                return _timers.Count;
            }
        }
    }

    public int DisposedTimerCount
    {
        get
        {
            lock (_lock)
            {
                return _timers.Count(entry => entry.Disposed);
            }
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_lock)
        {
            var call = _timers.Count + 1;
            if (ThrowOnCreateTimerCall != 0 && call == ThrowOnCreateTimerCall)
            {
                throw new InvalidOperationException("timer creation failed (call " + call + ").");
            }

            var entry = new ManualTimeEntry(this, callback, state);
            entry.Schedule(_utcNow, dueTime, period);
            _timers.Add(entry);
            return entry;
        }
    }

    public void Advance(TimeSpan delta)
    {
        DateTimeOffset target;
        lock (_lock)
        {
            target = _utcNow + delta;
        }

        while (true)
        {
            ManualTimeEntry? next = null;
            DateTimeOffset? nextDue = null;
            lock (_lock)
            {
                foreach (var timer in _timers)
                {
                    if (timer.Disposed || timer.NextDue is null || timer.NextDue > target)
                    {
                        continue;
                    }

                    if (next is null || timer.NextDue < nextDue)
                    {
                        next = timer;
                        nextDue = timer.NextDue;
                    }
                }

                if (next is null)
                {
                    _utcNow = target;
                    break;
                }

                _utcNow = nextDue!.Value;
                next.Advance(_utcNow);
            }

            next.Fire();
        }
    }

    private sealed class ManualTimeEntry : ITimer
    {
        private readonly ManualTimeProvider _provider;
        private readonly TimerCallback _callback;
        private readonly object? _state;

        public ManualTimeEntry(ManualTimeProvider provider, TimerCallback callback, object? state)
        {
            _provider = provider;
            _callback = callback;
            _state = state;
        }

        public DateTimeOffset? NextDue { get; private set; }

        public TimeSpan Period { get; private set; }

        public bool Disposed { get; private set; }

        public void Schedule(DateTimeOffset now, TimeSpan dueTime, TimeSpan period)
        {
            Period = period;
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                NextDue = null;
                return;
            }

            NextDue = dueTime <= TimeSpan.Zero ? now : now + dueTime;
        }

        public void Advance(DateTimeOffset now)
        {
            if (Period > TimeSpan.Zero)
            {
                NextDue = now + Period;
            }
            else
            {
                NextDue = null;
            }
        }

        public void Fire()
        {
            if (!Disposed)
            {
                _callback(_state);
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (Disposed)
            {
                return false;
            }

            Schedule(_provider.GetUtcNow(), dueTime, period);
            return true;
        }

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakeIntegrationHost : IIntegrationHost
{
    private readonly object _lock = new();
    private readonly List<ApplyRecord> _applyCalls = new();
    private readonly List<string> _releaseCalls = new();
    private readonly List<string> _calls = new();
    private readonly Dictionary<string, IReadOnlyDictionary<string, double>> _applied = new(StringComparer.Ordinal);

    public sealed record ApplyRecord(
        string ClientId,
        IReadOnlyList<string> Capabilities,
        IReadOnlyDictionary<string, double> Controls);

    public Func<string, IReadOnlyCollection<string>, IReadOnlyDictionary<string, double>, IntegrationApplyResult>? ApplyHandler { get; set; }

    /// <summary>
    /// Optional release hook invoked after the release call is recorded and outside the fake's
    /// lock. Returning false fails the release without clearing the applied controls.
    /// </summary>
    public Func<string, bool>? ReleaseHandler { get; set; }

    public IntegrationApplyResult ApplyResult { get; set; } = IntegrationApplyResult.Ok;

    public IntegrationStateSnapshot Snapshot { get; set; } =
        new(true, true, false, 1, 1, 4, true);

    public IReadOnlyList<ApplyRecord> ApplyCalls
    {
        get
        {
            lock (_lock)
            {
                return _applyCalls.ToArray();
            }
        }
    }

    public IReadOnlyList<string> ReleaseCalls
    {
        get
        {
            lock (_lock)
            {
                return _releaseCalls.ToArray();
            }
        }
    }

    /// <summary>Gets every apply and release call in invocation order ("apply:id" / "release:id").</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_lock)
            {
                return _calls.ToArray();
            }
        }
    }

    public int ReleaseCallCountFor(string clientId)
    {
        lock (_lock)
        {
            return _releaseCalls.Count(id => string.Equals(id, clientId, StringComparison.Ordinal));
        }
    }

    public int ApplyCallCountFor(string clientId)
    {
        lock (_lock)
        {
            return _applyCalls.Count(call => string.Equals(call.ClientId, clientId, StringComparison.Ordinal));
        }
    }

    public IntegrationApplyResult ApplyContributorState(
        string clientId,
        IReadOnlyCollection<string> grantedCapabilities,
        IReadOnlyDictionary<string, double> controls)
    {
        lock (_lock)
        {
            _applyCalls.Add(new ApplyRecord(clientId, grantedCapabilities.ToArray(), controls.ToDictionary(pair => pair.Key, pair => pair.Value)));
            _calls.Add("apply:" + clientId);
        }

        var result = ApplyHandler?.Invoke(clientId, grantedCapabilities, controls) ?? ApplyResult;
        if (result.Applied)
        {
            lock (_lock)
            {
                _applied[clientId] = controls.ToDictionary(pair => pair.Key, pair => pair.Value);
            }
        }

        return result;
    }

    public bool ReleaseContributorState(string clientId)
    {
        lock (_lock)
        {
            _releaseCalls.Add(clientId);
            _calls.Add("release:" + clientId);
        }

        var handler = ReleaseHandler;
        if (handler is not null && !handler(clientId))
        {
            return false;
        }

        lock (_lock)
        {
            _applied.Remove(clientId);
        }

        return true;
    }

    /// <summary>Gets the controls the host currently holds for <paramref name="clientId"/>, if any.</summary>
    public IReadOnlyDictionary<string, double>? AppliedControlsFor(string clientId)
    {
        lock (_lock)
        {
            return _applied.TryGetValue(clientId, out var controls) ? controls : null;
        }
    }

    public IntegrationStateSnapshot GetIntegrationStateSnapshot()
    {
        lock (_lock)
        {
            return Snapshot;
        }
    }
}

internal sealed class ScriptedProcessSource : IRunningProcessDetailsSource
{
    private readonly object _lock = new();
    private readonly List<RunningProcessInfo> _processes = new();

    public Exception? ThrowOnGet { get; set; }

    public void SetProcesses(params RunningProcessInfo[] processes)
    {
        lock (_lock)
        {
            _processes.Clear();
            _processes.AddRange(processes);
        }
    }

    public IReadOnlyList<string> GetRunningProcessNames() => GetRunningProcesses().Select(process => process.Name).ToArray();

    public IReadOnlyList<RunningProcessInfo> GetRunningProcesses()
    {
        if (ThrowOnGet is not null)
        {
            throw ThrowOnGet;
        }

        lock (_lock)
        {
            return _processes.ToArray();
        }
    }
}

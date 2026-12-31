namespace Bread.Integrations.Client;

using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using Bread.Integrations.Protocol;

/// <summary>
/// Client for the Bread integrations host pipe (protocol version 1). One instance owns one
/// connection; after the connection ends (disconnect, denial, revocation or failure) the same
/// instance may be reconnected with <see cref="ConnectAsync"/>. By default there is no automatic
/// reconnect; set <see cref="BreadIntegrationClientOptions.AutoReconnect"/> to retry unexpected
/// transport failures in the background with exponential backoff. While the connection is
/// approved and <see cref="BreadIntegrationClientOptions.KeepAliveInterval"/> is positive, a
/// keepalive <c>ping</c> is sent periodically so a dead host is detected; disposing the client
/// sends a best-effort <c>state.release</c> before closing an approved connection.
/// The keepalive <c>ping</c> is a liveness check only: the host answers <c>pong</c>, but it does
/// not renew the host state lease (TTL 1000 ms, <see cref="IntegrationProtocol.LeaseTtlMs"/>).
/// While the caller needs control it must keep calling <see cref="SetStateAsync"/> at least once
/// per second, and again promptly after a reconnect; the state lease is not carried across
/// connections.
/// </summary>
/// <remarks>
/// All awaits use <c>ConfigureAwait(false)</c>, so no <see cref="SynchronizationContext"/> is
/// captured and the read loop never runs on the caller's UI thread. <see cref="StateChanged"/>
/// is raised on the thread that observed the change (the read loop for host-driven transitions,
/// or the caller's thread for local ones); marshal to the UI thread inside the handler if needed.
/// Every connection attempt runs in its own private connection context (transport, cancellation
/// source, read loop, sequence counter and pending requests), so a read loop from an earlier
/// connection can never tear down or mutate a newer one.
/// </remarks>
public sealed class BreadIntegrationClient : IAsyncDisposable
{
    private const string NotApprovedCode = "not-approved";
    private const string InvalidStateCode = "invalid-state";
    private const string CapabilityRequiredCode = "capability-required";
    private const string TimeoutCode = "timeout";
    private const string DisconnectedCode = "disconnected";

    private readonly BreadIntegrationClientOptions _options;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private ConnectionContext? _connection;

    private IntegrationClientState _state = IntegrationClientState.Disconnected;
    private string[] _granted = Array.Empty<string>();
    private IReadOnlyList<string> _grantedView = Array.AsReadOnly(Array.Empty<string>());
    private string? _lastErrorCode;
    private string? _lastError;
    private IntegrationBridgeStatusInfo? _bridgeStatus;
    private ApprovalPendingInfo? _pendingApproval;
    private string? _sessionId;
    private IntegrationLimits? _limits;
    private bool _handshakeCompleted;
    private int _disposed;

    // Background reconnect cycle, guarded by _gate. The generation invalidates a loop that was
    // superseded by a manual ConnectAsync, a newer cycle or DisposeAsync.
    private int _reconnectGeneration;
    private bool _reconnectLoopActive;
    private CancellationTokenSource? _reconnectCts;
    private Task? _reconnectTask;

    /// <summary>Creates a client for one connection using <paramref name="options"/>.</summary>
    /// <exception cref="ArgumentException">An option fails protocol v1 validation.</exception>
    public BreadIntegrationClient(BreadIntegrationClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    /// <summary>Raised when the connection state, the granted capabilities, the pending approval or the bridge status change.</summary>
    public event Action<BreadIntegrationClient>? StateChanged;

    /// <summary>
    /// Raised when the client enters <see cref="IntegrationClientState.Reconnecting"/>: once
    /// when an unexpected connection loss triggers auto-reconnect, and again after each failed
    /// reconnect attempt before the next backoff wait. Never raised while
    /// <see cref="BreadIntegrationClientOptions.AutoReconnect"/> is false.
    /// </summary>
    public event Action<BreadIntegrationClient>? Reconnecting;

    /// <summary>
    /// Raised after an automatic reconnect attempt finishes the handshake (<c>hello.ok</c>); the
    /// state is <see cref="IntegrationClientState.Approved"/> at that point. Never raised when
    /// <see cref="BreadIntegrationClientOptions.AutoReconnect"/> is false.
    /// </summary>
    public event Action<BreadIntegrationClient>? Reconnected;

    /// <summary>Gets the current connection state.</summary>
    public IntegrationClientState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Gets whether the connection is approved and state may be sent.</summary>
    public bool IsApproved => State == IntegrationClientState.Approved;

    /// <summary>
    /// Gets the current granted capability set as a read-only view; empty until the handshake is
    /// approved. The returned list cannot be used to mutate the client's grant set.
    /// </summary>
    public IReadOnlyList<string> GrantedCapabilities
    {
        get
        {
            lock (_gate)
            {
                return _grantedView;
            }
        }
    }

    /// <summary>Gets the last error code observed from the host or a local failure; null until one occurs.</summary>
    public string? LastErrorCode
    {
        get
        {
            lock (_gate)
            {
                return _lastErrorCode;
            }
        }
    }

    /// <summary>Gets the last error message observed from the host or a local failure; null until one occurs.</summary>
    public string? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    /// <summary>Gets the last known bridge fields from <c>hello.ok</c>, <c>bridge.status</c> or <c>state.get</c>; null until known.</summary>
    public IntegrationBridgeStatusInfo? BridgeStatus
    {
        get
        {
            lock (_gate)
            {
                return _bridgeStatus;
            }
        }
    }

    /// <summary>Gets the approval request currently waiting for the user, if any.</summary>
    public ApprovalPendingInfo? PendingApproval
    {
        get
        {
            lock (_gate)
            {
                return _pendingApproval;
            }
        }
    }

    /// <summary>
    /// Gets whether a post-handshake <c>capabilities.request</c> is waiting for approval. The
    /// flag belongs to the current connection; it is false when no connection is active.
    /// </summary>
    public bool HasPendingCapabilityRequest
    {
        get
        {
            lock (_gate)
            {
                return _connection?.HasPendingCapabilityRequest ?? false;
            }
        }
    }

    /// <summary>
    /// Gets the read loop of the current connection, if any. Test hook; not part of the public API.
    /// </summary>
    internal Task? CurrentReadLoopTask
    {
        get
        {
            lock (_gate)
            {
                return _connection?.ReadLoopTask;
            }
        }
    }

    /// <summary>
    /// Test hook invoked by sequenced writes after validation and before the write lock is
    /// taken. Null in production; not part of the public API.
    /// </summary>
    internal Func<Task>? BeforeWriteLockHook { get; set; }

    /// <summary>
    /// Connects to the host pipe, sends <c>hello</c> and waits until the handshake is approved.
    /// Returns once <c>hello.ok</c> has been received; waits through <c>approval.pending</c>
    /// until the user resolves the request (or <paramref name="ct"/> is cancelled).
    /// </summary>
    /// <exception cref="IntegrationClientException">
    /// The handshake failed: an approval denial reason (<c>denied</c>, <c>revoked</c>,
    /// <c>timeout</c>, <c>bridge-disabled</c>, <c>superseded</c>), a host error code, or
    /// <c>timeout</c>/<c>disconnected</c> for transport failures.
    /// </exception>
    /// <exception cref="InvalidOperationException">The client is already connecting, pending approval or approved.</exception>
    /// <exception cref="ObjectDisposedException">The client was disposed.</exception>
    public Task ConnectAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        _options.Validate();
        return ConnectCoreAsync(isReconnectAttempt: false, ct);
    }

    /// <summary>
    /// Runs one connection attempt. A manual call (<paramref name="isReconnectAttempt"/> false)
    /// cancels a waiting auto-reconnect cycle and connects immediately; a reconnect attempt only
    /// runs while the client is still in <see cref="IntegrationClientState.Reconnecting"/>.
    /// </summary>
    private async Task ConnectCoreAsync(bool isReconnectAttempt, CancellationToken ct)
    {
        ConnectionContext context;
        ConnectionContext? previous;
        lock (_gate)
        {
            if (!isReconnectAttempt)
            {
                if (_state is IntegrationClientState.Connecting or IntegrationClientState.PendingApproval or IntegrationClientState.Approved)
                {
                    throw new InvalidOperationException("The client is already connected or connecting.");
                }

                // An explicit ConnectAsync while auto-reconnect is waiting takes over: the loop is
                // cancelled and this attempt owns the connection. If it fails with a transient
                // error, CompleteConnection starts a fresh reconnect cycle.
                CancelReconnectLocked();
            }
            else if (_state != IntegrationClientState.Reconnecting)
            {
                throw new IntegrationClientException(DisconnectedCode, "The reconnect attempt was superseded.");
            }

            // A previous connection may still be present in a terminal state (for example after a
            // post-handshake revocation) while its read loop is unwinding. Detach it so the new
            // connection gets a fresh context; the old loop becomes stale and can no longer act.
            previous = _connection;
            _connection = null;

            SetGrantedLocked(Array.Empty<string>());
            _lastErrorCode = null;
            _lastError = null;
            _bridgeStatus = null;
            _pendingApproval = null;
            _sessionId = null;
            _limits = null;
            _handshakeCompleted = false;
            _state = IntegrationClientState.Connecting;

            context = new ConnectionContext();
            _connection = context;
        }

        if (previous is not null)
        {
            AbortContext(previous);
        }

        RaiseStateChanged();

        Stream stream;
        try
        {
            // Linked with the connection token so DisposeAsync (which completes the context
            // deliberately and cancels context.Cts) cancels an in-flight open promptly instead
            // of leaving it to run into ConnectTimeout. A stream that still arrives late is
            // caught by the stale-context check below and disposed.
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct, context.Token);
            stream = await OpenTransportAsync(connectCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CompleteConnection(context, null, null, deliberate: true);
            context.Cts.Dispose();
            throw;
        }
        catch (IntegrationClientException ex)
        {
            CompleteConnection(context, ex.ErrorCode, ex.Message, deliberate: false);
            context.Cts.Dispose();
            throw;
        }

        var stale = false;
        lock (_gate)
        {
            if (ReferenceEquals(_connection, context))
            {
                context.Attach(stream);
            }
            else
            {
                stale = true;
            }
        }

        if (stale)
        {
            stream.Dispose();
            context.Cts.Dispose();
            throw new IntegrationClientException(DisconnectedCode, "The client was disconnected while connecting.");
        }

        context.ReadLoopTask = Task.Run(() => ReadLoopAsync(context), CancellationToken.None);

        var hello = IntegrationWireMessage.Hello(
            _options.ClientId,
            _options.EffectiveClientName,
            _options.ClientVersion,
            _options.RequestedCapabilities.ToArray());

        try
        {
            await WriteMessageAsync(context, hello, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CompleteConnection(context, null, null, deliberate: true);
            throw;
        }
        catch (IntegrationClientException ex)
        {
            if (context.HandshakeTcs.Task.IsCompleted)
            {
                var outcome = await context.HandshakeTcs.Task.ConfigureAwait(false);
                throw new IntegrationClientException(
                    outcome.ErrorCode ?? ex.ErrorCode,
                    outcome.ErrorMessage ?? ex.Message,
                    ex);
            }

            throw;
        }

        HandshakeResult result;
        try
        {
            result = await context.HandshakeTcs.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CompleteConnection(context, null, null, deliberate: true);
            throw;
        }

        if (!result.Approved)
        {
            CompleteConnection(context, result.ErrorCode, result.ErrorMessage, deliberate: false);
            throw new IntegrationClientException(
                result.ErrorCode ?? DisconnectedCode,
                result.ErrorMessage ?? "The host rejected the connection.");
        }
    }

    /// <summary>
    /// Sends one <c>state.set</c> frame. The frame is validated locally against the granted
    /// capabilities before anything is written. Success has no reply; host-side rejections
    /// arrive later as <c>error</c> and are exposed through <see cref="LastErrorCode"/>.
    /// </summary>
    /// <remarks>
    /// An accepted <c>state.set</c> is what renews the host state lease (TTL 1000 ms,
    /// <see cref="IntegrationProtocol.LeaseTtlMs"/>); the keepalive <c>ping</c> does not. Callers
    /// that need control must therefore call this method at least once per second, and again
    /// promptly after a reconnect because the lease is not carried across connections. While the
    /// client is not approved (for example <see cref="IntegrationClientState.Reconnecting"/> or
    /// <see cref="IntegrationClientState.Connecting"/>) this method throws <c>not-approved</c>;
    /// skip that frame and retry once the client is approved again.
    /// </remarks>
    /// <exception cref="IntegrationClientException">
    /// <c>not-approved</c> before approval (including while reconnecting),
    /// <c>invalid-state</c> for a control the granted capabilities do not allow or a value out of
    /// range, <c>disconnected</c> when the write fails.
    /// </exception>
    public async Task SetStateAsync(IReadOnlyDictionary<string, double> controls, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(controls);

        ConnectionContext context;
        string[] granted;
        lock (_gate)
        {
            if (_state != IntegrationClientState.Approved || _connection is null)
            {
                throw new IntegrationClientException(NotApprovedCode, "The client is not approved; call ConnectAsync and wait for approval first.");
            }

            context = _connection;
            granted = _granted;
        }

        var validation = IntegrationControls.Validate(granted, controls);
        if (!validation.IsValid)
        {
            throw new IntegrationClientException(
                validation.ErrorCode ?? InvalidStateCode,
                validation.Message ?? "The state frame is invalid.");
        }

        // Copy so a caller mutating its dictionary after the call cannot change the frame in flight.
        var frame = new Dictionary<string, double>(controls.Count, StringComparer.Ordinal);
        foreach (var pair in controls)
        {
            frame.Add(pair.Key, pair.Value);
        }

        // The sequence number is allocated inside the write lock, atomically with the write, so
        // wire order and sequence order always agree even when callers race on SetStateAsync.
        await WriteStateSetAsync(context, frame, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a silent <c>state.release</c> frame when the client is approved; no-op otherwise.
    /// A disconnected failure is swallowed so callers can use this in teardown paths.
    /// </summary>
    public async Task ReleaseStateAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        ConnectionContext? context;
        lock (_gate)
        {
            context = _state == IntegrationClientState.Approved ? _connection : null;
        }

        if (context is null)
        {
            return;
        }

        try
        {
            await WriteMessageAsync(context, IntegrationWireMessage.StateRelease(), ct).ConfigureAwait(false);
        }
        catch (IntegrationClientException ex) when (string.Equals(ex.ErrorCode, DisconnectedCode, StringComparison.Ordinal))
        {
            // Best-effort teardown: the connection is already gone.
        }
    }

    /// <summary>
    /// Requests the bridge state snapshot (<c>state.get</c>). Requires an approved connection
    /// with the <c>state.read</c> capability.
    /// </summary>
    /// <exception cref="IntegrationClientException">
    /// <c>not-approved</c>, <c>capability-required</c>, a host <c>error</c> code, <c>timeout</c>
    /// when no reply arrives within <see cref="BreadIntegrationClientOptions.RequestTimeout"/>,
    /// or <c>disconnected</c> when the connection is lost.
    /// </exception>
    public async Task<IntegrationStateSnapshot> GetStateAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        ConnectionContext context;
        long id;
        TaskCompletionSource<IntegrationWireMessage> tcs;
        lock (_gate)
        {
            if (_state != IntegrationClientState.Approved || _connection is null)
            {
                throw new IntegrationClientException(NotApprovedCode, "The client is not approved; call ConnectAsync and wait for approval first.");
            }

            if (Array.IndexOf(_granted, Capabilities.StateRead) < 0)
            {
                throw new IntegrationClientException(CapabilityRequiredCode, "The state.read capability is required for state.get.");
            }

            context = _connection;
            id = Interlocked.Increment(ref context.RequestId);
            tcs = new TaskCompletionSource<IntegrationWireMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            context.Pending[id] = new PendingRequest(MessageTypes.StateGet, tcs);
        }

        try
        {
            await WriteMessageAsync(context, IntegrationWireMessage.StateGet(id), ct).ConfigureAwait(false);
            var reply = await AwaitReplyAsync(tcs, ct).ConfigureAwait(false);
            return BuildSnapshot(reply);
        }
        finally
        {
            context.Pending.TryRemove(id, out _);
        }
    }

    /// <summary>Sends <c>ping</c> and completes when the matching <c>pong</c> arrives.</summary>
    /// <exception cref="IntegrationClientException">
    /// <c>not-approved</c>, a host <c>error</c> code, <c>timeout</c> when no reply arrives within
    /// <see cref="BreadIntegrationClientOptions.RequestTimeout"/>, or <c>disconnected</c>.
    /// </exception>
    public async Task PingAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        ConnectionContext context;
        long id;
        TaskCompletionSource<IntegrationWireMessage> tcs;
        lock (_gate)
        {
            if (_state != IntegrationClientState.Approved || _connection is null)
            {
                throw new IntegrationClientException(NotApprovedCode, "The client is not approved; call ConnectAsync and wait for approval first.");
            }

            context = _connection;
            id = Interlocked.Increment(ref context.RequestId);
            tcs = new TaskCompletionSource<IntegrationWireMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            context.Pending[id] = new PendingRequest(MessageTypes.Ping, tcs);
        }

        try
        {
            await WriteMessageAsync(context, IntegrationWireMessage.Ping(id), ct).ConfigureAwait(false);
            await AwaitReplyAsync(tcs, ct).ConfigureAwait(false);
        }
        finally
        {
            context.Pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// Requests additional capabilities after the handshake (<c>capabilities.request</c>).
    /// The connection stays approved while the request is pending and
    /// <see cref="HasPendingCapabilityRequest"/> is set until the host answers. A request for
    /// capabilities the client already holds is a no-op.
    /// </summary>
    /// <exception cref="ArgumentException">The list is empty, contains an unknown capability or contains duplicates.</exception>
    /// <exception cref="IntegrationClientException"><c>not-approved</c> or <c>disconnected</c>.</exception>
    public async Task RequestCapabilitiesAsync(IReadOnlyList<string> capabilities, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(capabilities);

        if (capabilities.Count == 0)
        {
            throw new ArgumentException("At least one capability is required.", nameof(capabilities));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in capabilities)
        {
            if (!IntegrationProtocol.IsKnownCapability(capability))
            {
                throw new ArgumentException("Unknown capability '" + capability + "'.", nameof(capabilities));
            }

            if (!seen.Add(capability))
            {
                throw new ArgumentException("Duplicate capability '" + capability + "'.", nameof(capabilities));
            }
        }

        ConnectionContext context;
        lock (_gate)
        {
            if (_state != IntegrationClientState.Approved || _connection is null)
            {
                throw new IntegrationClientException(NotApprovedCode, "The client is not approved; call ConnectAsync and wait for approval first.");
            }

            var allGranted = true;
            foreach (var capability in capabilities)
            {
                if (Array.IndexOf(_granted, capability) < 0)
                {
                    allGranted = false;
                    break;
                }
            }

            if (allGranted)
            {
                return;
            }

            context = _connection;

            // The flag lives on the connection context and is set under the same lock that
            // captured it, so a later reconnect can never observe a stale write from this call.
            context.HasPendingCapabilityRequest = true;
        }

        try
        {
            await WriteMessageAsync(
                context,
                IntegrationWireMessage.CapabilitiesRequest(capabilities.ToArray()),
                ct).ConfigureAwait(false);
        }
        catch
        {
            lock (_gate)
            {
                // Only clear the flag if this connection is still the current one; a newer
                // connection has its own context and its own flag.
                if (ReferenceEquals(_connection, context))
                {
                    context.HasPendingCapabilityRequest = false;
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Closes the connection, fails pending requests and moves the state to
    /// <see cref="IntegrationClientState.Disconnected"/> when it was connected or reconnecting.
    /// When the connection is approved, a best-effort <c>state.release</c> frame is written
    /// before the pipe closes so the host drops this client's contributed controls immediately.
    /// Cancels any auto-reconnect cycle. Idempotent.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        ConnectionContext? context;
        Task? reconnectTask;
        var approved = false;
        var stateChanged = false;
        lock (_gate)
        {
            context = _connection;
            reconnectTask = _reconnectTask;
            approved = _state == IntegrationClientState.Approved;
            CancelReconnectLocked();

            // A client waiting between reconnect attempts has no connection context; still move it
            // out of Reconnecting so it does not look active after disposal.
            if (context is null && _state == IntegrationClientState.Reconnecting)
            {
                _state = IntegrationClientState.Disconnected;
                stateChanged = true;
            }
        }

        if (stateChanged)
        {
            RaiseStateChanged();
        }

        if (context is not null)
        {
            if (approved)
            {
                // Teardown is best effort: a half-dead transport may fail or time out; the write
                // timeout and the cancellation token keep disposal bounded.
                try
                {
                    using var timeout = new CancellationTokenSource(IntegrationProtocol.WriteTimeout);
                    await WriteMessageAsync(context, IntegrationWireMessage.StateRelease(), timeout.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The connection may already be gone; closing below is what matters.
                }
            }

            CompleteConnection(context, null, null, deliberate: true);
        }

        var loop = context?.ReadLoopTask;
        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The read loop is cancelled and the transport is already closed; ignore late failures.
            }
        }

        if (reconnectTask is not null)
        {
            try
            {
                await reconnectTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The reconnect loop is cancelled and bounded by ConnectTimeout; ignore late failures.
            }
        }
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private bool IsCurrent(ConnectionContext context)
    {
        lock (_gate)
        {
            return ReferenceEquals(_connection, context);
        }
    }

    private void SetGrantedLocked(string[] granted)
    {
        _granted = granted;
        _grantedView = Array.AsReadOnly(granted);
    }

    private async Task<Stream> OpenTransportAsync(CancellationToken ct)
    {
        if (_options.StreamFactory is { } factory)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_options.ConnectTimeout);
            try
            {
                return await factory(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new IntegrationClientException(TimeoutCode, "Timed out connecting to the Bread integrations host.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IntegrationClientException(DisconnectedCode, "Could not connect to the Bread integrations host.", ex);
            }
        }

        var pipe = new NamedPipeClientStream(
            ".",
            _options.EffectivePipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        var timeoutMs = (int)Math.Clamp(Math.Ceiling(_options.ConnectTimeout.TotalMilliseconds), 1, int.MaxValue);
        try
        {
            await pipe.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);
            return pipe;
        }
        catch (TimeoutException ex)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new IntegrationClientException(TimeoutCode, "Timed out connecting to the Bread integrations host.", ex);
        }
        catch (OperationCanceledException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new IntegrationClientException(DisconnectedCode, "Could not connect to the Bread integrations host.", ex);
        }
    }

    private Task WriteMessageAsync(ConnectionContext context, IntegrationWireMessage message, CancellationToken ct) =>
        WriteCoreAsync(context, _ => message, allocateSequence: false, ct);

    private Task WriteStateSetAsync(ConnectionContext context, Dictionary<string, double> controls, CancellationToken ct) =>
        WriteCoreAsync(context, seq => IntegrationWireMessage.StateSet(seq, controls), allocateSequence: true, ct);

    /// <summary>
    /// Writes one frame under <see cref="_writeLock"/>. When <paramref name="allocateSequence"/>
    /// is set the sequence number is taken from the connection's counter inside the lock, so the
    /// order of sequence numbers is exactly the order of frames on the wire. The number is
    /// consumed even if the write then fails; a failed write ends the connection, so a gap is
    /// never observable by the host. Any connection completion is triggered after the write lock
    /// has been released, so <see cref="StateChanged"/> is never raised while it is held.
    /// </summary>
    private async Task WriteCoreAsync(
        ConnectionContext context,
        Func<long, IntegrationWireMessage> buildMessage,
        bool allocateSequence,
        CancellationToken ct)
    {
        if (!IsCurrent(context))
        {
            throw new IntegrationClientException(DisconnectedCode, "The client is not connected.");
        }

        if (allocateSequence && BeforeWriteLockHook is { } hook)
        {
            await hook().ConfigureAwait(false);
        }

        var complete = false;
        string? failureCode = null;
        string? failureMessage = null;
        var deliberate = false;

        try
        {
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var stream = context.Stream;
                if (stream is null || !IsCurrent(context))
                {
                    complete = true;
                    failureCode = DisconnectedCode;
                    failureMessage = "The connection was closed before the frame could be written.";
                    throw new IntegrationClientException(failureCode, failureMessage);
                }

                var seq = allocateSequence ? context.Seq + 1 : 0;
                if (!IntegrationWireCodec.TryEncode(buildMessage(seq), out var line))
                {
                    // Local encode failure: not a transport failure, the connection stays open.
                    throw new IntegrationClientException(ErrorCodes.InvalidMessage, "The message could not be encoded within the protocol limits.");
                }

                if (allocateSequence)
                {
                    context.Seq = seq;
                }

                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(IntegrationProtocol.WriteTimeout);
                await stream.WriteAsync(bytes, timeoutCts.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                complete = true;
                deliberate = true;
                throw;
            }
            catch (OperationCanceledException)
            {
                complete = true;
                failureCode = DisconnectedCode;
                failureMessage = "Timed out writing to the host pipe.";
                throw new IntegrationClientException(DisconnectedCode, failureMessage);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or NotSupportedException)
            {
                complete = true;
                failureCode = DisconnectedCode;
                failureMessage = "The connection to the host was lost.";
                throw new IntegrationClientException(DisconnectedCode, failureMessage, ex);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        finally
        {
            if (complete)
            {
                CompleteConnection(context, failureCode, failureMessage, deliberate);
            }
        }
    }

    private async Task<IntegrationWireMessage> AwaitReplyAsync(
        TaskCompletionSource<IntegrationWireMessage> tcs,
        CancellationToken ct)
    {
        try
        {
            return await tcs.Task.WaitAsync(_options.RequestTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new IntegrationClientException(
                TimeoutCode,
                "Timed out waiting for the host reply after " + _options.RequestTimeout.TotalMilliseconds + " ms.",
                ex);
        }
    }

    private async Task ReadLoopAsync(ConnectionContext context)
    {
        var ct = context.Token;
        var reader = context.Reader!;
        string? failureCode = null;
        string? failureMessage = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    failureCode = DisconnectedCode;
                    failureMessage = "The host closed the connection.";
                    break;
                }

                if (!IsCurrent(context))
                {
                    // The connection this loop belongs to was already completed (or replaced by a
                    // reconnect); stop without touching the current connection's state.
                    break;
                }

                if (!IntegrationWireCodec.TryDecode(line, out var message, out var error))
                {
                    if (error is not null && string.Equals(error.Code, ErrorCodes.UnsupportedType, StringComparison.Ordinal))
                    {
                        // Forward compatibility: a newer host may send types this client does not know.
                        continue;
                    }

                    failureCode = error?.Code ?? ErrorCodes.InvalidMessage;
                    failureMessage = error?.Message ?? "The host sent a malformed line.";
                    break;
                }

                try
                {
                    HandleHostMessage(context, message!);
                }
                catch (HostProtocolViolationException ex)
                {
                    failureCode = ex.Code;
                    failureMessage = ex.Message;
                    break;
                }
            }
        }
        catch (IntegrationLineTooLargeException ex)
        {
            failureCode = ErrorCodes.FrameTooLarge;
            failureMessage = ex.Message;
        }
        catch (OperationCanceledException)
        {
            // Deliberate close (dispose or a failed write); CompleteConnection already recorded it.
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or NotSupportedException)
        {
            failureCode = DisconnectedCode;
            failureMessage = "The connection to the host was lost.";
        }
        catch (Exception)
        {
            failureCode = ErrorCodes.InternalError;
            failureMessage = "Unexpected failure in the client read loop.";
        }
        finally
        {
            CompleteConnection(context, failureCode, failureMessage, deliberate: failureCode is null && failureMessage is null);

            // The loop owns the connection's cancellation source once it has started.
            context.Cts.Dispose();
        }
    }

    private void HandleHostMessage(ConnectionContext context, IntegrationWireMessage message)
    {
        if (!IsCurrent(context))
        {
            return;
        }

        switch (message.Type)
        {
            case MessageTypes.HelloOk:
                HandleHelloOk(context, message);
                break;
            case MessageTypes.ApprovalPending:
                HandleApprovalPending(context, message);
                break;
            case MessageTypes.ApprovalResult:
                HandleApprovalResult(context, message);
                break;
            case MessageTypes.StateResult:
                ResolvePending(context, message.Id, message);
                break;
            case MessageTypes.Pong:
                ResolvePending(context, message.Id, message);
                break;
            case MessageTypes.BridgeStatus:
                HandleBridgeStatus(context, message);
                break;
            case MessageTypes.Error:
                HandleError(context, message);
                break;
            default:
                throw new HostProtocolViolationException(
                    ErrorCodes.InvalidMessage,
                    "Host sent message type '" + IntegrationProtocol.BoundErrorMessage(message.Type) + "', which is not a host-to-client message.");
        }
    }

    private void HandleHelloOk(ConnectionContext context, IntegrationWireMessage message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context))
            {
                return;
            }

            if (_handshakeCompleted)
            {
                throw new HostProtocolViolationException(ErrorCodes.InvalidMessage, "Host sent hello.ok twice.");
            }

            _handshakeCompleted = true;
            _sessionId = message.SessionId;
            _limits = message.Limits;
            SetGrantedLocked(message.Capabilities?.ToArray() ?? Array.Empty<string>());
            _bridgeStatus = BuildBridgeStatus(message, _bridgeStatus);
            _pendingApproval = null;
            context.HasPendingCapabilityRequest = false;
            _state = IntegrationClientState.Approved;
        }

        RaiseStateChanged();
        context.HandshakeTcs.TrySetResult(HandshakeResult.Success);
        StartKeepAliveLoop(context);
    }

    private void StartKeepAliveLoop(ConnectionContext context)
    {
        if (_options.KeepAliveInterval <= TimeSpan.Zero)
        {
            return;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context)
                || _state != IntegrationClientState.Approved
                || context.KeepAliveStarted)
            {
                return;
            }

            context.KeepAliveStarted = true;
            context.KeepAliveTask = Task.Run(() => KeepAliveLoopAsync(context));
        }
    }

    /// <summary>
    /// Sends a <c>ping</c> after each <see cref="BreadIntegrationClientOptions.KeepAliveInterval"/>
    /// while the connection is approved and waits up to
    /// <see cref="BreadIntegrationClientOptions.RequestTimeout"/> for the matching <c>pong</c>.
    /// This is a liveness check only: the host answers <c>pong</c> but the ping does not renew the
    /// host state lease, so callers must keep calling <see cref="SetStateAsync"/> at least once per
    /// second while they need control (lease TTL 1000 ms,
    /// <see cref="IntegrationProtocol.LeaseTtlMs"/>).
    /// A timeout, a host <c>error</c> answering the ping (<c>requestType = "ping"</c>) or a write
    /// failure ends the connection as a non-deliberate failure, so <c>AutoReconnect</c> can
    /// replace a connection that died silently. An unrelated host error (for example a rejected
    /// <c>state.set</c>) only records <see cref="LastErrorCode"/>/<see cref="LastError"/> and
    /// leaves the pending ping and the approved connection untouched.
    /// </summary>
    private async Task KeepAliveLoopAsync(ConnectionContext context)
    {
        var token = context.Token;
        try
        {
            while (true)
            {
                await Task.Delay(_options.KeepAliveInterval, token).ConfigureAwait(false);

                long id;
                TaskCompletionSource<IntegrationWireMessage> tcs;
                lock (_gate)
                {
                    if (!ReferenceEquals(_connection, context) || _state != IntegrationClientState.Approved)
                    {
                        return;
                    }

                    id = Interlocked.Increment(ref context.RequestId);
                    tcs = new TaskCompletionSource<IntegrationWireMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                    context.Pending[id] = new PendingRequest(MessageTypes.Ping, tcs);
                }

                try
                {
                    await WriteMessageAsync(context, IntegrationWireMessage.Ping(id), token).ConfigureAwait(false);
                    await AwaitReplyAsync(tcs, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // The connection is closing; the read loop/caller owns the completion.
                    return;
                }
                catch (IntegrationClientException ex)
                {
                    var code = string.IsNullOrEmpty(ex.ErrorCode) ? TimeoutCode : ex.ErrorCode;
                    CompleteConnection(
                        context,
                        code,
                        "The keepalive ping failed: " + ex.Message,
                        deliberate: false);
                    return;
                }
                finally
                {
                    context.Pending.TryRemove(id, out _);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Connection closed while waiting for the next keepalive tick.
        }
        catch (ObjectDisposedException)
        {
            // Connection closed while the loop was starting.
        }
    }

    private void HandleApprovalPending(ConnectionContext context, IntegrationWireMessage message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context))
            {
                return;
            }

            _pendingApproval = new ApprovalPendingInfo(
                message.RequestId ?? string.Empty,
                message.RequestedCapabilities?.ToArray() ?? Array.Empty<string>(),
                message.AlreadyGranted?.ToArray() ?? Array.Empty<string>());

            if (!_handshakeCompleted)
            {
                _state = IntegrationClientState.PendingApproval;
            }
            else
            {
                context.HasPendingCapabilityRequest = true;
            }
        }

        RaiseStateChanged();
    }

    private void HandleApprovalResult(ConnectionContext context, IntegrationWireMessage message)
    {
        if (message.Approved == true)
        {
            lock (_gate)
            {
                if (!ReferenceEquals(_connection, context))
                {
                    return;
                }

                SetGrantedLocked(message.GrantedCapabilities?.ToArray() ?? _granted);
                _pendingApproval = null;
                context.HasPendingCapabilityRequest = false;
                // State is unchanged: pre-handshake stays PendingApproval until hello.ok,
                // post-handshake stays Approved with the updated grant set.
            }

            RaiseStateChanged();
            return;
        }

        var reason = string.IsNullOrEmpty(message.Reason) ? ApprovalReasons.Denied : message.Reason!;
        var description = DescribeDenial(reason);
        var stale = false;
        TaskCompletionSource<HandshakeResult>? handshakeTcs = null;
        HandshakeResult? handshakeOutcome = null;
        List<TaskCompletionSource<IntegrationWireMessage>>? pendingToFail = null;

        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context))
            {
                stale = true;
            }
            else
            {
                _pendingApproval = null;
                context.HasPendingCapabilityRequest = false;
                _lastErrorCode = reason;
                _lastError = description;

                if (_handshakeCompleted)
                {
                    // Post-handshake denial: only a revocation ends the connection. Any other
                    // reason leaves the existing grants working and is reported through LastError.
                    if (string.Equals(reason, ApprovalReasons.Revoked, StringComparison.Ordinal))
                    {
                        _state = IntegrationClientState.Revoked;
                        SetGrantedLocked(Array.Empty<string>());
                        pendingToFail = DrainPending(context);
                    }
                }
                else
                {
                    _state = MapPreHandshakeDenial(reason);
                    handshakeTcs = context.HandshakeTcs;
                    handshakeOutcome = HandshakeResult.Fail(reason, description);
                }
            }
        }

        if (stale)
        {
            return;
        }

        if (pendingToFail is not null)
        {
            FailPending(pendingToFail, reason, description);
        }

        if (handshakeTcs is not null && handshakeOutcome is not null)
        {
            handshakeTcs.TrySetResult(handshakeOutcome);
        }

        RaiseStateChanged();
    }

    private void HandleBridgeStatus(ConnectionContext context, IntegrationWireMessage message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context))
            {
                return;
            }

            _bridgeStatus = BuildBridgeStatus(message, _bridgeStatus);
        }

        RaiseStateChanged();
    }

    private void HandleError(ConnectionContext context, IntegrationWireMessage message)
    {
        var code = string.IsNullOrEmpty(message.Code) ? ErrorCodes.InternalError : message.Code!;
        var text = message.Message ?? string.Empty;
        TaskCompletionSource<HandshakeResult>? handshakeTcs = null;
        HandshakeResult? outcome = null;
        List<TaskCompletionSource<IntegrationWireMessage>>? pendingToFail;

        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context))
            {
                return;
            }

            _lastErrorCode = code;
            _lastError = text;

            // An error clears the pending capability flag only when it answers the capability
            // request; an unrelated error (for example a rejected state.set) must not.
            if (string.Equals(message.RequestType, MessageTypes.CapabilitiesRequest, StringComparison.Ordinal))
            {
                context.HasPendingCapabilityRequest = false;
            }

            // Only pending requests for the message the host is answering fail. An unrelated
            // error (for example a rejected state.set) must not fail an in-flight keepalive
            // ping or state.get, which would tear down a healthy approved connection.
            pendingToFail = DrainPendingForError(context, message.RequestType);
            if (!_handshakeCompleted)
            {
                _state = IntegrationClientState.Failed;
                handshakeTcs = context.HandshakeTcs;
                outcome = HandshakeResult.Fail(code, text);
            }
        }

        if (pendingToFail is not null)
        {
            FailPending(pendingToFail, code, text);
        }

        if (handshakeTcs is not null && outcome is not null)
        {
            handshakeTcs.TrySetResult(outcome);
        }

        RaiseStateChanged();
    }

    private static void ResolvePending(ConnectionContext context, long? id, IntegrationWireMessage message)
    {
        if (id is null)
        {
            return;
        }

        if (context.Pending.TryRemove(id.Value, out var pending))
        {
            pending.Tcs.TrySetResult(message);
        }
    }

    private static List<TaskCompletionSource<IntegrationWireMessage>>? DrainPending(ConnectionContext context)
    {
        if (context.Pending.IsEmpty)
        {
            return null;
        }

        var drained = new List<TaskCompletionSource<IntegrationWireMessage>>();
        foreach (var key in context.Pending.Keys)
        {
            if (context.Pending.TryRemove(key, out var pending))
            {
                drained.Add(pending.Tcs);
            }
        }

        return drained;
    }

    /// <summary>
    /// Removes and returns the pending requests an <c>error</c> answering
    /// <paramref name="requestType"/> must fail. A pending request records the client message
    /// type it belongs to: an error fails only requests of that type (ordinal). An error that
    /// names no request type fails every pending request except keepalive <c>ping</c>s, so an
    /// uncorrelated error can never tear down a keepalive that is still waiting for its pong.
    /// </summary>
    private static List<TaskCompletionSource<IntegrationWireMessage>>? DrainPendingForError(
        ConnectionContext context,
        string? requestType)
    {
        if (context.Pending.IsEmpty)
        {
            return null;
        }

        var drained = new List<TaskCompletionSource<IntegrationWireMessage>>();
        foreach (var key in context.Pending.Keys)
        {
            if (!context.Pending.TryGetValue(key, out var pending))
            {
                continue;
            }

            var matches = string.IsNullOrEmpty(requestType)
                ? !string.Equals(pending.RequestType, MessageTypes.Ping, StringComparison.Ordinal)
                : string.Equals(pending.RequestType, requestType, StringComparison.Ordinal);
            if (matches && context.Pending.TryRemove(key, out var removed))
            {
                drained.Add(removed.Tcs);
            }
        }

        return drained.Count == 0 ? null : drained;
    }

    private static void FailPending(
        List<TaskCompletionSource<IntegrationWireMessage>> pending,
        string code,
        string message)
    {
        foreach (var tcs in pending)
        {
            tcs.TrySetException(new IntegrationClientException(code, message));
        }
    }

    /// <summary>
    /// Ends the connection identified by <paramref name="context"/> exactly once. Does nothing if
    /// <paramref name="context"/> is not the current connection (a stale read loop or write from
    /// an earlier connection must never tear down or mutate a newer one). Deliberate closes move
    /// a connected state to <see cref="IntegrationClientState.Disconnected"/>; failures move a
    /// connected, handshaken state to <c>Disconnected</c>, a pre-handshake state to
    /// <c>Failed</c>, and leave the terminal states <c>Denied</c>, <c>Revoked</c> and
    /// <c>Failed</c> untouched. A non-deliberate loss of a handshaken connection that already
    /// recorded a non-reconnectable failure while it stayed open (a post-handshake denial or a
    /// terminal host error such as <c>invalid-message</c>) keeps that terminal outcome: the
    /// connection moves to the matching terminal state (<c>Denied</c>, <c>Revoked</c> or
    /// <c>Failed</c>), the recorded error code/message is preserved, grants are cleared and no
    /// reconnect cycle starts.
    /// </summary>
    private void CompleteConnection(ConnectionContext context, string? failureCode, string? failureMessage, bool deliberate)
    {
        TaskCompletionSource<HandshakeResult>? handshakeTcs = null;
        HandshakeResult? handshakeOutcome = null;
        List<TaskCompletionSource<IntegrationWireMessage>>? pendingToFail;
        Stream? stream;
        CancellationTokenSource cts;
        var stateChanged = false;
        var startReconnect = false;
        var reconnectGeneration = 0;

        lock (_gate)
        {
            if (!ReferenceEquals(_connection, context))
            {
                return;
            }

            _connection = null;
            stream = context.Stream;
            cts = context.Cts;

            var previousState = _state;
            var wasHandshakeCompleted = _handshakeCompleted;
            var transitionedToFailure = false;

            if (deliberate)
            {
                if (previousState is IntegrationClientState.Connecting
                    or IntegrationClientState.PendingApproval
                    or IntegrationClientState.Approved)
                {
                    _state = IntegrationClientState.Disconnected;
                    SetGrantedLocked(Array.Empty<string>());
                    stateChanged = true;
                }
            }
            else if (previousState is IntegrationClientState.Denied
                or IntegrationClientState.Revoked
                or IntegrationClientState.Failed)
            {
                // Terminal handshake outcome already recorded; keep it.
            }
            else if (!wasHandshakeCompleted)
            {
                _state = IntegrationClientState.Failed;
                stateChanged = true;
                transitionedToFailure = true;
                _lastErrorCode = failureCode ?? DisconnectedCode;
                _lastError = failureMessage ?? "The host closed the connection before the handshake completed.";
            }
            else if (_lastErrorCode is { Length: > 0 } recordedError
                && !IsReconnectableFailure(recordedError))
            {
                // A post-handshake denial or terminal host error was recorded while the
                // connection stayed Approved. When the transport is lost after it, preserve
                // that terminal outcome instead of overwriting it with a reconnectable
                // "disconnected" failure; clear the grants and never auto-reconnect.
                _state = MapPostHandshakeTerminal(recordedError);
                SetGrantedLocked(Array.Empty<string>());
                stateChanged = true;
            }
            else
            {
                _state = IntegrationClientState.Disconnected;
                SetGrantedLocked(Array.Empty<string>());
                stateChanged = true;
                transitionedToFailure = true;
                if (failureCode is not null)
                {
                    _lastErrorCode = failureCode;
                    _lastError = failureMessage ?? "The host closed the connection.";
                }
            }

            // Only a fresh transport-level failure of this connection starts an auto-reconnect
            // cycle. Deliberate closes, terminal outcomes that were already recorded (handshake
            // denials, host errors, revocations) and non-reconnectable failure codes never do, and
            // a reconnect attempt in flight is retried by its own loop instead of nesting a new one.
            if (transitionedToFailure && ShouldAutoReconnectLocked(failureCode))
            {
                _state = IntegrationClientState.Reconnecting;
                _reconnectGeneration++;
                reconnectGeneration = _reconnectGeneration;
                _reconnectLoopActive = true;
                startReconnect = true;
                stateChanged = true;
            }

            _pendingApproval = null;
            context.HasPendingCapabilityRequest = false;
            _handshakeCompleted = false;
            pendingToFail = DrainPending(context);

            var pendingHandshake = context.HandshakeTcs;
            if (!pendingHandshake.Task.IsCompleted)
            {
                handshakeTcs = pendingHandshake;
                handshakeOutcome = deliberate
                    ? HandshakeResult.Fail(DisconnectedCode, "The connection was closed.")
                    : HandshakeResult.Fail(
                        failureCode ?? DisconnectedCode,
                        failureMessage ?? "The host closed the connection.");
            }
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed by the read loop.
        }

        try
        {
            stream?.Dispose();
        }
        catch (Exception)
        {
            // Closing a broken transport is best effort.
        }

        if (pendingToFail is not null)
        {
            FailPending(
                pendingToFail,
                deliberate ? DisconnectedCode : failureCode ?? DisconnectedCode,
                deliberate ? "The client was disconnected." : failureMessage ?? "The host closed the connection.");
        }

        if (handshakeTcs is not null && handshakeOutcome is not null)
        {
            handshakeTcs.TrySetResult(handshakeOutcome);
        }

        if (stateChanged)
        {
            RaiseStateChanged();
        }

        if (startReconnect)
        {
            // The initial Reconnecting event is raised by the loop itself, after it has actually
            // started, so a concurrent DisposeAsync (which cancels the loop before it runs) can
            // never be followed by a stray Reconnecting event.
            StartReconnectLoop(reconnectGeneration);
        }
    }

    /// <summary>Must be called under <see cref="_gate"/>. Invalidates any reconnect loop and cancels its wait.</summary>
    private void CancelReconnectLocked()
    {
        _reconnectGeneration++;
        _reconnectLoopActive = false;
        _reconnectTask = null;
        var cts = _reconnectCts;
        _reconnectCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The loop already finished and disposed its source.
            }
        }
    }

    /// <summary>Must be called under <see cref="_gate"/> and after <see cref="_connection"/> was cleared.</summary>
    private bool ShouldAutoReconnectLocked(string? failureCode) =>
        _options.AutoReconnect
        && Volatile.Read(ref _disposed) == 0
        && !_reconnectLoopActive
        && IsReconnectableFailure(failureCode);

    /// <summary>
    /// Whether a connection failure may be retried automatically. Transport failures, connect and
    /// keepalive timeouts, host capacity errors and internal errors are retried; explicit user or
    /// host decisions and malformed-protocol failures are not.
    /// </summary>
    private static bool IsReconnectableFailure(string? failureCode) => failureCode is not (
        ApprovalReasons.Denied
        or ApprovalReasons.Revoked
        or ApprovalReasons.Superseded
        or ApprovalReasons.BridgeDisabled
        or ErrorCodes.InvalidClientId
        or ErrorCodes.InvalidCapability
        or ErrorCodes.ProtocolVersion
        or ErrorCodes.InvalidMessage
        or ErrorCodes.FrameTooLarge
        or ErrorCodes.UnsupportedType
        or ErrorCodes.IdentityUnavailable
        or ErrorCodes.HelloRequired);

    /// <summary>Exponential backoff: initial × 2^failedAttempts, capped at <see cref="BreadIntegrationClientOptions.ReconnectMaxDelay"/>.</summary>
    private TimeSpan ComputeReconnectDelay(int failedAttempts)
    {
        var initial = _options.ReconnectInitialDelay.TotalMilliseconds;
        var max = _options.ReconnectMaxDelay.TotalMilliseconds;
        var factor = Math.Pow(2, Math.Min(failedAttempts, 30));
        var delay = initial * factor;
        if (double.IsNaN(delay) || delay >= max)
        {
            delay = max;
        }

        return TimeSpan.FromMilliseconds(delay);
    }

    private void StartReconnectLoop(int generation)
    {
        var cts = new CancellationTokenSource();
        lock (_gate)
        {
            if (generation != _reconnectGeneration
                || !_reconnectLoopActive
                || Volatile.Read(ref _disposed) != 0)
            {
                cts.Dispose();
                return;
            }

            _reconnectCts = cts;
            _reconnectTask = Task.Run(() => ReconnectLoopAsync(generation, cts));
        }
    }

    /// <summary>
    /// One automatic reconnect cycle. Waits the current backoff delay, then runs a connection
    /// attempt. A transient failure keeps the cycle going (state returns to
    /// <see cref="IntegrationClientState.Reconnecting"/> and <see cref="Reconnecting"/> is raised
    /// again); a permanent failure or the configured attempt limit ends the cycle. The loop exits
    /// silently when it is superseded by a manual <see cref="ConnectAsync"/>, by a newer cycle or
    /// by <see cref="DisposeAsync"/> (tracked through <see cref="_reconnectGeneration"/>).
    /// </summary>
    private async Task ReconnectLoopAsync(int generation, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            lock (_gate)
            {
                if (generation != _reconnectGeneration || Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }
            }

            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            // Raised here rather than in CompleteConnection so it is only ever raised for a loop
            // that actually started and after any concurrent DisposeAsync has cancelled it.
            RaiseReconnecting();

            var failedAttempts = 0;
            while (true)
            {
                TimeSpan delay;
                lock (_gate)
                {
                    if (generation != _reconnectGeneration || Volatile.Read(ref _disposed) != 0)
                    {
                        return;
                    }

                    delay = ComputeReconnectDelay(failedAttempts);
                }

                try
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                lock (_gate)
                {
                    if (generation != _reconnectGeneration
                        || Volatile.Read(ref _disposed) != 0
                        || _state != IntegrationClientState.Reconnecting)
                    {
                        return;
                    }
                }

                try
                {
                    await ConnectCoreAsync(isReconnectAttempt: true, ct: token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IntegrationClientException ex)
                {
                    var exhausted = false;
                    lock (_gate)
                    {
                        if (generation != _reconnectGeneration || Volatile.Read(ref _disposed) != 0)
                        {
                            return;
                        }

                        if (!IsReconnectableFailure(ex.ErrorCode))
                        {
                            // Permanent outcome (denial, revocation, protocol error): the attempt's
                            // CompleteConnection already recorded the terminal state and error.
                            return;
                        }

                        failedAttempts++;
                        if (_options.ReconnectMaxAttempts > 0 && failedAttempts >= _options.ReconnectMaxAttempts)
                        {
                            _state = IntegrationClientState.Disconnected;
                            exhausted = true;
                        }
                        else
                        {
                            _state = IntegrationClientState.Reconnecting;
                        }
                    }

                    RaiseStateChanged();
                    if (exhausted)
                    {
                        return;
                    }

                    RaiseReconnecting();
                    continue;
                }

                RaiseReconnected();
                return;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_reconnectCts, cts))
                {
                    _reconnectCts = null;
                    if (_reconnectGeneration == generation)
                    {
                        _reconnectLoopActive = false;
                    }
                }
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// Cancels and closes a connection context that is no longer current (for example a
    /// terminal connection replaced by <see cref="ConnectAsync"/> while its read loop is still
    /// unwinding). Its read loop observes the cancellation, exits and disposes its own
    /// cancellation source; its late <see cref="CompleteConnection"/> call is a no-op.
    /// </summary>
    private static void AbortContext(ConnectionContext context)
    {
        try
        {
            context.Cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed by the read loop.
        }

        try
        {
            context.Stream?.Dispose();
        }
        catch (Exception)
        {
            // Closing a broken transport is best effort.
        }
    }

    private IntegrationStateSnapshot BuildSnapshot(IntegrationWireMessage reply)
    {
        IntegrationBridgeStatusInfo? fallback;
        string[] granted;
        lock (_gate)
        {
            fallback = _bridgeStatus;
            granted = reply.GrantedCapabilities?.ToArray() ?? _granted;
        }

        return new IntegrationStateSnapshot(
            EmulationRunning: reply.EmulationRunning ?? fallback?.EmulationRunning ?? false,
            TranslationPaused: reply.TranslationPaused ?? fallback?.TranslationPaused ?? false,
            BridgeEnabled: reply.BridgeEnabled ?? fallback?.BridgeEnabled ?? false,
            LatchedSlot: reply.LatchedSlot ?? fallback?.LatchedSlot,
            SelectedSlot: reply.SelectedSlot ?? fallback?.SelectedSlot,
            SlotCount: reply.SlotCount ?? fallback?.SlotCount ?? 0,
            TargetProcessGateOpen: reply.TargetProcessGateOpen ?? fallback?.TargetProcessGateOpen ?? false,
            GrantedCapabilities: granted);
    }

    private static IntegrationBridgeStatusInfo BuildBridgeStatus(
        IntegrationWireMessage message,
        IntegrationBridgeStatusInfo? previous) =>
        new(
            message.BridgeEnabled ?? previous?.BridgeEnabled ?? false,
            message.EmulationRunning ?? previous?.EmulationRunning ?? false,
            message.TranslationPaused ?? previous?.TranslationPaused ?? false,
            message.LatchedSlot ?? previous?.LatchedSlot,
            message.SelectedSlot ?? previous?.SelectedSlot,
            message.SlotCount ?? previous?.SlotCount ?? 0,
            message.TargetProcessGateOpen ?? previous?.TargetProcessGateOpen ?? false);

    private static IntegrationClientState MapPreHandshakeDenial(string reason) => reason switch
    {
        ApprovalReasons.Denied => IntegrationClientState.Denied,
        ApprovalReasons.Revoked => IntegrationClientState.Revoked,
        _ => IntegrationClientState.Failed,
    };

    /// <summary>
    /// Maps a non-reconnectable post-handshake error code to the terminal state used when the
    /// host closes the pipe after recording it. Denial reasons other than revocation map to
    /// <c>Denied</c>; protocol, identity and other terminal error codes map to <c>Failed</c>.
    /// </summary>
    private static IntegrationClientState MapPostHandshakeTerminal(string code) => code switch
    {
        ApprovalReasons.Revoked => IntegrationClientState.Revoked,
        ApprovalReasons.Denied or ApprovalReasons.Superseded or ApprovalReasons.BridgeDisabled => IntegrationClientState.Denied,
        _ => IntegrationClientState.Failed,
    };

    private static string DescribeDenial(string reason) => reason switch
    {
        ApprovalReasons.Denied => "The capability request was denied by the user.",
        ApprovalReasons.Revoked => "Granted capabilities were revoked by the host.",
        ApprovalReasons.Timeout => "The approval request timed out.",
        ApprovalReasons.BridgeDisabled => "The host bridge was disabled before the request resolved.",
        ApprovalReasons.Superseded => "The approval request was superseded by a newer request.",
        _ => "The capability request was rejected (" + reason + ").",
    };

    private void RaiseStateChanged() => RaiseEvent(StateChanged);

    private void RaiseReconnecting() => RaiseEvent(Reconnecting);

    private void RaiseReconnected() => RaiseEvent(Reconnected);

    private void RaiseEvent(Action<BreadIntegrationClient>? handler)
    {
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((Action<BreadIntegrationClient>)subscriber)(this);
            }
            catch (Exception)
            {
                // A subscriber failure must never kill the read loop or corrupt the state machine.
            }
        }
    }

    private sealed record HandshakeResult(bool Approved, string? ErrorCode, string? ErrorMessage)
    {
        public static HandshakeResult Success { get; } = new(true, null, null);

        public static HandshakeResult Fail(string errorCode, string errorMessage) =>
            new(false, errorCode, errorMessage);
    }

    /// <summary>
    /// Everything that belongs to one connection attempt: its transport, cancellation source,
    /// read loop, handshake completion source, sequence counter and pending requests. A new
    /// context is created for every <see cref="ConnectAsync"/>; a stale context's read loop can
    /// only touch its own members.
    /// </summary>
    private sealed class ConnectionContext
    {
        public ConnectionContext()
        {
            Cts = new CancellationTokenSource();
            Token = Cts.Token;
            HandshakeTcs = new TaskCompletionSource<HandshakeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public CancellationTokenSource Cts { get; }

        public CancellationToken Token { get; }

        public TaskCompletionSource<HandshakeResult> HandshakeTcs { get; }

        /// <summary>
        /// In-flight requests keyed by request id, tagged with the client message type they belong
        /// to (<c>state.get</c> or <c>ping</c>) so an <c>error</c> only fails requests it answers.
        /// </summary>
        public ConcurrentDictionary<long, PendingRequest> Pending { get; } = new();

        public Stream? Stream { get; private set; }

        public IntegrationLineReader? Reader { get; private set; }

        public Task? ReadLoopTask { get; set; }

        /// <summary>Next <c>state.set</c> sequence number; read and written only under the client write lock.</summary>
        public long Seq { get; set; }

        /// <summary>Request id counter for <c>state.get</c> and <c>ping</c>; accessed with <see cref="Interlocked"/>.</summary>
        public long RequestId;

        /// <summary>Whether a post-handshake <c>capabilities.request</c> is pending on this connection; guarded by the client gate.</summary>
        public bool HasPendingCapabilityRequest { get; set; }

        /// <summary>Whether the keepalive loop for this connection has been started; guarded by the client gate.</summary>
        public bool KeepAliveStarted { get; set; }

        /// <summary>Keepalive loop of this connection, when enabled; test/diagnostics hook.</summary>
        public Task? KeepAliveTask { get; set; }

        public void Attach(Stream stream)
        {
            Stream = stream;
            Reader = new IntegrationLineReader(stream, IntegrationProtocol.MaxLineBytes);
        }
    }

    /// <summary>One pending request: the client message type it represents and its reply source.</summary>
    private sealed record PendingRequest(string RequestType, TaskCompletionSource<IntegrationWireMessage> Tcs);

    private sealed class HostProtocolViolationException : Exception
    {
        public HostProtocolViolationException(string code, string message)
            : base(message)
        {
            Code = code;
        }

        public string Code { get; }
    }
}

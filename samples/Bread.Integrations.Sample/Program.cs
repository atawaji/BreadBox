using System.Diagnostics;
using System.Globalization;
using System.Text;
using Bread.Integrations.Client;
using Bread.Integrations.Protocol;

return await RunAsync(args);

static async Task<int> RunAsync(string[] args)
{
    try
    {
        Console.OutputEncoding = Encoding.UTF8;
    }
    catch (IOException)
    {
        // Output is redirected to a handle that cannot change code page; keep the default.
    }

    if (!TryParseArguments(args, out var parsed, out var parseError))
    {
        return PrintUsage(parseError);
    }

    if (parsed is null)
    {
        return PrintUsage(null);
    }

    var mode = parsed.Mode;
    if (mode == "aim" && !ContainsCapability(parsed.Capabilities, Capabilities.PadAnalogRight)
        && !ContainsCapability(parsed.Capabilities, Capabilities.PadFull))
    {
        return PrintUsage("--mode aim needs --capability pad.analog.right or pad.full.");
    }

    if (mode == "state" && !ContainsCapability(parsed.Capabilities, Capabilities.StateRead))
    {
        return PrintUsage("--mode state needs --capability state.read.");
    }

    BreadIntegrationClientOptions options;
    try
    {
        options = new BreadIntegrationClientOptions
        {
            ClientId = parsed.ClientId,
            ClientName = parsed.ClientName,
            ClientVersion = typeof(BreadIntegrationClient).Assembly.GetName().Version?.ToString(),
            RequestedCapabilities = parsed.Capabilities,
            PipeName = parsed.PipeName,
            AutoReconnect = mode == "aim" && !parsed.NoAutoReconnect,
        };

        if (parsed.KeepAliveSeconds is { } keepAliveSeconds)
        {
            options.KeepAliveInterval = TimeSpan.FromSeconds(keepAliveSeconds);
        }

        // Validate before any console output so bad options fail as a usage error.
        _ = new BreadIntegrationClient(options);
    }
    catch (ArgumentException ex)
    {
        return PrintUsage(ex.Message);
    }

    using var cts = new CancellationTokenSource();
    using var monitor = new AimTerminalMonitor(cts.Token);

    await using var client = new BreadIntegrationClient(options);
    client.StateChanged += state =>
    {
        var line = "state: " + state.State;
        if (state.LastErrorCode is not null)
        {
            line += " (" + state.LastErrorCode + ": " + state.LastError + ")";
        }

        Console.WriteLine(line);
        if (state.State == IntegrationClientState.PendingApproval && state.PendingApproval is { } pending)
        {
            Console.WriteLine(
                "waiting for approval in Bread → Integrations (" + string.Join(", ", pending.RequestedCapabilities) + ")…");
        }

        monitor.Observe(state.State, state.LastErrorCode, state.LastError, options.AutoReconnect);
    };
    client.Reconnecting += _ => Console.WriteLine("reconnecting…");
    client.Reconnected += _ => Console.WriteLine("reconnected");

    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cts.Cancel();
    };

    try
    {
        Console.WriteLine("connecting as " + options.ClientId + " …");
        await client.ConnectAsync(cts.Token).ConfigureAwait(false);
        Console.WriteLine(
            "approved; capabilities: " + (client.GrantedCapabilities.Count == 0 ? "(none)" : string.Join(", ", client.GrantedCapabilities)));

        return mode switch
        {
            "aim" => await RunAimAsync(client, parsed.Hz, parsed.DurationSeconds, options.AutoReconnect, monitor, cts.Token).ConfigureAwait(false),
            "state" => await RunStateAsync(client, cts.Token).ConfigureAwait(false),
            _ => await RunPingAsync(client, cts.Token).ConfigureAwait(false),
        };
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("cancelled.");
        return 0;
    }
    catch (IntegrationClientException ex)
    {
        Console.WriteLine("error " + ex.ErrorCode + ": " + ex.Message);
        return 1;
    }
}

static async Task<int> RunAimAsync(
    BreadIntegrationClient client,
    int hz,
    int durationSeconds,
    bool autoReconnect,
    AimTerminalMonitor monitor,
    CancellationToken ct)
{
    const string NotApprovedErrorCode = "not-approved";
    const string DisconnectedErrorCode = "disconnected";

    monitor.Activate(client, autoReconnect);

    var controls = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        [Pad.RightStickX] = 0,
        [Pad.RightStickY] = 0,
    };

    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / hz));
    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, monitor.Signal);
    var startedAt = Stopwatch.GetTimestamp();
    long frames = 0;
    try
    {
        while (await timer.WaitForNextTickAsync(linkedCts.Token).ConfigureAwait(false))
        {
            if (monitor.IsTerminal)
            {
                break;
            }

            var seconds = Stopwatch.GetElapsedTime(startedAt).TotalSeconds;
            if (durationSeconds > 0 && seconds >= durationSeconds)
            {
                break;
            }

            controls[Pad.RightStickX] = Math.Round(Math.Cos(seconds) * 0.35, 4);
            controls[Pad.RightStickY] = Math.Round(Math.Sin(seconds) * 0.35, 4);
            try
            {
                await client.SetStateAsync(controls, ct).ConfigureAwait(false);
            }
            catch (IntegrationClientException ex) when (ex.ErrorCode == NotApprovedErrorCode)
            {
                // Not approved (for example reconnecting): skip this frame and keep ticking.
                continue;
            }
            catch (IntegrationClientException ex) when (ex.ErrorCode == DisconnectedErrorCode && autoReconnect)
            {
                // The write failed while auto-reconnect is active: skip this frame; the client's
                // reconnect loop re-establishes the connection and later ticks resume sending.
                continue;
            }
            catch (IntegrationClientException ex) when (ex.ErrorCode == DisconnectedErrorCode)
            {
                // Auto-reconnect is disabled, so a lost connection is terminal.
                monitor.Record(ex.ErrorCode, ex.Message);
                break;
            }

            frames++;

            if (frames % hz == 0)
            {
                Console.WriteLine("applied " + frames + " frames");
            }
        }
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C, duration elapsed or a terminal outcome recorded by the state handler:
        // handled below after the release.
    }
    finally
    {
        monitor.Deactivate();
        try
        {
            await client.ReleaseStateAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (IntegrationClientException)
        {
            // The connection is already gone; nothing to release.
        }
    }

    if (monitor.TryGetTerminal(out var errorCode, out var errorMessage))
    {
        if (string.IsNullOrEmpty(errorCode))
        {
            Console.WriteLine("disconnected: the client is no longer connected.");
        }
        else if (string.IsNullOrEmpty(errorMessage))
        {
            Console.WriteLine("error " + errorCode);
        }
        else
        {
            Console.WriteLine("error " + errorCode + ": " + errorMessage);
        }

        return 1;
    }

    Console.WriteLine("applied " + frames + " frames");
    return 0;
}

static async Task<int> RunStateAsync(BreadIntegrationClient client, CancellationToken ct)
{
    var snapshot = await client.GetStateAsync(ct).ConfigureAwait(false);
    Console.WriteLine("bridgeEnabled: " + snapshot.BridgeEnabled);
    Console.WriteLine("emulationRunning: " + snapshot.EmulationRunning);
    Console.WriteLine("translationPaused: " + snapshot.TranslationPaused);
    Console.WriteLine("latchedSlot: " + (snapshot.LatchedSlot?.ToString(CultureInfo.InvariantCulture) ?? "(none)"));
    Console.WriteLine("selectedSlot: " + (snapshot.SelectedSlot?.ToString(CultureInfo.InvariantCulture) ?? "(none)"));
    Console.WriteLine("slotCount: " + snapshot.SlotCount.ToString(CultureInfo.InvariantCulture));
    Console.WriteLine("targetProcessGateOpen: " + snapshot.TargetProcessGateOpen);
    Console.WriteLine("grantedCapabilities: " + string.Join(", ", snapshot.GrantedCapabilities));
    return 0;
}

static async Task<int> RunPingAsync(BreadIntegrationClient client, CancellationToken ct)
{
    var stopwatch = Stopwatch.StartNew();
    await client.PingAsync(ct).ConfigureAwait(false);
    stopwatch.Stop();
    Console.WriteLine("pong in " + stopwatch.Elapsed.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture) + " ms");
    return 0;
}

static bool ContainsCapability(IReadOnlyList<string> capabilities, string capability)
{
    foreach (var candidate in capabilities)
    {
        if (string.Equals(candidate, capability, StringComparison.Ordinal))
        {
            return true;
        }
    }

    return false;
}

static bool TryParseArguments(string[] args, out SampleArguments? parsed, out string? error)
{
    parsed = null;
    error = null;

    var clientId = "bread-sample";
    var clientName = "Bread Sample";
    var capabilities = new List<string>();
    var mode = "aim";
    var hz = 60;
    var durationSeconds = 0;
    string? pipeName = null;
    int? keepAliveSeconds = null;
    var noAutoReconnect = false;

    for (var index = 0; index < args.Length; index++)
    {
        var argument = args[index];
        switch (argument)
        {
            case "--help":
            case "-h":
                return true;

            case "--client-id":
                if (!TryTakeValue(args, ref index, out clientId))
                {
                    error = "--client-id needs a value.";
                    return false;
                }

                break;

            case "--client-name":
                if (!TryTakeValue(args, ref index, out clientName))
                {
                    error = "--client-name needs a value.";
                    return false;
                }

                break;

            case "--capability":
                if (!TryTakeValue(args, ref index, out var capability))
                {
                    error = "--capability needs a value.";
                    return false;
                }

                capabilities.Add(capability);
                break;

            case "--mode":
                if (!TryTakeValue(args, ref index, out var modeValue))
                {
                    error = "--mode needs a value.";
                    return false;
                }

                mode = modeValue.ToLowerInvariant();
                if (mode is not ("aim" or "state" or "ping"))
                {
                    error = "--mode must be aim, state or ping (got '" + modeValue + "').";
                    return false;
                }

                break;

            case "--hz":
                if (!TryTakeValue(args, ref index, out var hzValue)
                    || !int.TryParse(hzValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out hz))
                {
                    error = "--hz needs an integer (1-250).";
                    return false;
                }

                hz = Math.Clamp(hz, 1, 250);
                break;

            case "--duration":
                if (!TryTakeValue(args, ref index, out var durationValue)
                    || !int.TryParse(durationValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out durationSeconds)
                    || durationSeconds < 0)
                {
                    error = "--duration needs a non-negative number of seconds (0 = until Ctrl+C).";
                    return false;
                }

                break;

            case "--keepalive":
                if (!TryTakeValue(args, ref index, out var keepAliveValue)
                    || !int.TryParse(keepAliveValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var keepAliveSecondsValue)
                    || keepAliveSecondsValue < 0)
                {
                    error = "--keepalive needs a non-negative integer number of seconds (0 = disabled).";
                    return false;
                }

                keepAliveSeconds = keepAliveSecondsValue;
                break;

            case "--no-auto-reconnect":
                noAutoReconnect = true;
                break;

            case "--pipe":
                if (!TryTakeValue(args, ref index, out pipeName))
                {
                    error = "--pipe needs a value.";
                    return false;
                }

                break;

            default:
                error = "unknown argument '" + argument + "'.";
                return false;
        }
    }

    if (capabilities.Count == 0)
    {
        capabilities.Add(Capabilities.PadAnalogRight);
    }

    parsed = new SampleArguments(
        clientId,
        clientName,
        capabilities,
        mode,
        hz,
        durationSeconds,
        pipeName,
        keepAliveSeconds,
        noAutoReconnect);
    return true;
}

static bool TryTakeValue(string[] args, ref int index, out string value)
{
    if (index + 1 >= args.Length)
    {
        value = string.Empty;
        return false;
    }

    index++;
    value = args[index];
    return true;
}

static int PrintUsage(string? error)
{
    if (error is not null)
    {
        Console.Error.WriteLine("error: " + error);
    }

    Console.Error.WriteLine("Usage: Bread.Integrations.Sample [options]");
    Console.Error.WriteLine("  --client-id <id>        Client id (default bread-sample)");
    Console.Error.WriteLine("  --client-name <name>    Display name (default 'Bread Sample')");
    Console.Error.WriteLine("  --capability <cap>      Capability to request; repeatable (default pad.analog.right)");
    Console.Error.WriteLine("  --mode aim|state|ping   Run mode (default aim)");
    Console.Error.WriteLine("  --hz <1-250>            State refresh rate for aim mode (default 60)");
    Console.Error.WriteLine("  --duration <seconds>    Run time; 0 = until Ctrl+C (default 0)");
    Console.Error.WriteLine("  --keepalive <seconds>   Keepalive ping interval; 0 disables (default 15)");
    Console.Error.WriteLine("  --no-auto-reconnect     Disable automatic reconnect in aim mode");
    Console.Error.WriteLine("  --pipe <name>           Override the per-user pipe name");
    Console.Error.WriteLine("  --help                  Show this help");
    return error is null ? 0 : 2;
}

internal sealed record SampleArguments(
    string ClientId,
    string ClientName,
    IReadOnlyList<string> Capabilities,
    string Mode,
    int Hz,
    int DurationSeconds,
    string? PipeName,
    int? KeepAliveSeconds,
    bool NoAutoReconnect);

/// <summary>
/// Tracks the terminal outcome of an aim run so the send loop can stop with exit code 1 once the
/// client can no longer recover (denial, revocation, non-reconnectable failure, or a lost
/// connection that is not being retried). The client does not expose its terminal-state
/// classification, so <see cref="IsTerminalOutcome"/> and <see cref="IsReconnectableFailureCode"/>
/// mirror the client's own rules.
/// </summary>
internal sealed class AimTerminalMonitor : IDisposable
{
    private readonly object _sync = new();
    private readonly CancellationTokenSource _signal = new();
    private readonly CancellationToken _runToken;
    private bool _active;
    private bool _terminal;
    private string? _errorCode;
    private string? _errorMessage;

    public AimTerminalMonitor(CancellationToken runToken) => _runToken = runToken;

    /// <summary>Gets a token cancelled as soon as a terminal outcome is recorded.</summary>
    public CancellationToken Signal => _signal.Token;

    public bool IsTerminal
    {
        get
        {
            lock (_sync)
            {
                return _terminal;
            }
        }
    }

    /// <summary>
    /// Starts watching for terminal outcomes once the initial <c>ConnectAsync</c> has succeeded
    /// (so its own failure is reported by the outer catch, not here). The current state is checked
    /// too, so a terminal transition that raced the activation is not missed.
    /// </summary>
    public void Activate(BreadIntegrationClient client, bool autoReconnect)
    {
        lock (_sync)
        {
            _active = true;
        }

        Observe(client.State, client.LastErrorCode, client.LastError, autoReconnect);
    }

    public void Deactivate()
    {
        lock (_sync)
        {
            _active = false;
        }
    }

    /// <summary>
    /// Records a terminal outcome observed through <see cref="BreadIntegrationClient.StateChanged"/>.
    /// Ignored before <see cref="Activate"/>, after <see cref="Deactivate"/>, once cancelled
    /// (Ctrl+C) and for transient states (a reconnectable <c>Failed</c> during a reconnect attempt).
    /// </summary>
    public void Observe(IntegrationClientState state, string? lastErrorCode, string? lastError, bool autoReconnect)
    {
        if (_runToken.IsCancellationRequested || !IsTerminalOutcome(state, lastErrorCode, autoReconnect))
        {
            return;
        }

        lock (_sync)
        {
            if (!_active || _terminal)
            {
                return;
            }

            _active = false;
            _terminal = true;
            _errorCode = lastErrorCode;
            _errorMessage = lastError;
        }

        _signal.Cancel();
    }

    /// <summary>Records a terminal outcome reported directly by a failed write.</summary>
    public void Record(string? errorCode, string? errorMessage)
    {
        lock (_sync)
        {
            if (_terminal)
            {
                return;
            }

            _active = false;
            _terminal = true;
            _errorCode = errorCode;
            _errorMessage = errorMessage;
        }

        _signal.Cancel();
    }

    public bool TryGetTerminal(out string? errorCode, out string? errorMessage)
    {
        lock (_sync)
        {
            errorCode = _errorCode;
            errorMessage = _errorMessage;
            return _terminal;
        }
    }

    public void Dispose() => _signal.Dispose();

    private static bool IsTerminalOutcome(IntegrationClientState state, string? lastErrorCode, bool autoReconnect) => state switch
    {
        IntegrationClientState.Denied or IntegrationClientState.Revoked => true,
        IntegrationClientState.Failed => !(autoReconnect && IsReconnectableFailureCode(lastErrorCode)),
        IntegrationClientState.Disconnected => true,
        _ => false,
    };

    // Mirrors BreadIntegrationClient.IsReconnectableFailure (not exposed by the client): explicit
    // user/host decisions and malformed-protocol failures are permanent; transport failures,
    // timeouts, capacity and internal errors are retried.
    private static bool IsReconnectableFailureCode(string? failureCode) => failureCode is not (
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
}

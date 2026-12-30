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
        };

        // Validate before any console output so bad options fail as a usage error.
        _ = new BreadIntegrationClient(options);
    }
    catch (ArgumentException ex)
    {
        return PrintUsage(ex.Message);
    }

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
    };

    using var cts = new CancellationTokenSource();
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
            "aim" => await RunAimAsync(client, parsed.Hz, parsed.DurationSeconds, cts.Token).ConfigureAwait(false),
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
    CancellationToken ct)
{
    var controls = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        [Pad.RightStickX] = 0,
        [Pad.RightStickY] = 0,
    };

    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / hz));
    var startedAt = Stopwatch.GetTimestamp();
    long frames = 0;
    try
    {
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            var seconds = Stopwatch.GetElapsedTime(startedAt).TotalSeconds;
            if (durationSeconds > 0 && seconds >= durationSeconds)
            {
                break;
            }

            controls[Pad.RightStickX] = Math.Round(Math.Cos(seconds) * 0.35, 4);
            controls[Pad.RightStickY] = Math.Round(Math.Sin(seconds) * 0.35, 4);
            await client.SetStateAsync(controls, ct).ConfigureAwait(false);
            frames++;

            if (frames % hz == 0)
            {
                Console.WriteLine("applied " + frames + " frames");
            }
        }
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C or duration elapsed: fall through to release.
    }
    finally
    {
        try
        {
            await client.ReleaseStateAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (IntegrationClientException)
        {
            // The connection is already gone; nothing to release.
        }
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

    parsed = new SampleArguments(clientId, clientName, capabilities, mode, hz, durationSeconds, pipeName);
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
    string? PipeName);

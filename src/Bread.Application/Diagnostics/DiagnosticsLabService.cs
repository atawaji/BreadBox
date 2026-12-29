namespace Bread.Application.Diagnostics;

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Bread.Application.Logging;
using Bread.Core.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Macros;
using Microsoft.Extensions.Logging;

/// <summary>
/// Application-layer diagnostics laboratory. It samples the host into bounded,
/// already-redacted <see cref="DiagnosticsLabSnapshot"/> values, translates host events into
/// live/recorded diagnostic events and owns the opt-in <see cref="DiagnosticRecorder"/>.
/// Live events and snapshots are always available; retained history (events, queue/latency
/// samples, macro history, profile-switch history) is only collected while recording is on.
/// </summary>
public sealed class DiagnosticsLabService : IDisposable
{
    private const int MaxErrorHistory = 200;

    private readonly BreadHost _host;
    private readonly LogHub _logHub;
    private readonly DiagnosticRecorder _recorder;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<long> _timestampProvider;
    private readonly string _appVersion;
    private bool _disposed;

    public DiagnosticsLabService(
        BreadHost host,
        LogHub logHub,
        DiagnosticRecorder? recorder = null,
        Func<DateTimeOffset>? utcNow = null,
        string? appVersion = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _logHub = logHub ?? throw new ArgumentNullException(nameof(logHub));
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? DefaultAppVersion() : appVersion!;
        _timestampProvider = Stopwatch.GetTimestamp;
        _recorder = recorder ?? new DiagnosticRecorder(
            new DiagnosticRedactor(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.UserName),
            timestampProvider: _timestampProvider);

        _host.InputManager.InputActivity += OnInputActivity;
        _host.MacroRunChanged += OnMacroRunChanged;
        _host.GameProfileSwitched += OnGameProfileSwitched;
    }

    /// <summary>The opt-in bounded recorder shared with the shell for live event display.</summary>
    public DiagnosticRecorder Recorder => _recorder;

    public bool IsRecording => _recorder.IsRecording;

    public void StartRecording() => _recorder.StartRecording();

    public void StopRecording() => _recorder.StopRecording();

    public void ClearHistory() => _recorder.Clear();

    /// <summary>
    /// Captures a fresh snapshot. While recording is active this also appends one queue and
    /// one latency sample so the laboratory graphs are filled from real host counters.
    /// </summary>
    public DiagnosticsLabSnapshot Sample(bool developerMode = false)
    {
        var now = _utcNow();
        var diagnostics = _host.GetDiagnostics();
        var pipeline = diagnostics.Pipeline;
        var raw = diagnostics.RawInput;

        if (_recorder.IsRecording)
        {
            var tick = _timestampProvider();
            _recorder.RecordQueueSample(new QueueSample(
                tick,
                pipeline.CurrentQueuedEvents,
                pipeline.InputQueueCapacity,
                pipeline.MovementQueueCapacity,
                pipeline.DroppedEvents,
                pipeline.BackpressureDrops));
            _recorder.RecordLatencySample(new LatencySample(
                tick,
                pipeline.AverageCaptureToTranslationMs,
                pipeline.P95CaptureToTranslationMs,
                pipeline.AverageTranslationToOutputMs,
                pipeline.P95TranslationToOutputMs));
        }

        var rawSummary = raw is null
            ? new RawInputDiagnosticSummary(false, false, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            : new RawInputDiagnosticSummary(
                true,
                raw.IsRunning,
                raw.KeyboardCount,
                raw.MouseCount,
                raw.InputPackets,
                raw.KeyboardEvents,
                raw.MouseEvents,
                raw.DeviceChangeEvents,
                raw.DuplicateEventsFiltered,
                raw.MalformedPackets,
                raw.MouseMovementSamples);

        var pipelineSummary = new PipelineSummary(
            pipeline.IsAsyncPipeline,
            pipeline.QueuedEvents,
            pipeline.CurrentQueuedEvents,
            pipeline.ProcessedEvents,
            pipeline.DroppedEvents,
            pipeline.StuckKeyReleases,
            pipeline.PendingReconnectSlots,
            pipeline.TrackedPressedKeys,
            pipeline.ActiveMacros,
            pipeline.MacroStepsExecuted,
            pipeline.AverageCaptureToTranslationMs,
            pipeline.MaxCaptureToTranslationMs,
            pipeline.P95CaptureToTranslationMs,
            pipeline.AverageTranslationToOutputMs,
            pipeline.MaxTranslationToOutputMs,
            pipeline.P95TranslationToOutputMs,
            pipeline.QueueHighWaterMark,
            pipeline.BackpressureDrops,
            pipeline.MovementDrops,
            pipeline.ReconciledEvents,
            pipeline.InputQueueCapacity,
            pipeline.MovementQueueCapacity);

        var devices = BuildDevices();
        var outputs = BuildControllerOutputs();
        var physicalControllers = _host.GamepadInputSource?.ActiveDeviceId is null ? 0 : 1;
        var stages = BuildPipelineStages(diagnostics, rawSummary, pipelineSummary);
        var health = BuildHealthMonitors(diagnostics, rawSummary, pipelineSummary);
        var errors = BuildErrorHistory();
        var performance = BuildPerformanceMetrics(pipelineSummary);
        var compatibility = HardwareCompatibilityEvaluator.Evaluate(
            new HardwareCompatibilityInput(
                DriverReady: _host.IsVirtualControllerDriverInstalled,
                DriverDetail: null,
                InputCaptureRunning: diagnostics.InputRunning,
                KeyboardCount: rawSummary.KeyboardCount,
                MouseCount: rawSummary.MouseCount,
                PhysicalControllerCount: physicalControllers,
                MaskingAvailable: diagnostics.MaskingAvailable,
                MaskingSuspended: _host.IsMaskingSuspended,
                MaskingRuleCount: diagnostics.MaskingRuleCount,
                SlotCount: diagnostics.SlotCount,
                EmulationStarted: diagnostics.EmulationStarted),
            now);

        return new DiagnosticsLabSnapshot(
            now,
            _appVersion,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            developerMode,
            diagnostics.InputRunning,
            diagnostics.EmulationStarted,
            diagnostics.SlotCount,
            _host.IsVirtualControllerDriverInstalled,
            diagnostics.ActiveGameProfile,
            diagnostics.MaskingAvailable,
            diagnostics.MaskingRuleCount,
            _host.IsMaskingSuspended,
            rawSummary,
            pipelineSummary,
            devices,
            outputs,
            stages,
            health,
            errors,
            performance,
            compatibility,
            _recorder.Snapshot());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _host.InputManager.InputActivity -= OnInputActivity;
        _host.MacroRunChanged -= OnMacroRunChanged;
        _host.GameProfileSwitched -= OnGameProfileSwitched;
    }

    private static string DefaultAppVersion()
    {
        var assembly = typeof(DiagnosticsLabService).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational!.IndexOf('+');
            return plus > 0 ? informational[..plus] : informational;
        }

        var version = assembly.GetName().Version;
        return version is null
            ? "unknown"
            : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private void OnInputActivity(object? sender, InputEventArgs e)
    {
        if (_disposed || e.InputDevice is null)
        {
            return;
        }

        var kind = e.InputDevice.IsKeyboard ? "keyboard" : "mouse";
        var source = $"{kind} [{_recorder.Redactor.RedactDeviceKey(DeviceIdentity(e.InputDevice), kind)}]";
        var detail = e.IsDown ? "pressed" : "released";
        _recorder.Publish(
            DiagnosticCategory.Input,
            DiagnosticSeverity.Info,
            source,
            e.Key.ToString(),
            detail,
            e.Timestamp > 0 ? e.Timestamp : null);
    }

    private void OnMacroRunChanged(object? sender, MacroRunChangedEventArgs e)
    {
        if (_disposed || e.Events.Count == 0)
        {
            return;
        }

        foreach (var transition in e.Events)
        {
            var active = e.ActiveStates.FirstOrDefault(state =>
                string.Equals(state.MacroId, transition.MacroId, StringComparison.OrdinalIgnoreCase));
            var reason = transition.Reason?.ToString();
            var record = new MacroExecutionRecord(
                transition.TimestampTicks,
                transition.MacroId,
                transition.Name,
                transition.Kind.ToString(),
                reason,
                active?.StepIndex ?? -1,
                active?.StepCount ?? 0);
            _recorder.RecordMacroExecution(record);
            _recorder.Publish(
                DiagnosticCategory.Macro,
                transition.Kind == MacroSchedulerEventKind.Stopped && transition.Reason is not (null or MacroStopReason.Completed)
                    ? DiagnosticSeverity.Warning
                    : DiagnosticSeverity.Info,
                record.Name,
                record.Kind,
                reason ?? (active is null ? string.Empty : $"step {active.StepIndex + 1}/{active.StepCount}"),
                transition.TimestampTicks);
        }
    }

    private void OnGameProfileSwitched(object? sender, GameProfileSwitchedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var record = new ProfileSwitchRecord(
            e.TimestampTicks,
            e.SlotNumber,
            e.FromProfileId,
            e.FromProfileName,
            e.ToProfileId,
            e.ToProfileName,
            e.Source);
        _recorder.RecordProfileSwitch(record);
        _recorder.Publish(
            DiagnosticCategory.Profile,
            DiagnosticSeverity.Info,
            e.SlotNumber is { } slot ? $"Slot {slot}" : "All slots",
            "profile switch",
            $"{e.FromProfileName} -> {e.ToProfileName} ({e.Source})",
            e.TimestampTicks);
    }

    private static string DeviceIdentity(InputDevice device) =>
        $"{device.HardwareID}|{device.StrongName}|{device.DeviceID}";

    private List<DiagnosticsDeviceInfo> BuildDevices()
    {
        var redactor = _recorder.Redactor;
        var devices = new List<DiagnosticsDeviceInfo>();

        foreach (var keyboard in _host.InputManager.Keyboards)
        {
            if (keyboard.DeviceID == 0 && ReferenceEquals(keyboard, Keyboard.None))
            {
                continue;
            }

            devices.Add(new DiagnosticsDeviceInfo(
                redactor.RedactDeviceKey(DeviceIdentity(keyboard), "keyboard"),
                "Keyboard",
                redactor.Redact(keyboard.FriendlyName),
                "Raw Input keyboard",
                true));
        }

        foreach (var mouse in _host.InputManager.Mice)
        {
            if (mouse.DeviceID == 0 && ReferenceEquals(mouse, Mouse.None))
            {
                continue;
            }

            devices.Add(new DiagnosticsDeviceInfo(
                redactor.RedactDeviceKey(DeviceIdentity(mouse), "mouse"),
                "Mouse",
                redactor.Redact(mouse.FriendlyName),
                "Raw Input mouse",
                true));
        }

        var gamepadSource = _host.GamepadInputSource;
        if (gamepadSource?.ActiveDeviceId is { Length: > 0 } controllerId)
        {
            devices.Add(new DiagnosticsDeviceInfo(
                redactor.RedactDeviceKey(controllerId, "controller"),
                "Controller",
                "Physical XInput controller",
                "Active physical controller",
                true));
        }

        foreach (var slot in _host.EmulationManager.Slots)
        {
            devices.Add(new DiagnosticsDeviceInfo(
                redactor.RedactDeviceKey($"slot:{slot.SlotNumber}:{slot.Gamepad.FriendlyName}", "virtual"),
                "Virtual controller",
                redactor.Redact(slot.Gamepad.FriendlyName),
                $"Slot {slot.SlotNumber} — {(slot.Gamepad.IsOwned ? "plugged in" : "not plugged in")}",
                slot.Gamepad.IsOwned));
        }

        return devices;
    }

    private List<ControllerOutputSnapshot> BuildControllerOutputs()
    {
        var outputs = new List<ControllerOutputSnapshot>();
        foreach (var slot in _host.EmulationManager.Slots)
        {
            var output = slot.Output;
            var pressed = Enum.GetValues<XboxButton>()
                .Where(button => output.GetButtonState((uint)button))
                .Select(button => button.ToString())
                .ToList();
            outputs.Add(new ControllerOutputSnapshot(
                slot.SlotNumber,
                slot.Gamepad.FriendlyName,
                slot.Gamepad.IsOwned,
                pressed,
                output.GetDpadState(),
                output.GetTriggerState((uint)XboxTrigger.Left),
                output.GetTriggerState((uint)XboxTrigger.Right),
                output.GetAxisState((uint)XboxAxis.X),
                output.GetAxisState((uint)XboxAxis.Y),
                output.GetAxisState((uint)XboxAxis.Rx),
                output.GetAxisState((uint)XboxAxis.Ry)));
        }

        return outputs;
    }

    private static List<PipelineStageReading> BuildPipelineStages(
        BreadDiagnostics diagnostics,
        RawInputDiagnosticSummary raw,
        PipelineSummary pipeline)
    {
        var stages = new List<PipelineStageReading>
        {
            new(
                "1. Raw Input capture",
                diagnostics.InputRunning ? DiagnosticsStatus.Active : DiagnosticsStatus.Idle,
                diagnostics.InputRunning
                    ? $"{raw.KeyboardCount} keyboard(s), {raw.MouseCount} mouse/mice, {raw.InputPackets} packet(s), {raw.MalformedPackets} malformed"
                    : "Capture is stopped.",
                raw.InputPackets),
            new(
                "2. Bounded input queue",
                pipeline.DroppedEvents > 0 || pipeline.BackpressureDrops > 0
                    ? DiagnosticsStatus.Attention
                    : diagnostics.InputRunning ? DiagnosticsStatus.Active : DiagnosticsStatus.Idle,
                $"{pipeline.CurrentQueuedEvents}/{pipeline.InputQueueCapacity + pipeline.MovementQueueCapacity} occupied, high water {pipeline.QueueHighWaterMark}, dropped {pipeline.DroppedEvents}, backpressure {pipeline.BackpressureDrops}",
                pipeline.CurrentQueuedEvents),
            new(
                "3. Translation",
                pipeline.ProcessedEvents > 0 ? DiagnosticsStatus.Active : DiagnosticsStatus.Idle,
                $"{pipeline.ProcessedEvents} processed, {pipeline.ReconciledEvents} reconciled, {pipeline.MovementDrops} movement drops, avg {pipeline.AverageCaptureToTranslationMs:F2} ms",
                pipeline.ProcessedEvents),
            new(
                "4. Macro overlay & mapping",
                pipeline.ActiveMacros > 0 ? DiagnosticsStatus.Active : DiagnosticsStatus.Idle,
                $"{pipeline.ActiveMacros} active macro(s), {pipeline.MacroStepsExecuted} step(s) executed, {pipeline.TrackedPressedKeys} tracked key(s)",
                pipeline.ActiveMacros),
            new(
                "5. Virtual controller output",
                diagnostics.EmulationStarted ? DiagnosticsStatus.Active : DiagnosticsStatus.Idle,
                $"{diagnostics.SlotCount} slot(s), emulation {(diagnostics.EmulationStarted ? "started" : "stopped")}, avg output {pipeline.AverageTranslationToOutputMs:F2} ms",
                diagnostics.SlotCount),
        };
        return stages;
    }

    private List<HealthMonitorReading> BuildHealthMonitors(
        BreadDiagnostics diagnostics,
        RawInputDiagnosticSummary raw,
        PipelineSummary pipeline)
    {
        var redactor = _recorder.Redactor;
        var health = new List<HealthMonitorReading>
        {
            _host.IsVirtualControllerDriverInstalled
                ? new HealthMonitorReading(
                    "Virtual controller driver",
                    DiagnosticsStatus.Ok,
                    "Ready",
                    "The virtual controller backend reports the driver as ready.")
                : new HealthMonitorReading(
                    "Virtual controller driver",
                    DiagnosticsStatus.Error,
                    "Missing",
                    "Install the driver with explicit consent from Update & Install before starting emulation."),
            diagnostics.InputRunning
                ? new HealthMonitorReading(
                    "Input capture",
                    DiagnosticsStatus.Ok,
                    "Running",
                    raw.IsAvailable
                        ? $"Raw Input: {raw.Summary}"
                        : "Capture is running on a monitor without Raw Input diagnostics.")
                : new HealthMonitorReading(
                    "Input capture",
                    DiagnosticsStatus.Attention,
                    "Stopped",
                    "Start capture from Controllers to observe input."),
            diagnostics.MaskingAvailable
                ? new HealthMonitorReading(
                    "HID masking",
                    _host.IsMaskingSuspended ? DiagnosticsStatus.Attention : DiagnosticsStatus.Ok,
                    _host.IsMaskingSuspended ? "Suspended" : $"{diagnostics.MaskingRuleCount} rule(s)",
                    string.IsNullOrWhiteSpace(diagnostics.MaskingProxyPath)
                        ? "Masking adapter is available."
                        : redactor.Redact(diagnostics.MaskingProxyPath))
                : new HealthMonitorReading(
                    "HID masking",
                    DiagnosticsStatus.Unavailable,
                    "Not available",
                    "No compatible hidshim helper was found; mapping and emulation are unaffected."),
            pipeline.DroppedEvents > 0 || pipeline.BackpressureDrops > 0
                ? new HealthMonitorReading(
                    "Translation pipeline",
                    DiagnosticsStatus.Attention,
                    $"{pipeline.DroppedEvents} dropped, {pipeline.BackpressureDrops} backpressure",
                    $"Processed {pipeline.ProcessedEvents}; stuck-key releases {pipeline.StuckKeyReleases}.")
                : new HealthMonitorReading(
                    "Translation pipeline",
                    DiagnosticsStatus.Ok,
                    pipeline.IsAsyncPipeline ? "Asynchronous" : "Synchronous",
                    $"Processed {pipeline.ProcessedEvents}; pending reconnects {pipeline.PendingReconnectSlots}; stuck-key releases {pipeline.StuckKeyReleases}."),
        };
        return health;
    }

    private List<ErrorHistoryRecord> BuildErrorHistory()
    {
        var redactor = _recorder.Redactor;
        var entries = _logHub.Snapshot()
            .Where(entry => entry.Level >= LogLevel.Warning)
            .TakeLast(MaxErrorHistory)
            .Select(entry =>
            {
                var message = entry.Exception is null
                    ? entry.Message
                    : $"{entry.Message} — {entry.Exception.GetType().Name}: {entry.Exception.Message}";
                return new ErrorHistoryRecord(
                    entry.Timestamp.ToUnixTimeMilliseconds(),
                    entry.Timestamp,
                    redactor.Redact(entry.ShortCategory),
                    redactor.Redact(message),
                    entry.Level >= LogLevel.Error);
            })
            .ToList();
        return entries;
    }

    private static PerformanceMetrics BuildPerformanceMetrics(PipelineSummary pipeline)
    {
        long workingSet = 0;
        long managed = 0;
        var cpu = TimeSpan.Zero;
        var uptime = TimeSpan.Zero;
        var threads = 0;
        try
        {
            using var process = Process.GetCurrentProcess();
            workingSet = process.WorkingSet64;
            cpu = process.TotalProcessorTime;
            threads = process.Threads.Count;
            uptime = DateTime.Now - process.StartTime;
        }
        catch (Exception)
        {
            // Process counters are best-effort diagnostics; keep zeroes rather than fail sampling.
        }

        try
        {
            managed = GC.GetTotalMemory(forceFullCollection: false);
        }
        catch (Exception)
        {
        }

        return new PerformanceMetrics(
            workingSet,
            managed,
            cpu,
            uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime,
            threads,
            pipeline.ProcessedEvents,
            pipeline.DroppedEvents,
            pipeline.StuckKeyReleases,
            pipeline.AverageCaptureToTranslationMs,
            pipeline.P95CaptureToTranslationMs,
            pipeline.AverageTranslationToOutputMs,
            pipeline.P95TranslationToOutputMs);
    }
}

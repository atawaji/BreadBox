namespace Bread.Core.Diagnostics;

using System.Globalization;

/// <summary>Severity of a diagnostic event or error-history entry.</summary>
public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>Broad source category of a diagnostic event.</summary>
public enum DiagnosticCategory
{
    Input,
    Macro,
    Profile,
    Device,
    System,
    Error,
}

/// <summary>Shared status words used by health monitors, pipeline stages and compatibility findings.</summary>
public static class DiagnosticsStatus
{
    public const string Ok = "OK";
    public const string Info = "Info";
    public const string Attention = "Attention";
    public const string Unavailable = "Unavailable";
    public const string Error = "Error";
    public const string Idle = "Idle";
    public const string Active = "Active";
}

/// <summary>One redacted live or recorded diagnostic event.</summary>
public sealed record DiagnosticEvent(
    long Sequence,
    long TimestampTicks,
    DiagnosticCategory Category,
    DiagnosticSeverity Severity,
    string Source,
    string Control,
    string Detail);

/// <summary>One queue-depth observation for the utilization graph.</summary>
public sealed record QueueSample(
    long TimestampTicks,
    long PendingEvents,
    int InputCapacity,
    int MovementCapacity,
    long DroppedEvents,
    long BackpressureDrops)
{
    public int TotalCapacity => Math.Max(1, InputCapacity + MovementCapacity);

    public double Utilization => Math.Clamp((double)PendingEvents / TotalCapacity, 0d, 1d);
}

/// <summary>One latency observation for the latency graph.</summary>
public sealed record LatencySample(
    long TimestampTicks,
    double CaptureAverageMs,
    double CaptureP95Ms,
    double OutputAverageMs,
    double OutputP95Ms);

/// <summary>One recorded macro-scheduler transition.</summary>
public sealed record MacroExecutionRecord(
    long TimestampTicks,
    string MacroId,
    string Name,
    string Kind,
    string? Reason,
    int StepIndex,
    int StepCount)
{
    public string TimestampText => FormatRelative(TimestampTicks);

    public string Summary => StepIndex >= 0 && StepCount > 0
        ? $"{Name} [{MacroId}] {Kind}{(Reason is null ? string.Empty : $" ({Reason})")} — step {StepIndex + 1}/{StepCount}"
        : $"{Name} [{MacroId}] {Kind}{(Reason is null ? string.Empty : $" ({Reason})")}";

    internal static string FormatRelative(long timestampTicks)
    {
        // Stopwatch ticks are converted to a wall-clock-independent offset from zero is not useful;
        // the view model formats wall-clock time. Keep a monotonic millisecond readout here.
        var seconds = timestampTicks / (double)System.Diagnostics.Stopwatch.Frequency;
        return seconds >= 3600
            ? TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss\.fff", CultureInfo.InvariantCulture);
    }
}

/// <summary>One recorded game-profile switch.</summary>
public sealed record ProfileSwitchRecord(
    long TimestampTicks,
    uint? SlotNumber,
    string FromProfileId,
    string FromProfileName,
    string ToProfileId,
    string ToProfileName,
    string Source)
{
    public string Summary => $"{(SlotNumber is { } slot ? $"Slot {slot}: " : string.Empty)}{FromProfileName} → {ToProfileName} ({Source})";
}

/// <summary>One warning or error extracted from the bounded in-memory activity log.</summary>
public sealed record ErrorHistoryRecord(
    long TimestampTicks,
    DateTimeOffset TimestampUtc,
    string Source,
    string Message,
    bool IsError)
{
    public string TimestampText => TimestampUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>A physical or virtual device listed by the enumeration viewer.</summary>
public sealed record DiagnosticsDeviceInfo(
    string DeviceKey,
    string Kind,
    string Name,
    string Detail,
    bool IsConnected);

/// <summary>Virtual controller output state for one emulation slot.</summary>
public sealed record ControllerOutputSnapshot(
    uint SlotNumber,
    string GamepadName,
    bool IsConnected,
    IReadOnlyList<string> PressedButtons,
    int DpadMask,
    byte LeftTrigger,
    byte RightTrigger,
    short LeftX,
    short LeftY,
    short RightX,
    short RightY)
{
    public string ConnectedText => IsConnected ? "plugged in" : "not plugged in";

    public string ButtonsText => PressedButtons.Count == 0 ? "none" : string.Join(", ", PressedButtons);

    public string DpadText => DpadMask switch
    {
        0 => "center",
        _ => string.Join(
            "+",
            new[]
            {
                (DpadMask & 1) != 0 ? "up" : null,
                (DpadMask & 2) != 0 ? "down" : null,
                (DpadMask & 4) != 0 ? "left" : null,
                (DpadMask & 8) != 0 ? "right" : null,
            }.Where(part => part is not null)),
    };

    public string TriggerText => $"LT {LeftTrigger}, RT {RightTrigger}";

    public string AxisText => $"L ({LeftX}, {LeftY})  R ({RightX}, {RightY})";
}

/// <summary>One stage in the input-to-output pipeline visualization.</summary>
public sealed record PipelineStageReading(
    string Name,
    string Status,
    string Detail,
    long Count);

/// <summary>One driver, masking or capture health reading.</summary>
public sealed record HealthMonitorReading(
    string Name,
    string Status,
    string Summary,
    string Detail);

/// <summary>Raw Input counters copied into the diagnostics snapshot.</summary>
public sealed record RawInputDiagnosticSummary(
    bool IsAvailable,
    bool IsRunning,
    int KeyboardCount,
    int MouseCount,
    long InputPackets,
    long KeyboardEvents,
    long MouseEvents,
    long DeviceChangeEvents,
    long DuplicateEventsFiltered,
    long MalformedPackets,
    long MouseMovementSamples)
{
    public string Summary => IsAvailable
        ? $"{KeyboardCount} keyboard(s), {MouseCount} mouse/mice — {InputPackets} packet(s)"
        : "Raw Input diagnostics unavailable";
}

/// <summary>Translation pipeline counters copied into the diagnostics snapshot.</summary>
public sealed record PipelineSummary(
    bool IsAsyncPipeline,
    long QueuedEvents,
    long CurrentQueuedEvents,
    long ProcessedEvents,
    long DroppedEvents,
    long StuckKeyReleases,
    int PendingReconnectSlots,
    int TrackedPressedKeys,
    int ActiveMacros,
    long MacroStepsExecuted,
    double AverageCaptureToTranslationMs,
    double MaxCaptureToTranslationMs,
    double P95CaptureToTranslationMs,
    double AverageTranslationToOutputMs,
    double MaxTranslationToOutputMs,
    double P95TranslationToOutputMs,
    long QueueHighWaterMark,
    long BackpressureDrops,
    long MovementDrops,
    long ReconciledEvents,
    int InputQueueCapacity,
    int MovementQueueCapacity)
{
    public double CurrentUtilization => Math.Clamp(
        (double)CurrentQueuedEvents / Math.Max(1, InputQueueCapacity + MovementQueueCapacity),
        0d,
        1d);
}

/// <summary>Process and pipeline performance metrics shown by the laboratory and bundle.</summary>
public sealed record PerformanceMetrics(
    long WorkingSetBytes,
    long ManagedBytes,
    TimeSpan CpuTime,
    TimeSpan Uptime,
    int ThreadCount,
    long ProcessedEvents,
    long DroppedEvents,
    long StuckKeyReleases,
    double AverageCaptureToTranslationMs,
    double P95CaptureToTranslationMs,
    double AverageTranslationToOutputMs,
    double P95TranslationToOutputMs)
{
    public string WorkingSetText => $"{WorkingSetBytes / (1024.0 * 1024.0):F1} MB";

    public string ManagedMemoryText => $"{ManagedBytes / (1024.0 * 1024.0):F1} MB";

    public string CpuTimeText => $"{CpuTime.TotalSeconds:F1} s";

    public string UptimeText => Uptime.TotalHours >= 1
        ? $"{(int)Uptime.TotalHours}h {Uptime.Minutes:D2}m"
        : $"{Uptime.Minutes}m {Uptime.Seconds:D2}s";
}

/// <summary>Everything captured in one bounded, already-redacted diagnostics recording snapshot.</summary>
public sealed record DiagnosticsRecordingSnapshot(
    bool IsRecording,
    int EventCapacity,
    int SampleCapacity,
    int HistoryCapacity,
    IReadOnlyList<DiagnosticEvent> Events,
    IReadOnlyList<QueueSample> QueueSamples,
    IReadOnlyList<LatencySample> LatencySamples,
    IReadOnlyList<MacroExecutionRecord> MacroHistory,
    IReadOnlyList<ProfileSwitchRecord> ProfileSwitchHistory)
{
    public static DiagnosticsRecordingSnapshot Empty(bool isRecording, DiagnosticRecordingLimits limits) => new(
        isRecording,
        limits.MaxEvents,
        limits.MaxSamples,
        limits.MaxHistory,
        Array.Empty<DiagnosticEvent>(),
        Array.Empty<QueueSample>(),
        Array.Empty<LatencySample>(),
        Array.Empty<MacroExecutionRecord>(),
        Array.Empty<ProfileSwitchRecord>());
}

/// <summary>Bounded capacities for the opt-in diagnostic recorder.</summary>
public sealed record DiagnosticRecordingLimits(
    int MaxEvents = 2000,
    int MaxSamples = 240,
    int MaxHistory = 200)
{
    public static DiagnosticRecordingLimits Default { get; } = new();

    public void Validate()
    {
        if (MaxEvents <= 0 || MaxSamples <= 0 || MaxHistory <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxEvents), "Recording limits must be positive.");
        }
    }
}

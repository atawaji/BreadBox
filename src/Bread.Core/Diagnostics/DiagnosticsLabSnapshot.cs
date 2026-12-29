namespace Bread.Core.Diagnostics;

/// <summary>
/// Complete, redacted point-in-time picture of the diagnostics laboratory. Every list is
/// bounded by the recorder limits; the snapshot is what the UI renders and what the bundle
/// exporter serializes.
/// </summary>
public sealed record DiagnosticsLabSnapshot(
    DateTimeOffset CapturedUtc,
    string AppVersion,
    string RuntimeDescription,
    string OperatingSystemDescription,
    string ProcessArchitecture,
    bool DeveloperMode,
    bool InputCaptureRunning,
    bool EmulationStarted,
    int SlotCount,
    bool DriverReady,
    string? ActiveGameProfile,
    bool MaskingAvailable,
    int MaskingRuleCount,
    bool MaskingSuspended,
    RawInputDiagnosticSummary RawInput,
    PipelineSummary Pipeline,
    IReadOnlyList<DiagnosticsDeviceInfo> Devices,
    IReadOnlyList<ControllerOutputSnapshot> ControllerOutputs,
    IReadOnlyList<PipelineStageReading> PipelineStages,
    IReadOnlyList<HealthMonitorReading> HealthMonitors,
    IReadOnlyList<ErrorHistoryRecord> Errors,
    PerformanceMetrics Performance,
    HardwareCompatibilityReport Compatibility,
    DiagnosticsRecordingSnapshot Recording);

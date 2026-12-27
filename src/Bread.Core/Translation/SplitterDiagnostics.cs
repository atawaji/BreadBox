namespace Bread.Core.Translation;

/// <summary>
/// Point-in-time diagnostics for the <see cref="Splitter"/> input pipeline.
/// </summary>
public sealed record SplitterDiagnostics(
    bool IsAsyncPipeline,
    long QueuedEvents,
    long ProcessedEvents,
    long DroppedEvents,
    long StuckKeyReleases,
    int PendingReconnectSlots,
    int TrackedPressedKeys,
    int ActiveMacros,
    long MacroStepsExecuted,
    double AverageCaptureToTranslationMs,
    double MaxCaptureToTranslationMs,
    double P95CaptureToTranslationMs);

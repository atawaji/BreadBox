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
    double P95CaptureToTranslationMs,
    double AverageTranslationToOutputMs = 0,
    double MaxTranslationToOutputMs = 0,
    double P95TranslationToOutputMs = 0,
    long QueueHighWaterMark = 0,
    long BackpressureDrops = 0,
    long MovementDrops = 0,
    long ReconciledEvents = 0,
    long CurrentQueuedEvents = 0,
    int InputQueueCapacity = 0,
    int MovementQueueCapacity = 0);

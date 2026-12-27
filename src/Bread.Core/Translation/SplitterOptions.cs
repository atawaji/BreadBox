namespace Bread.Core.Translation;

using Bread.Core.Domain;
using System.Threading.Channels;

/// <summary>
/// How the <see cref="Splitter"/> consumes and translates input events.
/// </summary>
public enum ProcessingMode
{
    /// <summary>
    /// Input is translated inline on the capture thread. Zero queueing latency but the
    /// capture thread blocks on translation and output. Best for deterministic troubleshooting.
    /// </summary>
    Synchronous,

    /// <summary>
    /// Input is queued and translated by a dedicated worker. Decouples capture from
    /// translation and output. Balanced default for most scenarios.
    /// </summary>
    Asynchronous,

    /// <summary>
    /// Asynchronous with a larger queue and faster watchdog. Optimized for high-throughput
    /// input (rapid key presses, fast mouse movement) at the cost of slightly higher latency.
    /// </summary>
    Performance,

    /// <summary>
    /// Asynchronous with a small queue and <see cref="BoundedChannelFullMode.DropNewest"/>
    /// so only the most recent events are processed. Fast watchdog sweeps minimize stale
    /// state. Best for minimum input-to-output latency.
    /// </summary>
    LowLatency,

    /// <summary>
    /// Asynchronous with a moderate queue and a long stuck-key timeout to avoid false
    /// releases. Best for stability and conservative behavior.
    /// </summary>
    Conservative,
}

public static class ProcessingModePresets
{
    public static SplitterOptions For(ProcessingMode mode)
    {
        return mode switch
        {
            ProcessingMode.Synchronous => new SplitterOptions
            {
                Mode = ProcessingMode.Synchronous,
                InputQueueCapacity = 0,
                FullMode = BoundedChannelFullMode.DropOldest,
                StuckKeyTimeout = TimeSpan.FromSeconds(10),
                StuckKeySweepInterval = TimeSpan.FromSeconds(1),
            },
            ProcessingMode.Asynchronous => new SplitterOptions
            {
                Mode = ProcessingMode.Asynchronous,
                InputQueueCapacity = 2048,
                FullMode = BoundedChannelFullMode.DropOldest,
                StuckKeyTimeout = TimeSpan.FromSeconds(10),
                StuckKeySweepInterval = TimeSpan.FromSeconds(1),
            },
            ProcessingMode.Performance => new SplitterOptions
            {
                Mode = ProcessingMode.Performance,
                InputQueueCapacity = 4096,
                FullMode = BoundedChannelFullMode.DropOldest,
                StuckKeyTimeout = TimeSpan.FromSeconds(5),
                StuckKeySweepInterval = TimeSpan.FromMilliseconds(250),
            },
            ProcessingMode.LowLatency => new SplitterOptions
            {
                Mode = ProcessingMode.LowLatency,
                InputQueueCapacity = 256,
                FullMode = BoundedChannelFullMode.DropNewest,
                StuckKeyTimeout = TimeSpan.FromSeconds(2),
                StuckKeySweepInterval = TimeSpan.FromMilliseconds(100),
            },
            ProcessingMode.Conservative => new SplitterOptions
            {
                Mode = ProcessingMode.Conservative,
                InputQueueCapacity = 512,
                FullMode = BoundedChannelFullMode.DropOldest,
                StuckKeyTimeout = TimeSpan.FromSeconds(30),
                StuckKeySweepInterval = TimeSpan.FromSeconds(2),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }
}

/// <summary>
/// Options controlling how <see cref="Splitter"/> consumes input and releases stuck keys.
/// </summary>
public sealed class SplitterOptions
{
    /// <summary>
    /// Gets the processing mode. Determines the queueing, watchdog, and backpressure behavior.
    /// </summary>
    public ProcessingMode Mode { get; init; } = ProcessingMode.Asynchronous;

    /// <summary>
    /// Gets a value indicating whether input is translated inline on the input monitor's
    /// callback thread. Derived from <see cref="Mode"/>: <c>true</c> only for
    /// <see cref="ProcessingMode.Synchronous"/>.
    /// </summary>
    public bool ProcessInputSynchronously => Mode == ProcessingMode.Synchronous;

    /// <summary>
    /// Gets the capacity of the bounded input queue used in asynchronous modes.
    /// When the queue is full the oldest event is dropped (and logged) so input latency never
    /// grows without bound.
    /// </summary>
    public int InputQueueCapacity { get; init; } = 2048;

    /// <summary>
    /// Gets the channel behavior when <see cref="InputQueueCapacity"/> is reached.
    /// </summary>
    public BoundedChannelFullMode FullMode { get; init; } = BoundedChannelFullMode.DropOldest;

    /// <summary>
    /// Gets how long a pressed key may remain down without a matching key-up before the
    /// stuck-key watchdog synthesizes a release. Defaults to 10 seconds.
    /// </summary>
    public TimeSpan StuckKeyTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets how often the stuck-key watchdog scans for expired keys in asynchronous mode.
    /// </summary>
    public TimeSpan StuckKeySweepInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets optional per-key stuck-key timeout overrides. When a key is present, its
    /// override is used instead of <see cref="StuckKeyTimeout"/>. Enables critical keys
    /// (for example movement keys) to have shorter timeouts than rarely-used keys.
    /// </summary>
    public Dictionary<InputKey, TimeSpan> PerKeyStuckKeyTimeouts { get; init; } = new();
}

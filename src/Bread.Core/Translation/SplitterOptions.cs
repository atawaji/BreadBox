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
    /// Asynchronous with a larger discrete queue and movement queue plus a faster watchdog.
    /// Optimized for high-throughput input (rapid key presses, fast mouse movement) at the
    /// cost of slightly higher worst-case queueing latency.
    /// </summary>
    Performance,

    /// <summary>
    /// Asynchronous with small queues and the fastest watchdog sweeps. Minimizes
    /// input-to-output latency; when overloaded, excess movement is dropped and discrete
    /// transitions are reconciled from their latest state instead of queueing behind stale
    /// work.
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
                InputQueueCapacity = 64,
                MovementQueueCapacity = 64,
                StuckKeyTimeout = TimeSpan.FromSeconds(10),
                StuckKeySweepInterval = TimeSpan.FromSeconds(1),
            },
            ProcessingMode.Asynchronous => new SplitterOptions
            {
                Mode = ProcessingMode.Asynchronous,
                InputQueueCapacity = 2048,
                MovementQueueCapacity = 64,
                StuckKeyTimeout = TimeSpan.FromSeconds(10),
                StuckKeySweepInterval = TimeSpan.FromSeconds(1),
            },
            ProcessingMode.Performance => new SplitterOptions
            {
                Mode = ProcessingMode.Performance,
                InputQueueCapacity = 4096,
                MovementQueueCapacity = 256,
                StuckKeyTimeout = TimeSpan.FromSeconds(5),
                StuckKeySweepInterval = TimeSpan.FromMilliseconds(250),
            },
            ProcessingMode.LowLatency => new SplitterOptions
            {
                Mode = ProcessingMode.LowLatency,
                InputQueueCapacity = 64,
                MovementQueueCapacity = 16,
                StuckKeyTimeout = TimeSpan.FromSeconds(2),
                StuckKeySweepInterval = TimeSpan.FromMilliseconds(100),
            },
            ProcessingMode.Conservative => new SplitterOptions
            {
                Mode = ProcessingMode.Conservative,
                InputQueueCapacity = 512,
                MovementQueueCapacity = 32,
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
    /// Gets the capacity of the bounded discrete key/button transition queue used in
    /// asynchronous modes. When the queue is full the incoming transition is coalesced into
    /// a per-key reconciliation entry (the latest desired state) that is applied after the
    /// queue drains, so bounded backpressure never silently loses a key-up.
    /// </summary>
    public int InputQueueCapacity { get; init; } = 2048;

    /// <summary>
    /// Gets the historical saturation policy kept for configuration compatibility.
    /// </summary>
    /// <remarks>
    /// The async pipeline never silently evicts queued key/button transitions (which could
    /// drop a key-up and leave a virtual button stuck), so this value no longer selects
    /// DropOldest/DropNewest behavior. The pipeline always uses write-drop plus per-key
    /// reconciliation for discrete transitions and drops excess high-frequency mouse
    /// movement instead of letting it evict critical transitions.
    /// </remarks>
    public BoundedChannelFullMode FullMode { get; init; } = BoundedChannelFullMode.DropOldest;

    /// <summary>
    /// Gets the capacity of the bounded high-frequency mouse-movement queue used in
    /// asynchronous modes. Movement events are coalesced under pressure and never displace
    /// discrete key/button transitions.
    /// </summary>
    public int MovementQueueCapacity { get; init; } = 64;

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

    /// <summary>
    /// Gets optional per-device stuck-key timeout overrides keyed by <c>InputDevice.StrongName</c>.
    /// A per-key override takes precedence over a per-device override, which takes precedence
    /// over <see cref="StuckKeyTimeout"/>.
    /// </summary>
    public Dictionary<string, TimeSpan> PerDeviceStuckKeyTimeouts { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}

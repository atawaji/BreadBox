namespace Bread.Core.Translation;

using System.Threading.Channels;

/// <summary>
/// Options controlling how <see cref="Splitter"/> consumes input and releases stuck keys.
/// </summary>
public sealed class SplitterOptions
{
    /// <summary>
    /// Gets a value indicating whether input is translated inline on the input monitor's
    /// callback thread. The default is <see langword="false"/>: input is queued and translated
    /// by a dedicated worker, decoupling the capture thread from preset translation and output.
    /// </summary>
    public bool ProcessInputSynchronously { get; init; }

    /// <summary>
    /// Gets the capacity of the bounded input queue used in the default asynchronous mode.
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
}

namespace Bread.Core.Preset;

/// <summary>
/// Simultaneous Opposite Cardinal Direction (SOCD) cleaning mode used when
/// translating opposing analog stick or D-pad inputs.
/// </summary>
public enum SocdMode
{
    /// <summary>
    /// Legacy behavior: both opposing directions are forwarded as-is (last pressed
    /// key wins on analog axes, raw flags are combined on the D-pad).
    /// </summary>
    None = 0,

    /// <summary>
    /// Opposing directions cancel each other (axis centers, D-pad releases both).
    /// </summary>
    Neutral = 1,

    /// <summary>
    /// The most recently pressed direction wins.
    /// </summary>
    LastInputWins = 2,

    /// <summary>
    /// The first direction still held wins.
    /// </summary>
    FirstInputWins = 3
}

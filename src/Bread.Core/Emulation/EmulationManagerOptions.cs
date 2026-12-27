namespace Bread.Core.Emulation;

/// <summary>
/// Settings controlling <see cref="EmulationManager"/> behavior.
/// Mirrors the relevant part of the legacy application settings.
/// </summary>
public sealed class EmulationManagerOptions
{
    /// <summary>
    /// Maximum number of slots / virtual controllers (the XInput limit is 4).
    /// </summary>
    public int MaxSlotsCount { get; init; } = 4;

    /// <summary>
    /// 1-based user index of the first virtual controller.
    /// </summary>
    public int StartingVirtualControllerUserIndex { get; init; } = 1;

    /// <summary>
    /// When adding slots, try to assign the next free connected keyboard/mouse automatically.
    /// </summary>
    public bool SuggestInputDevicesForNewSlots { get; init; } = true;

    /// <summary>
    /// Minimum delay between a start/stop and the next start (unless forced).
    /// </summary>
    public TimeSpan MinimumStartStopInterval { get; init; } = TimeSpan.FromSeconds(5);
}

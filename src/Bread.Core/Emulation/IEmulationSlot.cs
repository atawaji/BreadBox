namespace Bread.Core.Emulation;

using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// A single virtual controller slot: one virtual gamepad fed by one keyboard and/or mouse
/// using a preset.
/// </summary>
public interface IEmulationSlot
{
    /// <summary>
    /// Raised when the slot requests to be recreated/reset (only honoured while emulation is stopped).
    /// </summary>
    event EventHandler? ResetRequested;

    uint SlotNumber { get; }

    IVirtualGamepad Gamepad { get; }

    Keyboard Keyboard { get; set; }

    Mouse Mouse { get; set; }

    IPreset Preset { get; set; }

    SlotInvalidationReason InvalidateReason { get; set; }

    bool IsLocked { get; }

    bool IsInvalidated { get; }

    void Lock();

    void Unlock();
}

namespace Bread.Core.Emulation;

using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// Default UI-agnostic implementation of <see cref="IEmulationSlot"/>.
/// </summary>
public class EmulationSlot : ObservableObject, IEmulationSlot
{
    private Keyboard _keyboard;
    private Mouse _mouse;
    private IPreset _preset;
    private SlotInvalidationReason _invalidateReason;
    private bool _isLocked;

    public EmulationSlot(uint slotNumber, IVirtualGamepad gamepad, Keyboard keyboard, Mouse mouse, IPreset preset)
    {
        ArgumentNullException.ThrowIfNull(gamepad);
        ArgumentNullException.ThrowIfNull(keyboard);
        ArgumentNullException.ThrowIfNull(mouse);
        ArgumentNullException.ThrowIfNull(preset);

        SlotNumber = slotNumber;
        Gamepad = gamepad;
        Output = new ControllerOutputService(gamepad);
        _keyboard = keyboard;
        _mouse = mouse;
        _preset = preset;

        if (gamepad.Exists)
        {
            InvalidateReason = SlotInvalidationReason.Controller_Already_Plugged_In;
        }
    }

    public event EventHandler? ResetRequested;

    public uint SlotNumber { get; }

    public IVirtualGamepad Gamepad { get; }

    /// <summary>Gets the single authoritative output owner for <see cref="Gamepad"/>.</summary>
    public ControllerOutputService Output { get; }

    public Keyboard Keyboard
    {
        get => _keyboard;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _keyboard, value);
        }
    }

    public Mouse Mouse
    {
        get => _mouse;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _mouse, value);
        }
    }

    public IPreset Preset
    {
        get => _preset;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _preset, value);
        }
    }

    public SlotInvalidationReason InvalidateReason
    {
        get => _invalidateReason;
        set
        {
            if (SetProperty(ref _invalidateReason, value))
            {
                OnPropertyChanged(nameof(IsInvalidated));
                OnSlotInvalidateChanged();
            }
        }
    }

    public bool IsLocked
    {
        get => _isLocked;
        private set => SetProperty(ref _isLocked, value);
    }

    public bool IsInvalidated => InvalidateReason != SlotInvalidationReason.None;

    public virtual void Lock()
    {
        IsLocked = true;
    }

    public virtual void Unlock()
    {
        IsLocked = false;
    }

    /// <summary>
    /// Requests the owning emulation manager to recreate this slot.
    /// </summary>
    public void RequestReset()
    {
        ResetRequested?.Invoke(this, EventArgs.Empty);
    }

    protected virtual void OnSlotInvalidateChanged()
    {
    }
}

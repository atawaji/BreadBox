namespace Bread.Infrastructure.HidMaestro;

using Bread.Core.Domain;

/// <summary>
/// Immutable snapshot of the logical Xbox 360 controller state.
/// </summary>
public readonly record struct HidMaestroGamepadSnapshot(
    uint Buttons,
    byte LeftTrigger,
    byte RightTrigger,
    short LeftX,
    short LeftY,
    short RightX,
    short RightY,
    int Dpad);

/// <summary>
/// Thread-safe mirror of the Xbox controller state set through the
/// <see cref="Bread.Core.Emulation.IVirtualGamepad"/> API. The HIDMaestro output
/// pump reads snapshots without touching the source thread.
/// </summary>
public sealed class HidMaestroGamepadState
{
    private readonly object _sync = new();
    private readonly HashSet<uint> _buttons = new();
    private readonly Dictionary<uint, byte> _triggers = new();
    private readonly Dictionary<uint, short> _axes = new();
    private int _dpad;

    public bool SetButtonState(uint button, bool value)
    {
        lock (_sync)
        {
            if (value)
            {
                _buttons.Add(button);
            }
            else
            {
                _buttons.Remove(button);
            }
        }

        return true;
    }

    public bool GetButtonState(uint button)
    {
        lock (_sync)
        {
            return _buttons.Contains(button);
        }
    }

    public bool SetTriggerState(uint trigger, byte value)
    {
        lock (_sync)
        {
            _triggers[trigger] = value;
        }

        return true;
    }

    public byte GetTriggerState(uint trigger)
    {
        lock (_sync)
        {
            return _triggers.TryGetValue(trigger, out var value) ? value : byte.MinValue;
        }
    }

    public bool SetDpadState(int value)
    {
        var filtered = value & (int)(XboxDpadDirection.Up
            | XboxDpadDirection.Down
            | XboxDpadDirection.Left
            | XboxDpadDirection.Right);
        lock (_sync)
        {
            _dpad = filtered;
        }

        return true;
    }

    public int GetDpadState()
    {
        lock (_sync)
        {
            return _dpad;
        }
    }

    public bool SetAxisState(uint axis, short value)
    {
        lock (_sync)
        {
            _axes[axis] = value;
        }

        return true;
    }

    public short GetAxisState(uint axis)
    {
        lock (_sync)
        {
            return _axes.TryGetValue(axis, out var value) ? value : (short)XboxAxisPosition.Center;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _buttons.Clear();
            _triggers.Clear();
            _axes.Clear();
            _dpad = 0;
        }
    }

    public HidMaestroGamepadSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new HidMaestroGamepadSnapshot(
                Buttons: BuildButtonMaskLocked(),
                LeftTrigger: _triggers.GetValueOrDefault((uint)XboxTrigger.Left),
                RightTrigger: _triggers.GetValueOrDefault((uint)XboxTrigger.Right),
                LeftX: _axes.GetValueOrDefault((uint)XboxAxis.X),
                LeftY: _axes.GetValueOrDefault((uint)XboxAxis.Y),
                RightX: _axes.GetValueOrDefault((uint)XboxAxis.Rx),
                RightY: _axes.GetValueOrDefault((uint)XboxAxis.Ry),
                Dpad: _dpad);
        }
    }

    private uint BuildButtonMaskLocked()
    {
        uint mask = 0;
        foreach (var button in _buttons)
        {
            mask |= button;
        }

        return mask;
    }
}

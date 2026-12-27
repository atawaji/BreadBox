namespace Bread.Infrastructure.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;

/// <summary>
/// Minimal in-memory <see cref="IVirtualGamepad"/> for testing helpers that drive the
/// gamepad abstraction without a driver.
/// </summary>
internal sealed class TestVirtualGamepad : IVirtualGamepad
{
    private readonly Dictionary<uint, bool> _buttons = new();
    private readonly Dictionary<uint, byte> _triggers = new();
    private readonly Dictionary<uint, short> _axes = new();
    private int _dpad;

#pragma warning disable CS0067 // The event is required by the interface but not raised by this test double.
    public event EventHandler? Disconnected;
#pragma warning restore CS0067

    public uint UserIndex { get; set; } = 1;

    public string FriendlyName { get; set; } = "Test Gamepad";

    public bool Exists { get; set; } = true;

    public bool IsOwned { get; set; } = true;

    public uint LedNumber { get; set; }

    public bool PlugIn() => true;

    public bool Unplug(bool isForced) => true;

    public bool SetButtonState(uint button, bool value)
    {
        _buttons[button] = value;
        return true;
    }

    public bool SetTriggerState(uint trigger, byte value)
    {
        _triggers[trigger] = value;
        return true;
    }

    public bool SetDpadState(int value)
    {
        _dpad = value;
        return true;
    }

    public bool SetAxisState(uint axis, short value)
    {
        _axes[axis] = value;
        return true;
    }

    public bool SetCustomFunctionState(uint function, bool value) =>
        throw new NotSupportedException();

    public bool GetButtonState(uint button) => _buttons.TryGetValue(button, out var value) && value;

    public byte GetTriggerState(uint trigger) => _triggers.TryGetValue(trigger, out var value) ? value : byte.MinValue;

    public int GetDpadState() => _dpad;

    public short GetAxisState(uint axis) =>
        _axes.TryGetValue(axis, out var value) ? value : (short)XboxAxisPosition.Center;

    public bool GetCustomFunctionState(uint function) => throw new NotSupportedException();
}

namespace Bread.Core.Emulation;

using Bread.Core.Domain;

/// <summary>
/// Abstraction over a virtual Xbox 360 controller (currently backed by SCP VBus,
/// later possibly by the custom driver).
/// </summary>
public interface IVirtualGamepad
{
    /// <summary>
    /// Raised when the virtual controller has been unplugged unexpectedly.
    /// </summary>
    event EventHandler? Disconnected;

    /// <summary>
    /// Gets the 1-based user index of the virtual controller.
    /// </summary>
    uint UserIndex { get; }

    /// <summary>
    /// Gets the human readable controller name.
    /// </summary>
    string FriendlyName { get; }

    /// <summary>
    /// Gets whether the virtual controller is currently plugged in.
    /// </summary>
    bool Exists { get; }

    /// <summary>
    /// Gets whether the virtual controller is owned by the current process.
    /// </summary>
    bool IsOwned { get; }

    /// <summary>
    /// Gets or sets the LED number (1-4) of the controller. Zero means not connected yet.
    /// </summary>
    uint LedNumber { get; set; }

    /// <summary>
    /// Plugs the virtual controller in.
    /// </summary>
    bool PlugIn();

    /// <summary>
    /// Unplugs the virtual controller.
    /// </summary>
    bool Unplug(bool isForced);

    bool SetButtonState(uint button, bool value);

    bool SetTriggerState(uint trigger, byte value);

    bool SetDpadState(int value);

    bool SetAxisState(uint axis, short value);

    bool SetCustomFunctionState(uint function, bool value);

    bool GetButtonState(uint button);

    byte GetTriggerState(uint trigger);

    int GetDpadState();

    short GetAxisState(uint axis);

    bool GetCustomFunctionState(uint function);
}

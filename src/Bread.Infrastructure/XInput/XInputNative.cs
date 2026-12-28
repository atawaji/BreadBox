namespace Bread.Infrastructure.XInput;

using System.Runtime.InteropServices;

/// <summary>
/// XInput gamepad state layout (matches the native <c>XINPUT_GAMEPAD</c> structure).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct XInputGamepad
{
    public ushort Buttons;
    public byte LeftTrigger;
    public byte RightTrigger;
    public short ThumbLX;
    public short ThumbLY;
    public short ThumbRX;
    public short ThumbRY;
}

/// <summary>
/// XInput controller state (matches the native <c>XINPUT_STATE</c> structure).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct XInputState
{
    public uint PacketNumber;
    public XInputGamepad Gamepad;
}

/// <summary>
/// XInput button bit flags from <c>XINPUT_GAMEPAD_*</c>.
/// </summary>
public static class XInputButtonFlags
{
    public const ushort DPadUp = 0x0001;
    public const ushort DPadDown = 0x0002;
    public const ushort DPadLeft = 0x0004;
    public const ushort DPadRight = 0x0008;
    public const ushort Start = 0x0010;
    public const ushort Back = 0x0020;
    public const ushort LeftThumb = 0x0040;
    public const ushort RightThumb = 0x0080;
    public const ushort LeftShoulder = 0x0100;
    public const ushort RightShoulder = 0x0200;
    public const ushort A = 0x1000;
    public const ushort B = 0x2000;
    public const ushort X = 0x4000;
    public const ushort Y = 0x8000;
}

/// <summary>
/// Minimal P/Invoke surface for polling physical XInput controllers.
/// </summary>
public static class XInputNative
{
    private const int ErrorSuccess = 0;

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern int XInputGetStateNative(int dwUserIndex, out XInputState pState);

    /// <summary>
    /// Reads the current state of the controller in the given XInput slot (0-3).
    /// Returns <see langword="false"/> when the slot is disconnected or XInput is unavailable.
    /// </summary>
    public static bool TryGetState(int userIndex, out XInputState state)
    {
        state = default;
        if (userIndex is < 0 or > 3)
        {
            return false;
        }

        try
        {
            return XInputGetStateNative(userIndex, out state) == ErrorSuccess;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}

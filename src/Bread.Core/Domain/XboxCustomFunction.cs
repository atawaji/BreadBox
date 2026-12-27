namespace Bread.Core.Domain;

/// <summary>
/// All Xbox functions which can be bound through custom preset entries.
/// </summary>
/// <remarks>
/// The numeric values are the ones stored in <c>splitter_presets.xml</c> as
/// <c>&lt;custom function="..."&gt;</c>. They must stay backward compatible with
/// presets created by earlier versions of Keyboard Splitter.
/// </remarks>
public enum XboxCustomFunction : uint
{
    Dpad_Up = 0x0000001,
    Dpad_Down = 0x0000002,
    Dpad_Left = 0x0000004,
    Dpad_Right = 0x0000008,

    Button_Start = 0x0000010,
    Button_Back = 0x0000020,
    Left_Thumb = 0x0000040,
    Right_Thumb = 0x0000080,
    Left_Bumper = 0x0000100,
    Right_Bumper = 0x0000200,
    Button_Guide = 0x0000400,
    Button_A = 0x0001000,
    Button_B = 0x0002000,
    Button_X = 0x0004000,
    Button_Y = 0x0008000,

    Left_Trigger = 0x0010000,
    Right_Trigger = 0x0020000,

    Axis_X_Min = 0x0100000,
    Axis_X_Max = 0x0200000,
    Axis_Y_Min = 0x0400000,
    Axis_Y_Max = 0x0800000,
    Axis_Rx_Min = 0x1000000,
    Axis_Rx_Max = 0x2000000,
    Axis_Ry_Min = 0x4000000,
    Axis_Ry_Max = 0x8000000
}

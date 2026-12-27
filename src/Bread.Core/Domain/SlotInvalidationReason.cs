namespace Bread.Core.Domain;

/// <summary>
/// Reason why an emulation slot is invalidated.
/// Numeric values match the legacy <c>SplitterCore.Emulation.SlotInvalidationReason</c> enum.
/// </summary>
public enum SlotInvalidationReason
{
    None = 0,
    VirtualBus_Not_Installed = 1,
    Additional_Drivers_Not_Installed = 2,
    VirtualBus_Full = 3,
    Controller_Already_Plugged_In = 4,
    Controller_In_Use = 5,
    Keyboard_Unplugged = 6,
    Mouse_Unplugged = 7,
    Presets_Parse_Failed = 8,
    Controller_Plug_In_Failed = 9,
    XinputBus_Full = 10,
    Controller_Unplugged = 11,
    No_Input_Device_Selected = 12
}

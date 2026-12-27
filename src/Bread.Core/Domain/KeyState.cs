namespace Bread.Core.Domain;

/// <summary>
/// State flags reported by the Interception keyboard driver for a key stroke.
/// </summary>
/// <remarks>
/// The numeric values are part of the native interception.dll contract.
/// </remarks>
[Flags]
public enum KeyState : ushort
{
    Down = 0x00,
    Up = 0x01,
    E0 = 0x02,
    E1 = 0x04,
    TermsrvSetLED = 0x08,
    TermsrvShadow = 0x10,
    TermsrvVKPacket = 0x20
}

namespace Bread.Core.Domain;

/// <summary>
/// Xbox 360 controller triggers.
/// Values are part of the virtual bus contract and the persisted preset format.
/// </summary>
public enum XboxTrigger : uint
{
    Left = 0x10000,
    Right = 0x20000
}

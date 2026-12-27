namespace Bread.Core.Domain;

/// <summary>
/// Xbox 360 controller stick axes.
/// Values are part of the virtual bus contract and the persisted preset format.
/// </summary>
public enum XboxAxis : uint
{
    X = 0x0001,
    Y = 0x0002,
    Rx = 0x0004,
    Ry = 0x0008
}

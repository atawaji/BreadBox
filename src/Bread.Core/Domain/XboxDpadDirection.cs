namespace Bread.Core.Domain;

[Flags]
public enum XboxDpadDirection : int
{
    Off = 0,
    Up = 0x0001,
    Down = 0x0002,
    Left = 0x0004,
    Right = 0x0008
}
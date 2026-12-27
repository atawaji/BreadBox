namespace Bread.Core.Translation;

using Bread.Core.Domain;

public enum CommandType
{
    Button,
    Axis,
    Trigger,
    Dpad
}

public record GamepadCommand
{
    public CommandType Type { get; init; }
    public uint ControlId { get; init; }
    public short Value { get; init; }
    public bool IsPressed { get; init; }
}
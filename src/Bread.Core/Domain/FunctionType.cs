namespace Bread.Core.Domain;

/// <summary>
/// Kind of gamepad control a mapping targets.
/// Numeric values match the legacy <c>SplitterCore.FunctionType</c> enum.
/// </summary>
public enum FunctionType
{
    Button = 0,
    Trigger = 1,
    Axis = 2,
    Dpad = 3,
    Custom = 4,
    Extra = 5
}

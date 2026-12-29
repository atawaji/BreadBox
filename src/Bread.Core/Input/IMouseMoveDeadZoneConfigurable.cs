namespace Bread.Core.Input;

/// <summary>
/// Optional capability implemented by input monitors that can change the raw mouse
/// movement dead zone while capture is running.
/// </summary>
public interface IMouseMoveDeadZoneConfigurable
{
    int MouseMoveDeadZone { get; set; }
}

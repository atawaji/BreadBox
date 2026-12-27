namespace Bread.Core.Domain;

public class Keyboard : InputDevice
{
    public static readonly Keyboard None = new(0, string.Empty, "None", "No keyboard selected");

    public Keyboard(uint deviceId, string hardwareId, string strongName, string friendlyName)
        : base(deviceId, hardwareId, strongName, friendlyName)
    {
    }

    public override bool IsKeyboard => true;
}
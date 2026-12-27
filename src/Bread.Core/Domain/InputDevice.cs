namespace Bread.Core.Domain;

public abstract class InputDevice
{
    protected InputDevice(uint deviceId, string hardwareId, string strongName, string friendlyName)
    {
        DeviceID = deviceId;
        HardwareID = hardwareId;
        StrongName = strongName;
        FriendlyName = friendlyName;
    }

    public uint DeviceID { get; }
    public string HardwareID { get; }
    public string StrongName { get; }
    public string FriendlyName { get; }
    public abstract bool IsKeyboard { get; }

    public virtual bool Match(InputDevice? device)
    {
        if (device is null)
            return false;

        return device.DeviceID == DeviceID
            && device.HardwareID == HardwareID
            && device.StrongName == StrongName
            && device.FriendlyName == FriendlyName;
    }

    public override string ToString() => StrongName;
}
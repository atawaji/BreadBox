namespace Bread.Infrastructure.RawInput;

using Bread.Core.Domain;

/// <summary>
/// Describes one raw keyboard or mouse and caches its public device representation.
/// </summary>
internal sealed class RawInputDeviceInfo
{
    private readonly string _friendlyName;
    private Keyboard? _keyboard;
    private Mouse? _mouse;

    public RawInputDeviceInfo(uint deviceId, string devicePath, bool isKeyboard)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(devicePath);

        DeviceId = deviceId;
        DevicePath = devicePath;
        IsKeyboard = isKeyboard;
        StrongName = BuildStrongName(deviceId, isKeyboard);
        _friendlyName = RawInputDevicePath.ResolveFriendlyName(devicePath, isKeyboard);
    }

    public uint DeviceId { get; }

    public string DevicePath { get; }

    public string HardwareId => DevicePath;

    public bool IsKeyboard { get; }

    public string StrongName { get; }

    public bool IsAttached { get; set; } = true;

    public IntPtr Handle { get; set; }

    public string FriendlyName => _friendlyName;

    public Keyboard Keyboard => _keyboard ??= new Keyboard(DeviceId, HardwareId, StrongName, FriendlyName);

    public Mouse Mouse => _mouse ??= new Mouse(DeviceId, HardwareId, StrongName, FriendlyName);

    public InputDevice InputDevice => IsKeyboard ? Keyboard : Mouse;

    public static string BuildStrongName(uint deviceId, bool isKeyboard)
    {
        var sequential = isKeyboard ? deviceId : (deviceId > 10 ? deviceId - 10 : deviceId);
        var type = isKeyboard ? "Keyboard" : "Mouse";
        return $"{type}_{sequential:D2}";
    }
}

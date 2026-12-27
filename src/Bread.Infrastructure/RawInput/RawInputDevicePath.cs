namespace Bread.Infrastructure.RawInput;

using Microsoft.Win32;

/// <summary>
/// Helpers to turn a Raw Input device interface path into a registry enumeration
/// path and a human readable device name.
/// </summary>
public static class RawInputDevicePath
{
    private const string FallbackFriendlyName = "n/a";

    /// <summary>
    /// Converts an interface path such as
    /// <c>\\?\HID#VID_046D&amp;PID_C31C#7&amp;0&amp;0#{guid}</c> into the registry
    /// enumeration path <c>HID\VID_046D&amp;PID_C31C\7&amp;0&amp;0</c>.
    /// Returns <see langword="null"/> when the path has fewer than three components.
    /// </summary>
    public static string? ToRegistryPath(string? deviceInterfacePath)
    {
        if (string.IsNullOrWhiteSpace(deviceInterfacePath))
        {
            return null;
        }

        var path = deviceInterfacePath.Trim();
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            path = path[4..];
        }
        else if (path.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            path = path[4..];
        }

        var parts = path.Split('#', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return null;
        }

        return string.Join('\\', parts[0], parts[1], parts[2]);
    }

    /// <summary>
    /// Resolves the device description from the Enum registry hive, falling back to
    /// <c>n/a</c> when the key is missing or unreadable.
    /// </summary>
    public static string ResolveFriendlyName(string? deviceInterfacePath, bool isKeyboard)
    {
        try
        {
            var registryPath = ToRegistryPath(deviceInterfacePath);
            if (registryPath is null)
            {
                return FallbackFriendlyName;
            }

            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + registryPath);
            if (key is null)
            {
                return FallbackFriendlyName;
            }

            var description = key.GetValue("DeviceDesc")?.ToString();
            if (!string.IsNullOrWhiteSpace(description))
            {
                var separator = description.LastIndexOf(';');
                var name = separator >= 0 ? description[(separator + 1)..] : description;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name.Trim();
                }
            }

            var friendly = key.GetValue("FriendlyName")?.ToString();
            if (!string.IsNullOrWhiteSpace(friendly))
            {
                var separator = friendly.LastIndexOf(';');
                return (separator >= 0 ? friendly[(separator + 1)..] : friendly).Trim();
            }

            return FallbackFriendlyName;
        }
        catch (Exception)
        {
            return FallbackFriendlyName;
        }
    }
}

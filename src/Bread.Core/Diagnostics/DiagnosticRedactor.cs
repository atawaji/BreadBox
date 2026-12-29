namespace Bread.Core.Diagnostics;

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Redacts user-identifying and device-serial information from diagnostic text before it is
/// stored in the recorder or written to an exported bundle. Device keys are replaced with a
/// short stable hash so the same device still correlates within one machine without exposing
/// its instance path or serial number.
/// </summary>
public sealed partial class DiagnosticRedactor
{
    private readonly string? _userProfilePath;
    private readonly string? _userName;

    public DiagnosticRedactor(string? userProfilePath = null, string? userName = null)
    {
        _userProfilePath = string.IsNullOrWhiteSpace(userProfilePath) ? null : userProfilePath.TrimEnd('\\', '/');
        _userName = string.IsNullOrWhiteSpace(userName) ? null : userName.Trim();
    }

    /// <summary>Redacts one string; null or whitespace becomes an empty string.</summary>
    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        if (_userProfilePath is not null)
        {
            result = result.Replace(_userProfilePath, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        // Also catch any other profile-shaped path (for example another account's path).
        result = WindowsUserPathRegex().Replace(result, "%USERPROFILE%");

        if (_userName is not null && _userName.Length >= 2)
        {
            result = UserNameTokenRegex().Replace(
                result,
                match => string.Equals(match.Value, _userName, StringComparison.OrdinalIgnoreCase) ? "<user>" : match.Value);
        }

        // HID/USB/Bluetooth device instance paths carry serial numbers or container ids.
        result = DeviceInstanceRegex().Replace(result, match => $"{match.Groups[1].Value}<redacted-device-{StableHash(match.Value)}>");
        return result;
    }

    /// <summary>Redacts a device identifier to a short stable hash token.</summary>
    public string RedactDeviceKey(string? deviceKey, string? kind = null)
    {
        var prefix = string.IsNullOrWhiteSpace(kind) ? "device" : kind!.Trim().ToLowerInvariant();
        return $"{prefix}-{StableHash(deviceKey ?? string.Empty)}";
    }

    /// <summary>Returns the first 8 lowercase hex characters of the SHA-256 hash of a value.</summary>
    public static string StableHash(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "00000000";
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes, 0, 4).ToLowerInvariant();
    }

    [GeneratedRegex(@"\b[A-Za-z]:\\Users\\[^\\\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"(?<![\w<>-])" + @"[\w.\-]+" + @"(?![\w<>-])", RegexOptions.CultureInvariant)]
    private static partial Regex UserNameTokenRegex();

    [GeneratedRegex(@"(\b(?:hid|usb|bluetooth|bthenum|bthle|root|acpi|pci)[#\\])[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceInstanceRegex();
}

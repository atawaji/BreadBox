namespace Bread.Core.Masking;

/// <summary>
/// A per-process HID masking rule: while the named process is running, the matching
/// physical HID devices are hidden from it so it only sees the virtual controllers.
/// </summary>
/// <param name="ProcessName">Target process name; matched with or without a trailing <c>.exe</c>.</param>
/// <param name="DeviceInstanceId">
/// Optional HID device instance id (or vendor/product fragment) to hide. When
/// <see langword="null"/> or empty, every physical keyboard/mouse matching the flags is hidden.
/// </param>
/// <param name="HideKeyboards">Whether physical keyboards are hidden from the target process.</param>
/// <param name="HideMice">Whether physical mice are hidden from the target process.</param>
public sealed record HidMaskingRule(
    string ProcessName,
    string? DeviceInstanceId = null,
    bool HideKeyboards = true,
    bool HideMice = true)
{
    /// <summary>
    /// Returns a normalized copy of this rule (trimmed, without directory or <c>.exe</c>).
    /// </summary>
    public HidMaskingRule Normalize()
    {
        if (string.IsNullOrWhiteSpace(ProcessName))
        {
            throw new ArgumentException("A target process name is required.", nameof(ProcessName));
        }

        var normalizedProcess = Profiles.GameProfile.NormalizeProcessName(ProcessName);
        if (string.IsNullOrWhiteSpace(normalizedProcess))
        {
            throw new ArgumentException("A target process name is required.", nameof(ProcessName));
        }

        var normalizedDevice = string.IsNullOrWhiteSpace(DeviceInstanceId) ? null : DeviceInstanceId.Trim();
        return this with { ProcessName = normalizedProcess, DeviceInstanceId = normalizedDevice };
    }

    public bool MatchesProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName) || string.IsNullOrWhiteSpace(ProcessName))
        {
            return false;
        }

        return string.Equals(
            Profiles.GameProfile.NormalizeProcessName(processName),
            Profiles.GameProfile.NormalizeProcessName(ProcessName),
            StringComparison.OrdinalIgnoreCase);
    }
}

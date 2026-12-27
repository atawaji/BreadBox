namespace Bread.Core.Profiles;

using System.Text.Json.Serialization;

/// <summary>
/// A per-game profile: binds one or more process names to a preset and optionally to a
/// standalone preset file. Profiles can be persisted as JSON or YAML.
/// </summary>
public sealed class GameProfile
{
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the process names (with or without <c>.exe</c>) this profile applies to.
    /// </summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>
    /// Gets or sets the name of a preset from the current preset list.
    /// </summary>
    public string? PresetName { get; set; }

    /// <summary>
    /// Gets or sets an optional path to a standalone preset file (XML or JSON).
    /// </summary>
    public string? PresetFile { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Returns <see langword="true"/> when this profile is enabled and matches the process.
    /// Matching ignores case and an optional <c>.exe</c> suffix.
    /// </summary>
    public bool MatchesProcess(string? processName)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var normalized = NormalizeProcessName(processName);
        return Processes.Any(p => string.Equals(NormalizeProcessName(p), normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Normalizes a process name for comparison: trimmed, without directory, without a
    /// trailing <c>.exe</c> (case-insensitive).
    /// </summary>
    public static string NormalizeProcessName(string processName)
    {
        ArgumentNullException.ThrowIfNull(processName);
        var name = Path.GetFileName(processName.Trim());
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    [JsonIgnore]
    public bool HasPresetReference => !string.IsNullOrWhiteSpace(PresetName) || !string.IsNullOrWhiteSpace(PresetFile);
}

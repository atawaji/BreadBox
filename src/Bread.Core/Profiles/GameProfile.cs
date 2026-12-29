namespace Bread.Core.Profiles;

using System.Text.Json.Serialization;

/// <summary>
/// A per-game profile: binds one or more process names, executable paths and launchers to a
/// preset and optionally to a standalone preset file. Profiles can be persisted as JSON or YAML.
/// </summary>
public sealed class GameProfile
{
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the resolution priority. Higher values win over lower values; ties keep
    /// the earlier profile in the list. Defaults to 0 for legacy profiles.
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Gets or sets the process names (with or without <c>.exe</c>) this profile applies to.
    /// </summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>
    /// Gets or sets executable paths (absolute, or bare file names) matched against a running
    /// process's executable path when available.
    /// </summary>
    public List<string> Executables { get; set; } = new();

    /// <summary>
    /// Gets or sets launcher process names or executable paths that also activate this profile
    /// (for example a launcher that hosts a game in-process).
    /// </summary>
    public List<string> Launchers { get; set; } = new();

    /// <summary>
    /// Gets or sets the slot numbers this profile applies to. An empty list means all slots.
    /// </summary>
    public List<uint> SlotNumbers { get; set; } = new();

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
    /// Returns <see langword="true"/> when this profile is enabled and one of the listed
    /// process names matches. Matching ignores case and an optional <c>.exe</c> suffix.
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
    /// Returns <see langword="true"/> when this profile is enabled and matches a running
    /// process snapshot through its process names, executable paths or launchers.
    /// </summary>
    public bool Matches(RunningProcessInfo process)
    {
        if (!Enabled || process is null)
        {
            return false;
        }

        return MatchesEntry(process, Processes, matchPath: false)
            || MatchesEntry(process, Executables, matchPath: true)
            || MatchesEntry(process, Launchers, matchPath: true);
    }

    /// <summary>
    /// Returns <see langword="true"/> when any running process in <paramref name="processes"/>
    /// matches this profile.
    /// </summary>
    public bool MatchesAny(IEnumerable<RunningProcessInfo> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        if (!Enabled || !HasTargets)
        {
            return false;
        }

        foreach (var process in processes)
        {
            if (Matches(process))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns <see langword="true"/> when the profile has any process target configured.</summary>
    [JsonIgnore]
    public bool HasTargets => HasEntries(Processes) || HasEntries(Executables) || HasEntries(Launchers);

    /// <summary>Returns <see langword="true"/> when the profile applies to the given slot.</summary>
    public bool AppliesToSlot(uint slotNumber) => SlotNumbers.Count == 0 || SlotNumbers.Contains(slotNumber);

    /// <summary>Returns <see langword="true"/> when the profile has an explicit slot restriction.</summary>
    [JsonIgnore]
    public bool HasSlotRestriction => SlotNumbers.Count > 0;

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

    /// <summary>
    /// Normalizes an executable reference: trimmed, forward slashes converted to the platform
    /// separator, with a best-effort full path for rooted entries and a bare file name otherwise.
    /// </summary>
    public static string NormalizeExecutable(string executable)
    {
        ArgumentNullException.ThrowIfNull(executable);
        var trimmed = executable.Trim().Replace('/', Path.DirectorySeparatorChar);
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        return Path.IsPathRooted(trimmed)
            ? Path.GetFullPath(trimmed)
            : NormalizeProcessName(trimmed);
    }

    /// <summary>Returns <see langword="true"/> when an executable path or bare name matches the entry.</summary>
    public static bool MatchesExecutable(string entry, string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(entry) || string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        var normalizedEntry = NormalizeExecutable(entry);
        if (normalizedEntry.Length == 0)
        {
            return false;
        }

        if (Path.IsPathRooted(normalizedEntry))
        {
            try
            {
                return string.Equals(Path.GetFullPath(executablePath.Trim()), normalizedEntry, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        return string.Equals(NormalizeProcessName(executablePath), normalizedEntry, StringComparison.OrdinalIgnoreCase);
    }

    [JsonIgnore]
    public bool HasPresetReference => !string.IsNullOrWhiteSpace(PresetName) || !string.IsNullOrWhiteSpace(PresetFile);

    private static bool MatchesEntry(RunningProcessInfo process, List<string> entries, bool matchPath)
    {
        foreach (var raw in entries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (matchPath)
            {
                if (MatchesExecutable(raw, process.ExecutablePath))
                {
                    return true;
                }

                // Only bare names may fall back to the process name; a configured full path
                // must match the running executable path, not any process with the same file name.
                if (!Path.IsPathRooted(raw.Trim())
                    && string.Equals(NormalizeProcessName(raw), NormalizeProcessName(process.Name), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (string.Equals(NormalizeProcessName(raw), NormalizeProcessName(process.Name), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasEntries(List<string> entries) => entries.Any(entry => !string.IsNullOrWhiteSpace(entry));
}

/// <summary>
/// Snapshot of one running process used for profile matching.
/// </summary>
public sealed record RunningProcessInfo(int ProcessId, string Name, string? ExecutablePath = null, int ParentProcessId = 0);

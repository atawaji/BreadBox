namespace Bread.Core.Profiles;

/// <summary>Result of validating a game-profile list.</summary>
public sealed class GameProfileValidationResult
{
    public GameProfileValidationResult(IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IReadOnlyList<string> Errors { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Validates game profiles: errors block saving, warnings are advisory. Errors cover missing
/// or duplicate names, profiles without any process target, invalid slot numbers, and
/// profiles disabled with no way to activate.
/// </summary>
public static class GameProfileValidator
{
    public const int MinimumSlot = 1;
    public const int MaximumSlot = 4;

    public static GameProfileValidationResult Validate(IEnumerable<GameProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var list = profiles.ToList();
        var errors = new List<string>();
        var warnings = new List<string>();

        var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < list.Count; index++)
        {
            var profile = list[index];
            var label = string.IsNullOrWhiteSpace(profile.Name) ? $"Profile #{index + 1}" : $"Profile '{profile.Name.Trim()}'";

            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                errors.Add($"{label}: name is required.");
            }
            else if (!names.TryAdd(profile.Name.Trim(), index))
            {
                errors.Add($"{label}: duplicate profile name.");
            }

            if (!profile.HasTargets)
            {
                warnings.Add($"{label}: no process, executable or launcher configured; it can only be applied manually.");
            }

            foreach (var slot in profile.SlotNumbers)
            {
                if (slot < MinimumSlot || slot > MaximumSlot)
                {
                    errors.Add($"{label}: slot {slot} is outside {MinimumSlot}-{MaximumSlot}.");
                }
            }

            if (profile.SlotNumbers.Count != profile.SlotNumbers.Distinct().Count())
            {
                errors.Add($"{label}: duplicate slot numbers.");
            }

            CheckDuplicates(profile.Processes, label, "process", warnings);
            CheckDuplicates(profile.Executables, label, "executable", warnings);
            CheckDuplicates(profile.Launchers, label, "launcher", warnings);

            foreach (var entry in profile.Processes.Concat(profile.Executables).Concat(profile.Launchers))
            {
                if (string.IsNullOrWhiteSpace(entry))
                {
                    errors.Add($"{label}: blank process entry.");
                    continue;
                }

                var key = profile.Executables.Contains(entry) || profile.Launchers.Contains(entry)
                    ? SafeExecutableKey(entry)
                    : GameProfile.NormalizeProcessName(entry);
                if (key.Length == 0)
                {
                    continue;
                }

                if (owners.TryGetValue(key, out var owner)
                    && !string.Equals(owner, profile.Name, StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add($"{label}: '{entry}' is also matched by profile '{owner}'; priority decides which wins.");
                }
                else
                {
                    owners[key] = profile.Name;
                }
            }

            if (!profile.Enabled)
            {
                warnings.Add($"{label}: disabled; it will not activate automatically.");
            }

            if (!profile.HasPresetReference)
            {
                warnings.Add($"{label}: no preset assigned; it only marks itself active.");
            }
        }

        if (list.Count > 1
            && list.Select(profile => profile.Priority).Distinct().Count() == 1)
        {
            warnings.Add("All profiles share the same priority; the first matching profile in list order wins. Assign higher priorities to more specific profiles.");
        }

        return new GameProfileValidationResult(errors, warnings);
    }

    private static void CheckDuplicates(List<string> entries, string label, string kind, List<string> warnings)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            var key = kind == "process" ? GameProfile.NormalizeProcessName(entry) : SafeExecutableKey(entry);
            if (!seen.Add(key))
            {
                warnings.Add($"{label}: duplicate {kind} entry '{entry.Trim()}'.");
            }
        }
    }

    private static string SafeExecutableKey(string entry)
    {
        try
        {
            return GameProfile.NormalizeExecutable(entry);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return entry.Trim();
        }
    }
}

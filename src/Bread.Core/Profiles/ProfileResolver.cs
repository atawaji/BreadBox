namespace Bread.Core.Profiles;

/// <summary>
/// Pure, deterministic game-profile resolver. Selection order is: enabled profiles only,
/// slot filter applied, priority descending, then original list order (ties keep the earlier
/// profile, matching legacy first-match behavior for equal priorities).
/// </summary>
public static class ProfileResolver
{
    /// <summary>
    /// Resolves the winning profile for a slot (or for any slot when <paramref name="slotNumber"/>
    /// is <see langword="null"/>) from the current process snapshot.
    /// </summary>
    public static GameProfile? Resolve(
        IEnumerable<GameProfile> profiles,
        IEnumerable<RunningProcessInfo> runningProcesses,
        uint? slotNumber = null)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(runningProcesses);

        var snapshot = runningProcesses as IReadOnlyList<RunningProcessInfo> ?? runningProcesses.ToList();
        GameProfile? best = null;
        foreach (var profile in profiles)
        {
            if (!profile.Enabled || !profile.HasTargets)
            {
                continue;
            }

            if (slotNumber is { } slot && !profile.AppliesToSlot(slot))
            {
                continue;
            }

            if (!profile.MatchesAny(snapshot))
            {
                continue;
            }

            if (best is null || profile.Priority > best.Priority)
            {
                best = profile;
            }
        }

        return best;
    }

    /// <summary>
    /// Resolves one winning profile per slot number.
    /// </summary>
    public static IReadOnlyDictionary<uint, GameProfile> ResolveAll(
        IEnumerable<GameProfile> profiles,
        IEnumerable<RunningProcessInfo> runningProcesses,
        IEnumerable<uint> slotNumbers)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(runningProcesses);
        ArgumentNullException.ThrowIfNull(slotNumbers);

        var profileList = profiles as IReadOnlyList<GameProfile> ?? profiles.ToList();
        var snapshot = runningProcesses as IReadOnlyList<RunningProcessInfo> ?? runningProcesses.ToList();
        var result = new Dictionary<uint, GameProfile>();
        foreach (var slot in slotNumbers)
        {
            if (Resolve(profileList, snapshot, slot) is { } match)
            {
                result[slot] = match;
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the global ordering used for resolution: enabled profiles with targets,
    /// priority descending, original order preserved for ties.
    /// </summary>
    public static IReadOnlyList<GameProfile> OrderByPriority(IEnumerable<GameProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return profiles
            .Select((profile, index) => (profile, index))
            .Where(item => item.profile.Enabled && item.profile.HasTargets)
            .OrderByDescending(item => item.profile.Priority)
            .ThenBy(item => item.index)
            .Select(item => item.profile)
            .ToList();
    }
}

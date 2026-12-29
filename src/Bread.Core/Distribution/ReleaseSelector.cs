namespace Bread.Core.Distribution;

/// <summary>
/// Picks the newest release for a channel, decides whether it is newer than the running
/// version and selects the archive asset that matches the current architecture.
/// </summary>
public static class ReleaseSelector
{
    public const string WinX64 = "win-x64";
    public const string WinArm64 = "win-arm64";

    public static ReleaseInfo? SelectLatest(IEnumerable<ReleaseInfo> releases, UpdateChannel channel)
    {
        ArgumentNullException.ThrowIfNull(releases);
        return releases
            .Where(release => release is not null && !release.IsDraft && MatchesChannel(release, channel))
            .OrderByDescending(release => release.Version)
            .FirstOrDefault();
    }

    /// <summary>
    /// Stable receives only normal releases on the Stable channel; Preview receives every
    /// non-draft release, so a newer stable release also reaches Preview subscribers.
    /// </summary>
    public static bool MatchesChannel(ReleaseInfo release, UpdateChannel channel)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (channel == UpdateChannel.Preview)
        {
            return true;
        }

        return release.Channel == UpdateChannel.Stable
            && !release.IsPrerelease
            && !release.Version.IsPrerelease;
    }

    public static bool IsUpdateAvailable(SemanticVersion current, ReleaseInfo candidate)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Version.CompareTo(current) > 0;
    }

    /// <summary>
    /// Selects the zip package for <paramref name="architecture"/> (for example
    /// <c>Bread-2.1.0-win-x64.zip</c>), falling back to any Bread zip that names the architecture.
    /// </summary>
    public static ReleaseAsset? SelectPackageAsset(ReleaseInfo release, string architecture = WinX64)
    {
        ArgumentNullException.ThrowIfNull(release);
        var arch = string.IsNullOrWhiteSpace(architecture) ? WinX64 : architecture.Trim();
        var assets = release.Assets ?? Array.Empty<ReleaseAsset>();
        var exactName = $"Bread-{release.Version}-{arch}.zip";
        var exact = assets.FirstOrDefault(asset =>
            string.Equals(asset.Name, exactName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        return assets.FirstOrDefault(asset =>
                asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && asset.Name.StartsWith("Bread-", StringComparison.OrdinalIgnoreCase)
                && asset.Name.Contains(arch, StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(asset =>
                asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && asset.Name.Contains(arch, StringComparison.OrdinalIgnoreCase));
    }
}

namespace Bread.Core.Distribution;

/// <summary>Update channel a client subscribes to.</summary>
public enum UpdateChannel
{
    /// <summary>Only normal (non-prerelease) releases on the Stable channel.</summary>
    Stable,

    /// <summary>Prerelease and stable releases, newest version first.</summary>
    Preview,
}

/// <summary>Feed document flavor accepted by <see cref="ReleaseFeedParser"/>.</summary>
public enum ReleaseFeedFormat
{
    Auto,
    Custom,
    GitHub,
}

/// <summary>Helpers for persisting and displaying <see cref="UpdateChannel"/> names.</summary>
public static class UpdateChannels
{
    public const string StableName = "Stable";
    public const string PreviewName = "Preview";

    public static IReadOnlyList<string> Names { get; } = new[] { StableName, PreviewName };

    public static bool TryParse(string? text, out UpdateChannel channel)
    {
        if (string.Equals(text?.Trim(), StableName, StringComparison.OrdinalIgnoreCase))
        {
            channel = UpdateChannel.Stable;
            return true;
        }

        if (string.Equals(text?.Trim(), PreviewName, StringComparison.OrdinalIgnoreCase))
        {
            channel = UpdateChannel.Preview;
            return true;
        }

        channel = UpdateChannel.Stable;
        return false;
    }

    public static UpdateChannel ParseOrDefault(string? text) =>
        TryParse(text, out var channel) ? channel : UpdateChannel.Stable;

    public static string ToName(UpdateChannel channel) =>
        channel == UpdateChannel.Preview ? PreviewName : StableName;
}

/// <summary>One downloadable file attached to a release.</summary>
/// <param name="Name">File name shown to the user (already sanitized to a leaf name).</param>
/// <param name="DownloadUrl">Absolute HTTP(S) URL of the file.</param>
/// <param name="Sha256">Lowercase hex SHA-256 digest, or empty when the feed does not publish one.</param>
/// <param name="SizeBytes">Declared size in bytes, or 0 when unknown.</param>
public sealed record ReleaseAsset(string Name, string DownloadUrl, string Sha256, long SizeBytes);

/// <summary>Normalized release entry from either feed format.</summary>
public sealed record ReleaseInfo(
    SemanticVersion Version,
    UpdateChannel Channel,
    string Title,
    string Notes,
    DateTimeOffset PublishedUtc,
    string ReleaseUrl,
    IReadOnlyList<ReleaseAsset> Assets,
    bool IsDraft = false,
    bool IsPrerelease = false);

/// <summary>Result of parsing a release feed document; failures carry a human-readable error.</summary>
public sealed record ReleaseFeedParseResult(bool Success, IReadOnlyList<ReleaseInfo> Releases, string? Error)
{
    public static ReleaseFeedParseResult Ok(IReadOnlyList<ReleaseInfo> releases) =>
        new(true, releases, null);

    public static ReleaseFeedParseResult Fail(string error) =>
        new(false, Array.Empty<ReleaseInfo>(), error);
}

/// <summary>Outcome category of a release check.</summary>
public enum UpdateCheckStatus
{
    UpdateAvailable,
    UpToDate,
    NoReleases,
    Failed,
}

/// <summary>Outcome of checking the release feed for the selected channel.</summary>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    SemanticVersion CurrentVersion,
    UpdateChannel Channel,
    ReleaseInfo? Latest,
    string Message,
    DateTimeOffset CheckedUtc)
{
    public bool Success => Status != UpdateCheckStatus.Failed;

    public bool IsUpdateAvailable => Status == UpdateCheckStatus.UpdateAvailable;
}

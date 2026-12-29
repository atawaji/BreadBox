namespace Bread.Core.Distribution;

using System.Globalization;
using System.Text.Json;

/// <summary>
/// Parses the project's own <c>bread-release-feed</c> schema 1 documents and the GitHub
/// Releases API array into the same <see cref="ReleaseInfo"/> model. Both parsers fail
/// closed: malformed documents return an error instead of partial or guessed data.
/// </summary>
public static class ReleaseFeedParser
{
    public const string CustomSchema = "bread-release-feed";
    public const int SupportedCustomSchemaVersion = 1;
    public const int MaxReleases = 500;
    public const int MaxAssetsPerRelease = 32;
    public const int MaxNotesLength = 30000;

    public static ReleaseFeedParseResult Parse(string json, ReleaseFeedFormat format = ReleaseFeedFormat.Auto)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return ReleaseFeedParseResult.Fail("Release feed is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 32,
            });
        }
        catch (JsonException exception)
        {
            return ReleaseFeedParseResult.Fail($"Release feed is not valid JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            var resolved = format;
            if (resolved == ReleaseFeedFormat.Auto)
            {
                resolved = root.ValueKind switch
                {
                    JsonValueKind.Array => ReleaseFeedFormat.GitHub,
                    JsonValueKind.Object => ReleaseFeedFormat.Custom,
                    _ => ReleaseFeedFormat.Auto,
                };
            }

            if (resolved == ReleaseFeedFormat.Auto)
            {
                return ReleaseFeedParseResult.Fail(
                    "Release feed must be a bread-release-feed JSON object or a GitHub releases array.");
            }

            return resolved == ReleaseFeedFormat.Custom ? ParseCustom(root) : ParseGitHub(root);
        }
    }

    private static ReleaseFeedParseResult ParseCustom(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return ReleaseFeedParseResult.Fail("A bread-release-feed document must be a JSON object.");
        }

        if (!string.Equals(GetString(root, "schema"), CustomSchema, StringComparison.Ordinal))
        {
            return ReleaseFeedParseResult.Fail($"Release feed schema must be '{CustomSchema}'.");
        }

        if (!TryGetInt64(root, "schemaVersion", out var schemaVersion)
            || schemaVersion != SupportedCustomSchemaVersion)
        {
            return ReleaseFeedParseResult.Fail(
                $"Unsupported release feed schema version; expected {SupportedCustomSchemaVersion}.");
        }

        if (!root.TryGetProperty("releases", out var releasesElement)
            || releasesElement.ValueKind != JsonValueKind.Array)
        {
            return ReleaseFeedParseResult.Fail("Release feed is missing the releases array.");
        }

        var count = releasesElement.GetArrayLength();
        if (count > MaxReleases)
        {
            return ReleaseFeedParseResult.Fail($"Release feed lists more than {MaxReleases} releases.");
        }

        var releases = new List<ReleaseInfo>(count);
        var index = 0;
        foreach (var element in releasesElement.EnumerateArray())
        {
            index++;
            if (element.ValueKind != JsonValueKind.Object)
            {
                return ReleaseFeedParseResult.Fail($"Release entry #{index} must be a JSON object.");
            }

            var versionText = GetString(element, "version");
            if (!SemanticVersion.TryParse(versionText, out var version))
            {
                return ReleaseFeedParseResult.Fail(
                    $"Release entry #{index} has an invalid or missing version '{versionText}'.");
            }

            var channelText = GetString(element, "channel");
            UpdateChannel channel;
            if (string.IsNullOrWhiteSpace(channelText))
            {
                channel = version.IsPrerelease ? UpdateChannel.Preview : UpdateChannel.Stable;
            }
            else if (!UpdateChannels.TryParse(channelText, out channel))
            {
                return ReleaseFeedParseResult.Fail(
                    $"Release {version} has an unknown channel '{channelText}'; expected Stable or Preview.");
            }

            var draft = GetBool(element, "draft");
            var prerelease = GetBool(element, "prerelease")
                || channel == UpdateChannel.Preview
                || version.IsPrerelease;
            var title = GetString(element, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                title = $"Bread {version}";
            }

            var notes = Truncate(GetString(element, "notes"));
            var published = ParseDate(element, "publishedUtc");
            var releaseUrl = GetString(element, "url");
            var assetsResult = ParseAssets(element, version);
            if (!assetsResult.Success)
            {
                return ReleaseFeedParseResult.Fail(assetsResult.Error!);
            }

            releases.Add(new ReleaseInfo(
                version,
                channel,
                title,
                notes,
                published,
                releaseUrl,
                assetsResult.Assets,
                draft,
                prerelease));
        }

        return ReleaseFeedParseResult.Ok(releases);
    }

    private static ReleaseFeedParseResult ParseGitHub(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return ReleaseFeedParseResult.Fail("GitHub releases feed must be a JSON array.");
        }

        var count = root.GetArrayLength();
        if (count > MaxReleases)
        {
            return ReleaseFeedParseResult.Fail($"GitHub releases feed lists more than {MaxReleases} releases.");
        }

        var releases = new List<ReleaseInfo>(count);
        foreach (var element in root.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (GetBool(element, "draft"))
            {
                continue;
            }

            var tag = GetString(element, "tag_name");
            if (!SemanticVersion.TryParse(tag, out var version))
            {
                continue;
            }

            var prerelease = GetBool(element, "prerelease") || version.IsPrerelease;
            var channel = prerelease ? UpdateChannel.Preview : UpdateChannel.Stable;
            var title = GetString(element, "name");
            if (string.IsNullOrWhiteSpace(title))
            {
                title = $"Bread {version}";
            }

            var notes = Truncate(GetString(element, "body"));
            var published = ParseDate(element, "published_at");
            var releaseUrl = GetString(element, "html_url");
            var assets = new List<ReleaseAsset>();
            if (element.TryGetProperty("assets", out var assetsElement)
                && assetsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var assetElement in assetsElement.EnumerateArray())
                {
                    if (assets.Count >= MaxAssetsPerRelease)
                    {
                        break;
                    }

                    if (assetElement.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var name = LeafName(GetString(assetElement, "name"));
                    var url = GetString(assetElement, "browser_download_url");
                    if (name.Length == 0 || !IsHttpUrl(url))
                    {
                        continue;
                    }

                    var digest = PackageIntegrity.NormalizeSha256(GetString(assetElement, "digest"));
                    var size = TryGetInt64(assetElement, "size", out var declaredSize) && declaredSize > 0
                        ? declaredSize
                        : 0;
                    assets.Add(new ReleaseAsset(name, url, digest, size));
                }
            }

            releases.Add(new ReleaseInfo(
                version,
                channel,
                title,
                notes,
                published,
                releaseUrl,
                assets,
                IsDraft: false,
                IsPrerelease: prerelease));
        }

        return ReleaseFeedParseResult.Ok(releases);
    }

    private static (bool Success, IReadOnlyList<ReleaseAsset> Assets, string? Error) ParseAssets(
        JsonElement release,
        SemanticVersion version)
    {
        if (!release.TryGetProperty("assets", out var assetsElement))
        {
            return (true, Array.Empty<ReleaseAsset>(), null);
        }

        if (assetsElement.ValueKind != JsonValueKind.Array)
        {
            return (false, Array.Empty<ReleaseAsset>(), $"Release {version} assets must be an array.");
        }

        if (assetsElement.GetArrayLength() > MaxAssetsPerRelease)
        {
            return (false, Array.Empty<ReleaseAsset>(), $"Release {version} lists more than {MaxAssetsPerRelease} assets.");
        }

        var assets = new List<ReleaseAsset>();
        var index = 0;
        foreach (var assetElement in assetsElement.EnumerateArray())
        {
            index++;
            if (assetElement.ValueKind != JsonValueKind.Object)
            {
                return (false, Array.Empty<ReleaseAsset>(), $"Release {version} asset #{index} must be a JSON object.");
            }

            var name = LeafName(GetString(assetElement, "name"));
            if (name.Length == 0)
            {
                return (false, Array.Empty<ReleaseAsset>(), $"Release {version} asset #{index} is missing its name.");
            }

            var url = GetString(assetElement, "url");
            if (!IsHttpUrl(url))
            {
                return (false, Array.Empty<ReleaseAsset>(), $"Release {version} asset '{name}' has an invalid download URL.");
            }

            var sha256 = PackageIntegrity.NormalizeSha256(GetString(assetElement, "sha256"));
            var size = TryGetInt64(assetElement, "sizeBytes", out var declaredSize) && declaredSize > 0
                ? declaredSize
                : 0;
            assets.Add(new ReleaseAsset(name, url, sha256, size));
        }

        return (true, assets, null);
    }

    private static string LeafName(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        var slash = trimmed.LastIndexOfAny(new[] { '/', '\\' });
        return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static string Truncate(string value) =>
        value.Length <= MaxNotesLength ? value : value[..MaxNotesLength];

    private static string GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty
            : string.Empty;

    private static bool GetBool(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property)
        && property.ValueKind == JsonValueKind.True;

    private static bool TryGetInt64(JsonElement element, string propertyName, out long value)
    {
        value = 0;
        return element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetInt64(out value);
    }

    private static DateTimeOffset ParseDate(JsonElement element, string propertyName)
    {
        var text = GetString(element, propertyName);
        if (text.Length > 0
            && DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }

        return DateTimeOffset.UnixEpoch;
    }
}

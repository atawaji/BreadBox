namespace Bread.Core.Tests;

using System.IO.Compression;
using System.Text;
using Bread.Core.Distribution;
using Bread.Core.Settings;

public sealed class DistributionTests
{
    private const string SampleHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    // ---------------------------------------------------------------- SemanticVersion

    [Theory]
    [InlineData("1.2.3", 1, 2, 3, "", "")]
    [InlineData("v2.0.0", 2, 0, 0, "", "")]
    [InlineData("V2.0.0", 2, 0, 0, "", "")]
    [InlineData("2.0.0-pre", 2, 0, 0, "pre", "")]
    [InlineData("1.0.0-alpha.1", 1, 0, 0, "alpha.1", "")]
    [InlineData("1.0.0+build.5", 1, 0, 0, "", "build.5")]
    [InlineData("  1.0.0-rc.1+sha.abc  ", 1, 0, 0, "rc.1", "sha.abc")]
    public void SemanticVersion_ParsesValidVersions(
        string text,
        int major,
        int minor,
        int patch,
        string prerelease,
        string build)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(patch, version.Patch);
        Assert.Equal(prerelease, version.Prerelease);
        Assert.Equal(build, version.BuildMetadata);
        Assert.Equal(prerelease.Length > 0, version.IsPrerelease);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("01.0.0")]
    [InlineData("1.00.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0-alpha+")]
    [InlineData("1.0.0.0")]
    [InlineData("v")]
    [InlineData("abc")]
    [InlineData("-1.0.0")]
    public void SemanticVersion_RejectsInvalidVersions(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out _));
    }

    [Fact]
    public void SemanticVersion_ParseThrowsOnInvalidText()
    {
        Assert.Throws<FormatException>(() => SemanticVersion.Parse("not-a-version"));
    }

    [Fact]
    public void SemanticVersion_RoundTripsToString()
    {
        var version = SemanticVersion.Parse("2.1.0-preview.3+sha.abcdef");
        Assert.Equal("2.1.0-preview.3+sha.abcdef", version.ToString());
        Assert.Equal("2.1.0", SemanticVersion.Parse("2.1.0").ToString());
    }

    [Fact]
    public void SemanticVersion_OrdersByPrecedenceIncludingPrereleaseIdentifiers()
    {
        var ordered = new[]
        {
            "1.0.0-alpha",
            "1.0.0-alpha.1",
            "1.0.0-alpha.beta",
            "1.0.0-beta",
            "1.0.0-beta.2",
            "1.0.0-beta.11",
            "1.0.0-rc.1",
            "1.0.0",
            "1.0.1",
            "1.1.0",
            "2.0.0",
        }.Select(SemanticVersion.Parse).ToArray();

        for (var index = 0; index < ordered.Length - 1; index++)
        {
            Assert.True(
                ordered[index].CompareTo(ordered[index + 1]) < 0,
                $"{ordered[index]} should sort before {ordered[index + 1]}");
        }
    }

    [Fact]
    public void SemanticVersion_BuildMetadataIsIgnoredForOrderingButKeptForEquality()
    {
        var left = SemanticVersion.Parse("1.0.0+aaa");
        var right = SemanticVersion.Parse("1.0.0+bbb");

        Assert.Equal(0, left.CompareTo(right));
        Assert.NotEqual(left, right);
        Assert.Equal(SemanticVersion.Parse("1.0.0+aaa"), left);
        Assert.Equal(SemanticVersion.Parse("1.0.0+aaa").GetHashCode(), left.GetHashCode());
        Assert.True(SemanticVersion.Parse("1.0.0").CompareTo(null) > 0);
    }

    // ---------------------------------------------------------------- PackageIntegrity

    [Theory]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", SampleHash)]
    [InlineData("sha256:" + SampleHash, SampleHash)]
    [InlineData("SHA256:0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", SampleHash)]
    [InlineData("  " + SampleHash + "  ", SampleHash)]
    public void PackageIntegrity_NormalizesSha256(string input, string expected)
    {
        Assert.Equal(expected, PackageIntegrity.NormalizeSha256(input));
        Assert.True(PackageIntegrity.IsValidSha256(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("sha256:zzzz")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public void PackageIntegrity_RejectsMalformedDigests(string? input)
    {
        Assert.Equal(string.Empty, PackageIntegrity.NormalizeSha256(input));
        Assert.False(PackageIntegrity.IsValidSha256(input));
    }

    [Fact]
    public void PackageIntegrity_HashesAndVerifiesFiles()
    {
        using var temp = new TempDirectory();
        var path = temp.File("payload.bin");
        File.WriteAllText(path, "bread");
        var digest = PackageIntegrity.ComputeFileSha256(path);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("bread")));

        Assert.Equal(expected, digest);
        Assert.True(PackageIntegrity.VerifyFileSha256(path, digest));
        Assert.True(PackageIntegrity.VerifyFileSha256(path, "sha256:" + digest.ToUpperInvariant()));
        Assert.True(PackageIntegrity.FixedTimeEqualsSha256(digest, digest));
        Assert.False(PackageIntegrity.VerifyFileSha256(path, new string('0', 64)));
        Assert.False(PackageIntegrity.VerifyFileSha256(temp.File("missing.bin"), digest));
        Assert.False(PackageIntegrity.FixedTimeEqualsSha256("bad", digest));
    }

    // ---------------------------------------------------------------- ReleaseFeedParser

    [Fact]
    public void ReleaseFeedParser_ParsesCustomFeed()
    {
        var json = $$"""
            {
              "schema": "bread-release-feed",
              "schemaVersion": 1,
              "releases": [
                {
                  "version": "2.1.0",
                  "channel": "Stable",
                  "title": "Bread 2.1",
                  "notes": "Fixes and polish.",
                  "publishedUtc": "2026-02-03T04:05:06Z",
                  "url": "https://example.test/releases/2.1.0",
                  "assets": [
                    {
                      "name": "Bread-2.1.0-win-x64.zip",
                      "url": "https://example.test/Bread-2.1.0-win-x64.zip",
                      "sha256": "{{SampleHash}}",
                      "sizeBytes": 1024
                    }
                  ]
                },
                {
                  "version": "2.2.0-preview.1"
                }
              ]
            }
            """;

        var result = ReleaseFeedParser.Parse(json);

        Assert.True(result.Success);
        Assert.Equal(2, result.Releases.Count);
        var stable = result.Releases[0];
        Assert.Equal(SemanticVersion.Parse("2.1.0"), stable.Version);
        Assert.Equal(UpdateChannel.Stable, stable.Channel);
        Assert.Equal("Bread 2.1", stable.Title);
        Assert.Equal("Fixes and polish.", stable.Notes);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero), stable.PublishedUtc);
        Assert.Equal("https://example.test/releases/2.1.0", stable.ReleaseUrl);
        Assert.False(stable.IsDraft);
        Assert.False(stable.IsPrerelease);
        var asset = Assert.Single(stable.Assets);
        Assert.Equal("Bread-2.1.0-win-x64.zip", asset.Name);
        Assert.Equal(SampleHash, asset.Sha256);
        Assert.Equal(1024, asset.SizeBytes);

        var preview = result.Releases[1];
        Assert.Equal(UpdateChannel.Preview, preview.Channel);
        Assert.Equal("Bread 2.2.0-preview.1", preview.Title);
        Assert.True(preview.IsPrerelease);
        Assert.Empty(preview.Assets);
        Assert.Equal(DateTimeOffset.UnixEpoch, preview.PublishedUtc);
    }

    [Fact]
    public void ReleaseFeedParser_TruncatesOversizedNotesAndSanitizesAssetNames()
    {
        var notes = new string('n', ReleaseFeedParser.MaxNotesLength + 50);
        var json = $$"""
            {
              "schema": "bread-release-feed",
              "schemaVersion": 1,
              "releases": [
                {
                  "version": "1.0.0",
                  "notes": "{{notes}}",
                  "assets": [
                    { "name": "nested/path/Bread-1.0.0-win-x64.zip", "url": "https://example.test/a.zip" }
                  ]
                }
              ]
            }
            """;

        var result = ReleaseFeedParser.Parse(json);

        Assert.True(result.Success);
        var release = Assert.Single(result.Releases);
        Assert.Equal(ReleaseFeedParser.MaxNotesLength, release.Notes.Length);
        Assert.Equal("Bread-1.0.0-win-x64.zip", Assert.Single(release.Assets).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    public void ReleaseFeedParser_FailsClosedOnMalformedDocuments(string json)
    {
        var result = ReleaseFeedParser.Parse(json);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Releases);
    }

    [Theory]
    [InlineData("""{ "schema": "other", "schemaVersion": 1, "releases": [] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 2, "releases": [] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "releases": [] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1 }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": {} }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [1] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "nope" }] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "1.0.0", "channel": "Nightly" }] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "1.0.0", "assets": {} }] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "1.0.0", "assets": [1] }] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "1.0.0", "assets": [{ "name": "", "url": "https://example.test/a.zip" }] }] }""")]
    [InlineData("""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "1.0.0", "assets": [{ "name": "a.zip", "url": "file:///c:/a.zip" }] }] }""")]
    public void ReleaseFeedParser_CustomFeedRejectsInvalidStructures(string json)
    {
        var result = ReleaseFeedParser.Parse(json, ReleaseFeedFormat.Custom);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void ReleaseFeedParser_CustomFeedRejectsExcessiveAssetOrReleaseCounts()
    {
        var assets = string.Join(",", Enumerable.Range(0, ReleaseFeedParser.MaxAssetsPerRelease + 1)
            .Select(index => $$"""{ "name": "a{{index}}.zip", "url": "https://example.test/a.zip" }"""));
        var tooManyAssets = $$"""
            { "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{ "version": "1.0.0", "assets": [{{assets}}] }] }
            """;
        Assert.False(ReleaseFeedParser.Parse(tooManyAssets).Success);

        var releases = string.Join(",", Enumerable.Range(0, ReleaseFeedParser.MaxReleases + 1)
            .Select(_ => """{ "version": "1.0.0" }"""));
        var tooManyReleases = $$"""{ "schema": "bread-release-feed", "schemaVersion": 1, "releases": [{{releases}}] }""";
        Assert.False(ReleaseFeedParser.Parse(tooManyReleases).Success);
    }

    [Fact]
    public void ReleaseFeedParser_ParsesGitHubReleasesArray()
    {
        var json = $$"""
            [
              {
                "tag_name": "v2.1.0",
                "name": "Bread 2.1",
                "body": "Release notes",
                "draft": false,
                "prerelease": false,
                "published_at": "2026-03-01T10:00:00Z",
                "html_url": "https://github.com/atawaji/BreadBox/releases/tag/v2.1.0",
                "assets": [
                  {
                    "name": "Bread-2.1.0-win-x64.zip",
                    "browser_download_url": "https://github.com/atawaji/BreadBox/releases/download/v2.1.0/Bread-2.1.0-win-x64.zip",
                    "digest": "sha256:{{SampleHash.ToUpperInvariant()}}",
                    "size": 2048
                  },
                  {
                    "name": "notes.txt",
                    "browser_download_url": "not-a-url",
                    "size": 10
                  }
                ]
              },
              {
                "tag_name": "v2.2.0-preview.1",
                "name": "",
                "prerelease": true,
                "published_at": "2026-03-02T10:00:00Z",
                "assets": []
              },
              {
                "tag_name": "v9.9.9",
                "draft": true,
                "assets": []
              },
              {
                "tag_name": "not-semver",
                "assets": []
              }
            ]
            """;

        var result = ReleaseFeedParser.Parse(json);

        Assert.True(result.Success);
        Assert.Equal(2, result.Releases.Count);

        var stable = result.Releases[0];
        Assert.Equal("2.1.0", stable.Version.ToString());
        Assert.Equal(UpdateChannel.Stable, stable.Channel);
        Assert.Equal("Bread 2.1", stable.Title);
        Assert.Equal("Release notes", stable.Notes);
        Assert.Equal("https://github.com/atawaji/BreadBox/releases/tag/v2.1.0", stable.ReleaseUrl);
        var asset = Assert.Single(stable.Assets);
        Assert.Equal(SampleHash, asset.Sha256);
        Assert.Equal(2048, asset.SizeBytes);

        var preview = result.Releases[1];
        Assert.Equal(UpdateChannel.Preview, preview.Channel);
        Assert.True(preview.IsPrerelease);
        Assert.Equal("Bread 2.2.0-preview.1", preview.Title);
    }

    [Fact]
    public void ReleaseFeedParser_GitHubFeedRejectsNonArrayAndHonorsFormatOverride()
    {
        Assert.False(ReleaseFeedParser.Parse("{}", ReleaseFeedFormat.GitHub).Success);
        Assert.False(ReleaseFeedParser.Parse("[]", ReleaseFeedFormat.Custom).Success);
        var empty = ReleaseFeedParser.Parse("[]");
        Assert.True(empty.Success);
        Assert.Empty(empty.Releases);
    }

    // ---------------------------------------------------------------- ReleaseSelector

    private static ReleaseInfo Release(
        string version,
        UpdateChannel channel,
        bool draft = false,
        bool prerelease = false,
        params ReleaseAsset[] assets) =>
        new(
            SemanticVersion.Parse(version),
            channel,
            $"Bread {version}",
            string.Empty,
            DateTimeOffset.UnixEpoch,
            string.Empty,
            assets,
            draft,
            prerelease);

    [Fact]
    public void ReleaseSelector_StableIgnoresPrereleaseAndDrafts()
    {
        var releases = new[]
        {
            Release("2.0.0", UpdateChannel.Stable),
            Release("2.1.0-preview.1", UpdateChannel.Preview, prerelease: true),
            Release("2.1.0", UpdateChannel.Stable, draft: true),
            Release("2.1.0", UpdateChannel.Preview, prerelease: true),
        };

        var latest = ReleaseSelector.SelectLatest(releases, UpdateChannel.Stable);

        Assert.NotNull(latest);
        Assert.Equal("2.0.0", latest.Version.ToString());
        Assert.True(ReleaseSelector.IsUpdateAvailable(SemanticVersion.Parse("1.9.0"), latest));
        Assert.False(ReleaseSelector.IsUpdateAvailable(SemanticVersion.Parse("2.0.0"), latest));
        Assert.False(ReleaseSelector.IsUpdateAvailable(SemanticVersion.Parse("2.1.0"), latest));
    }

    [Fact]
    public void ReleaseSelector_PreviewPicksNewestAcrossBothChannels()
    {
        var releases = new[]
        {
            Release("2.0.0", UpdateChannel.Stable),
            Release("2.1.0-preview.1", UpdateChannel.Preview, prerelease: true),
            Release("2.0.5", UpdateChannel.Stable),
            Release("3.0.0", UpdateChannel.Stable, draft: true),
        };

        var latest = ReleaseSelector.SelectLatest(releases, UpdateChannel.Preview);

        Assert.NotNull(latest);
        Assert.Equal("2.1.0-preview.1", latest.Version.ToString());
        Assert.Null(ReleaseSelector.SelectLatest(Array.Empty<ReleaseInfo>(), UpdateChannel.Preview));
    }

    [Fact]
    public void ReleaseSelector_MatchesChannelRules()
    {
        var stable = Release("1.0.0", UpdateChannel.Stable);
        var preview = Release("1.1.0-preview.1", UpdateChannel.Preview, prerelease: true);
        var mislabeled = Release("1.2.0", UpdateChannel.Preview, prerelease: false);

        Assert.True(ReleaseSelector.MatchesChannel(stable, UpdateChannel.Stable));
        Assert.True(ReleaseSelector.MatchesChannel(stable, UpdateChannel.Preview));
        Assert.False(ReleaseSelector.MatchesChannel(preview, UpdateChannel.Stable));
        Assert.False(ReleaseSelector.MatchesChannel(mislabeled, UpdateChannel.Stable));
        Assert.True(ReleaseSelector.MatchesChannel(preview, UpdateChannel.Preview));
    }

    [Fact]
    public void ReleaseSelector_SelectsPackageAssetForArchitecture()
    {
        var release = Release(
            "2.1.0",
            UpdateChannel.Stable,
            assets: new[]
            {
                new ReleaseAsset("Bread-2.1.0-win-arm64.zip", "https://example.test/arm.zip", string.Empty, 10),
                new ReleaseAsset("Bread-2.1.0-win-x64.zip", "https://example.test/x64.zip", string.Empty, 20),
                new ReleaseAsset("Bread-2.1.0-win-x64.zip.sha256", "https://example.test/x64.sha", string.Empty, 1),
            });

        var x64 = ReleaseSelector.SelectPackageAsset(release, ReleaseSelector.WinX64);
        var arm = ReleaseSelector.SelectPackageAsset(release, ReleaseSelector.WinArm64);

        Assert.NotNull(x64);
        Assert.Equal("Bread-2.1.0-win-x64.zip", x64.Name);
        Assert.NotNull(arm);
        Assert.Equal("Bread-2.1.0-win-arm64.zip", arm.Name);
        Assert.Null(ReleaseSelector.SelectPackageAsset(release, "win-riscv64"));
        Assert.Null(ReleaseSelector.SelectPackageAsset(Release("1.0.0", UpdateChannel.Stable), ReleaseSelector.WinX64));
    }

    [Fact]
    public void ReleaseSelector_AssetFallbackAcceptsAnyZipNamingTheArchitecture()
    {
        var release = Release(
            "2.1.0",
            UpdateChannel.Stable,
            assets: new[]
            {
                new ReleaseAsset("Bread-portable-win-x64.zip", "https://example.test/a.zip", string.Empty, 10),
            });

        var asset = ReleaseSelector.SelectPackageAsset(release, ReleaseSelector.WinX64);

        Assert.Equal("Bread-portable-win-x64.zip", asset?.Name);
    }

    // ---------------------------------------------------------------- PackageExtractor

    private static void CreateZip(string path, params (string Name, string? Content)[] entries)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
            if (content is null)
            {
                continue;
            }

            using var entryStream = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(content);
            entryStream.Write(bytes, 0, bytes.Length);
        }
    }

    [Fact]
    public void PackageExtractor_ExtractsPackageWithExecutableAtRoot()
    {
        using var temp = new TempDirectory();
        var zip = temp.File("pkg.zip");
        CreateZip(zip, ("Bread.exe", "exe"), ("data/info.txt", "hello"), ("empty/", null));
        var destination = Path.Combine(temp.Path, "extract");

        var result = PackageExtractor.Extract(zip, destination);

        Assert.True(result.Success);
        Assert.Equal(Path.GetFullPath(destination), result.ExtractedRoot);
        Assert.Equal(2, result.FileCount);
        Assert.Equal(8, result.TotalBytes);
        Assert.Equal("exe", File.ReadAllText(Path.Combine(destination, "Bread.exe")));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(destination, "data", "info.txt")));
        Assert.True(Directory.Exists(Path.Combine(destination, "empty")));
    }

    [Fact]
    public void PackageExtractor_AllowsSingleTopLevelFolder()
    {
        using var temp = new TempDirectory();
        var zip = temp.File("pkg.zip");
        CreateZip(zip, ("Bread-2.1.0/Bread.exe", "exe"), ("Bread-2.1.0/sub/a.txt", "a"));
        var destination = Path.Combine(temp.Path, "extract");

        var result = PackageExtractor.Extract(zip, destination);

        Assert.True(result.Success);
        Assert.Equal(Path.Combine(destination, "Bread-2.1.0"), result.ExtractedRoot);
        Assert.True(File.Exists(Path.Combine(result.ExtractedRoot!, "Bread.exe")));
    }

    [Fact]
    public void PackageExtractor_FailsAndCleansWhenExecutableIsMissingOrAmbiguous()
    {
        using var temp = new TempDirectory();
        var missing = temp.File("missing.zip");
        CreateZip(missing, ("data/info.txt", "hello"));
        var dest1 = Path.Combine(temp.Path, "extract1");
        var result1 = PackageExtractor.Extract(missing, dest1);
        Assert.False(result1.Success);
        Assert.Contains("Bread.exe", result1.Error);
        Assert.False(Directory.Exists(dest1));

        var ambiguous = temp.File("ambiguous.zip");
        CreateZip(ambiguous, ("a/Bread.exe", "exe"), ("b/other.txt", "x"));
        var dest2 = Path.Combine(temp.Path, "extract2");
        var result2 = PackageExtractor.Extract(ambiguous, dest2);
        Assert.False(result2.Success);
        Assert.False(Directory.Exists(dest2));
    }

    [Fact]
    public void PackageExtractor_RefusesWhenDestinationAlreadyExists()
    {
        using var temp = new TempDirectory();
        var zip = temp.File("pkg.zip");
        CreateZip(zip, ("Bread.exe", "exe"));
        var destination = Path.Combine(temp.Path, "existing");
        Directory.CreateDirectory(destination);

        var result = PackageExtractor.Extract(zip, destination);

        Assert.False(result.Success);
        Assert.Contains("already exists", result.Error);
        Assert.True(Directory.Exists(destination));
    }

    [Fact]
    public void PackageExtractor_RejectsParentTraversalAndRootedPaths()
    {
        using var temp = new TempDirectory();
        var traversal = temp.File("traversal.zip");
        CreateZip(traversal, ("../evil.txt", "bad"));
        var dest1 = Path.Combine(temp.Path, "extract1");
        var result1 = PackageExtractor.Extract(traversal, dest1);
        Assert.False(result1.Success);
        Assert.False(File.Exists(Path.Combine(temp.Path, "evil.txt")));
        Assert.False(Directory.Exists(dest1));

        var rooted = temp.File("rooted.zip");
        CreateZip(rooted, ("/abs/evil.txt", "bad"));
        var dest2 = Path.Combine(temp.Path, "extract2");
        var result2 = PackageExtractor.Extract(rooted, dest2);
        Assert.False(result2.Success);
        Assert.False(Directory.Exists(dest2));

        var drive = temp.File("drive.zip");
        CreateZip(drive, ("C:/evil.txt", "bad"));
        var dest3 = Path.Combine(temp.Path, "extract3");
        Assert.False(PackageExtractor.Extract(drive, dest3).Success);
        Assert.False(Directory.Exists(dest3));
    }

    [Fact]
    public void PackageExtractor_RejectsSymlinkEntries()
    {
        using var temp = new TempDirectory();
        var zip = temp.File("symlink.zip");
        using (var stream = new FileStream(zip, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("link");
            entry.ExternalAttributes = unchecked((int)0xA1FF0000);
            using (var entryStream = entry.Open())
            {
                entryStream.Write("target"u8);
            }
        }

        var destination = Path.Combine(temp.Path, "extract");
        var result = PackageExtractor.Extract(zip, destination);

        Assert.False(result.Success);
        Assert.Contains("symbolic link", result.Error);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void PackageExtractor_RejectsMissingArchiveAndBlankArguments()
    {
        using var temp = new TempDirectory();
        Assert.False(PackageExtractor.Extract(string.Empty, temp.Path).Success);
        Assert.False(PackageExtractor.Extract(temp.File("pkg.zip"), string.Empty).Success);
        Assert.False(PackageExtractor.Extract(temp.File("nope.zip"), Path.Combine(temp.Path, "out")).Success);
    }

    // ---------------------------------------------------------------- InstallStateStore / manifest

    private static InstallManifest ValidManifest(string version = "2.1.0") => new()
    {
        Version = version,
        Channel = UpdateChannels.StableName,
        InstallDirectory = @"C:\Programs\Bread",
        Files = new List<InstalledFile>
        {
            new() { RelativePath = "Bread.exe", Sha256 = SampleHash, SizeBytes = 1234 },
            new() { RelativePath = "data/info.txt", Sha256 = SampleHash, SizeBytes = 5 },
        },
    };

    [Fact]
    public void InstallStateStore_RoundTripsManifestAndRollbackManifest()
    {
        using var temp = new TempDirectory();
        var store = new InstallStateStore(temp.Path);
        var manifest = ValidManifest();

        Assert.Null(store.TryLoadManifest(out var missingError));
        Assert.Null(missingError);

        store.SaveManifest(manifest);
        var loaded = store.TryLoadManifest(out var error);

        Assert.Null(error);
        Assert.NotNull(loaded);
        Assert.Equal("2.1.0", loaded.Version);
        Assert.Equal(InstallManifest.ProductName, loaded.Product);
        Assert.Equal(2, loaded.Files.Count);
        Assert.Equal("data/info.txt", loaded.Files[1].RelativePath);

        var previous = ValidManifest("2.0.0");
        Assert.Null(store.TryLoadPreviousManifest(out _));
        Assert.False(store.HasRollbackAssets);
        store.SavePreviousManifest(previous);
        Directory.CreateDirectory(store.RollbackPreviousDirectory);
        Assert.True(store.HasRollbackAssets);
        var reloaded = store.TryLoadPreviousManifest(out var previousError);
        Assert.Null(previousError);
        Assert.Equal("2.0.0", reloaded?.Version);

        store.DeleteManifest();
        Assert.Null(store.TryLoadManifest(out _));
    }

    [Fact]
    public void InstallStateStore_SaveRejectsInvalidManifestAndLoadReturnsError()
    {
        using var temp = new TempDirectory();
        var store = new InstallStateStore(temp.Path);
        var invalid = ValidManifest();
        invalid.Files.Clear();

        Assert.Throws<InvalidDataException>(() => store.SaveManifest(invalid));
        Assert.False(File.Exists(store.ManifestPath));

        File.WriteAllText(store.ManifestPath, "not json");
        Assert.Null(store.TryLoadManifest(out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void InstallStateStore_AppendsBoundedHistoryOldestFirst()
    {
        using var temp = new TempDirectory();
        var store = new InstallStateStore(temp.Path);
        Assert.Empty(store.LoadHistory());

        for (var index = 0; index < InstallStateStore.MaxHistoryEntries + 5; index++)
        {
            store.AppendHistory(new InstallHistoryEntry(
                DateTimeOffset.UnixEpoch.AddMinutes(index),
                InstallActions.Install,
                null,
                "2.1.0",
                UpdateChannels.StableName,
                $"entry {index}"));
        }

        var history = store.LoadHistory();
        Assert.Equal(InstallStateStore.MaxHistoryEntries, history.Count);
        Assert.Equal("entry 5", history[0].Detail);
        Assert.Equal($"entry {InstallStateStore.MaxHistoryEntries + 4}", history[^1].Detail);

        File.WriteAllText(store.HistoryPath, "{broken");
        Assert.Empty(store.LoadHistory());
        store.DeleteHistory();
        Assert.False(File.Exists(store.HistoryPath));
    }

    public static IEnumerable<object[]> InvalidManifests()
    {
        yield return new object[] { (Action<InstallManifest>)(m => m.SchemaVersion = 2), "schema version" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Product = "Other"), "product" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Version = "nope"), "semantic version" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Channel = "Nightly"), "channel" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files = null!), "no file list" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files.Clear()), "empty" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files.Add(null!)), "null file entry" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].RelativePath = "../evil.exe"), "safe relative path" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].RelativePath = "/abs.exe"), "safe relative path" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].RelativePath = @"C:\abs.exe"), "safe relative path" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].RelativePath = "install-manifest.json"), "reserved" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].RelativePath = ".rollback/x"), "reserved" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[1].RelativePath = "BREAD.EXE"), "more than once" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].Sha256 = "bad"), "SHA-256" };
        yield return new object[] { (Action<InstallManifest>)(m => m.Files[0].SizeBytes = -1), "negative" };
    }

    [Theory]
    [MemberData(nameof(InvalidManifests))]
    public void InstallStateStore_ValidateManifestReportsEachViolation(Action<InstallManifest> mutate, string expectedFragment)
    {
        var manifest = ValidManifest();
        mutate(manifest);

        var error = InstallStateStore.ValidateManifest(manifest);

        Assert.NotNull(error);
        Assert.Contains(expectedFragment, error);
    }

    [Fact]
    public void InstallStateStore_ValidateManifestAcceptsValidManifestAndNormalizesPaths()
    {
        var manifest = ValidManifest();
        manifest.Files[1].RelativePath = @"data\sub\info.txt";

        Assert.Null(InstallStateStore.ValidateManifest(manifest));
        Assert.Equal("data/sub/info.txt", InstallStateStore.NormalizeRelativePath(@"data\sub\info.txt"));
        Assert.Null(InstallStateStore.NormalizeRelativePath(".."));
        Assert.Null(InstallStateStore.NormalizeRelativePath("a/./b"));
        Assert.Throws<InvalidDataException>(() => InstallStateStore.ResolveRelativePath(@"C:\root", "../outside.txt"));
    }

    [Fact]
    public void InstallStateStore_ResolveRelativePathStaysUnderInstallDirectory()
    {
        using var temp = new TempDirectory();
        var resolved = InstallStateStore.ResolveRelativePath(temp.Path, "bin/Bread.exe");
        Assert.Equal(Path.Combine(Path.GetFullPath(temp.Path), "bin", "Bread.exe"), resolved);
    }

    // ---------------------------------------------------------------- AppSettings update preferences

    [Fact]
    public void AppSettings_UpdatePreferencesDefaultValidateCloneAndPersist()
    {
        var settings = new AppSettings();
        Assert.Equal("Stable", settings.Update.Channel);
        Assert.True(settings.Update.CheckOnStartup);
        Assert.Empty(settings.Validate());

        settings.Update.Channel = "Preview";
        settings.Update.CheckOnStartup = false;
        Assert.Empty(settings.Validate());

        var clone = settings.Clone();
        clone.Update.Channel = "Stable";
        Assert.Equal("Preview", settings.Update.Channel);
        Assert.False(clone.Update.CheckOnStartup);

        settings.Update.Channel = "Nightly";
        Assert.Contains(settings.Validate(), error => error.Contains("Update channel"));

        using var temp = new TempDirectory();
        var store = new SettingsStore(temp.File(SettingsStore.FileName));
        var saved = new AppSettings();
        saved.Update.Channel = "Preview";
        saved.Update.CheckOnStartup = false;
        store.Save(saved);

        var loaded = store.Load();
        Assert.Equal("Preview", loaded.Update.Channel);
        Assert.False(loaded.Update.CheckOnStartup);
    }

    [Theory]
    [InlineData("Stable", UpdateChannel.Stable, true)]
    [InlineData("stable", UpdateChannel.Stable, true)]
    [InlineData(" Preview ", UpdateChannel.Preview, true)]
    [InlineData("Nightly", UpdateChannel.Stable, false)]
    [InlineData(null, UpdateChannel.Stable, false)]
    public void UpdateChannels_ParseNames(string? text, UpdateChannel expected, bool success)
    {
        Assert.Equal(success, UpdateChannels.TryParse(text, out var channel));
        Assert.Equal(expected, channel);
        Assert.Equal(UpdateChannels.ToName(expected), UpdateChannels.ToName(UpdateChannels.ParseOrDefault(text)));
    }
}

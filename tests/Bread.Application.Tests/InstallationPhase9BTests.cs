namespace Bread.Application.Tests;

using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Bread.Application.Installation;
using Bread.Core.Distribution;
using Bread.Core.Settings;

public sealed class InstallationPhase9BTests
{
    private sealed class FakeSignatureVerifier : ISignatureVerifier
    {
        public SignatureStatus Status { get; set; } = SignatureStatus.Verified;

        public string Detail { get; set; } = "stub signature";

        public List<string> CheckedPaths { get; } = new();

        public SignatureVerificationResult Verify(string filePath)
        {
            CheckedPaths.Add(filePath);
            return new SignatureVerificationResult(Status, Detail);
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
            _responder = responder;

        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_responder(request));
        }
    }

    private sealed class UnknownLengthContent : HttpContent
    {
        private readonly byte[] _bytes;

        public UnknownLengthContent(byte[] bytes) => _bytes = bytes;

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new MemoryStream(_bytes, writable: false));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    // ---------------------------------------------------------------- package helpers

    private static void AddEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void CreatePackage(
        string path,
        string marker,
        params (string Name, string Content)[] extra)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        AddEntry(archive, "Bread.exe", "exe:" + marker);
        AddEntry(archive, "data/info.txt", "info:" + marker);
        foreach (var (name, content) in extra)
        {
            AddEntry(archive, name, content);
        }
    }

    private static byte[] CreatePackageBytes(string marker)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(archive, "Bread.exe", "exe:" + marker);
            AddEntry(archive, "data/info.txt", "info:" + marker);
        }

        return memory.ToArray();
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static HttpResponseMessage BytesResponse(byte[] bytes, HttpStatusCode status = HttpStatusCode.OK, bool declareLength = true)
    {
        var content = new ByteArrayContent(bytes);
        if (declareLength)
        {
            content.Headers.ContentLength = bytes.Length;
        }

        return new HttpResponseMessage(status) { Content = content };
    }

    private static string CustomFeed(params string[] releaseObjects) =>
        $$"""
        {
          "schema": "bread-release-feed",
          "schemaVersion": 1,
          "releases": [{{string.Join(",", releaseObjects)}}]
        }
        """;

    private static string ReleaseObject(string version, string channel = "Stable", string assetName = "", string assetUrl = "https://example.test/pkg.zip", string sha256 = "")
    {
        var assets = assetName.Length == 0
            ? "[]"
            : $$"""[{ "name": "{{assetName}}", "url": "{{assetUrl}}", "sha256": "{{sha256}}", "sizeBytes": 128 }]""";
        return $$"""{ "version": "{{version}}", "channel": "{{channel}}", "title": "Bread {{version}}", "notes": "notes for {{version}}", "publishedUtc": "2026-01-02T03:04:05Z", "assets": {{assets}} }""";
    }

    private static InstallationService CreateService(
        TempDirectory temp,
        FakeSignatureVerifier? verifier = null,
        string? installName = "install",
        string? configName = "config")
    {
        var installDir = installName is null ? null : Path.Combine(temp.Path, installName);
        var configDir = configName is null ? null : Path.Combine(temp.Path, configName);
        return new InstallationService(installDir, configDir, verifier ?? new FakeSignatureVerifier());
    }

    // ---------------------------------------------------------------- InstallationService: construction and install

    [Fact]
    public void Constructor_RejectsInstallDirectoryEqualToOrAncestorOfConfig()
    {
        using var temp = new TempDirectory();
        var config = Path.Combine(temp.Path, "data");
        Assert.Throws<ArgumentException>(() => new InstallationService(config, config));
        Assert.Throws<ArgumentException>(() => new InstallationService(temp.Path, config));
        var service = new InstallationService(Path.Combine(temp.Path, "programs", "Bread"), config);
        Assert.Equal(Path.Combine(temp.Path, "programs", "Bread"), service.Inspect().InstallDirectory);
        Assert.Equal(Path.GetFullPath(config), service.Inspect().ConfigDirectory);
    }

    [Fact]
    public void InstallFromPackage_InstallsFilesWritesManifestHistoryAndKeepsConfigUntouched()
    {
        using var temp = new TempDirectory();
        var configDir = Path.Combine(temp.Path, "config");
        Directory.CreateDirectory(configDir);
        var settingsPath = Path.Combine(configDir, SettingsStore.FileName);
        File.WriteAllText(settingsPath, "{\"keep\":true}");
        var verifier = new FakeSignatureVerifier();
        var now = new DateTimeOffset(2026, 4, 5, 6, 7, 8, TimeSpan.Zero);
        var installDir = Path.Combine(temp.Path, "install");
        var service = new InstallationService(installDir, configDir, verifier, () => now);
        var package = temp.File("Bread-2.1.0-win-x64.zip");
        CreatePackage(package, "2.1.0");
        var digest = PackageIntegrity.ComputeFileSha256(package);

        var result = service.InstallFromPackage(
            package,
            digest,
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.1.0"),
            "release notes",
            "https://example.test/releases/2.1.0");

        Assert.True(result.Success);
        Assert.NotNull(result.Manifest);
        Assert.Equal("2.1.0", result.Manifest!.Version);
        Assert.Equal("Stable", result.Manifest.Channel);
        Assert.Equal(now, result.Manifest.InstalledUtc);
        Assert.Equal("release notes", result.Manifest.ReleaseNotes);
        Assert.Equal("https://example.test/releases/2.1.0", result.Manifest.ReleaseUrl);
        Assert.Null(result.Manifest.PreviousVersion);
        Assert.Equal(2, result.Manifest.Files.Count);
        Assert.Equal("exe:2.1.0", File.ReadAllText(Path.Combine(installDir, "Bread.exe")));
        Assert.Equal("info:2.1.0", File.ReadAllText(Path.Combine(installDir, "data", "info.txt")));
        Assert.True(File.Exists(Path.Combine(installDir, InstallStateStore.ManifestFileName)));
        Assert.Equal("{\"keep\":true}", File.ReadAllText(settingsPath));
        Assert.Single(verifier.CheckedPaths);
        Assert.EndsWith("Bread.exe", verifier.CheckedPaths[0]);

        var state = service.Inspect();
        Assert.True(state.IsInstalled);
        Assert.False(state.HasRollback);
        Assert.Null(state.PreviousVersion);
        Assert.Null(state.Error);

        var history = service.InspectHistory();
        var entry = Assert.Single(history);
        Assert.Equal(InstallActions.Install, entry.Action);
        Assert.Null(entry.FromVersion);
        Assert.Equal("2.1.0", entry.ToVersion);
        Assert.Equal(now, entry.TimestampUtc);

        var verification = service.VerifyInstallation();
        Assert.True(verification.Success);
        Assert.Equal(2, verification.VerifiedFiles);
        Assert.Empty(verification.Problems);

        var dependencies = service.ValidateDependencies(driverInstalled: true);
        var installCheck = Assert.Single(dependencies.Checks, check => check.Name == "Installation");
        Assert.Equal(DependencyStatus.Ok, installCheck.Status);
        Assert.Contains("2.1.0", installCheck.Detail);
        Assert.Equal("OK", dependencies.Checks.Single(check => check.Name == "Virtual controller driver").StatusText);
    }

    [Fact]
    public void InstallFromPackage_RefusesInvalidSignatureUnlessUnsignedIsExplicitlyAllowed()
    {
        using var temp = new TempDirectory();
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");
        var version = SemanticVersion.Parse("2.1.0");

        var unsignedVerifier = new FakeSignatureVerifier { Status = SignatureStatus.NotSigned };
        var service = CreateService(temp, unsignedVerifier, "install-a");
        var refused = service.InstallFromPackage(package, null, UpdateChannel.Stable, version);
        Assert.False(refused.Success);
        Assert.Contains("Not signed", refused.Message);
        Assert.False(service.Inspect().IsInstalled);

        var allowed = service.InstallFromPackage(package, null, UpdateChannel.Stable, version, allowUnsigned: true);
        Assert.True(allowed.Success);
        Assert.Contains("unsigned", Assert.Single(service.InspectHistory()).Detail);

        var invalidVerifier = new FakeSignatureVerifier { Status = SignatureStatus.Invalid, Detail = "digest mismatch" };
        var service2 = CreateService(temp, invalidVerifier, "install-b");
        var invalid = service2.InstallFromPackage(package, null, UpdateChannel.Stable, version, allowUnsigned: true);
        Assert.False(invalid.Success);
        Assert.Contains("Invalid", invalid.Message);
        Assert.False(service2.Inspect().IsInstalled);
    }

    [Fact]
    public void InstallFromPackage_RefusesPrereleaseOnStableChannel()
    {
        using var temp = new TempDirectory();
        var package = temp.File("pkg.zip");
        CreatePackage(package, "preview");
        var service = CreateService(temp);

        var stable = service.InstallFromPackage(
            package,
            null,
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.2.0-preview.1"));
        Assert.False(stable.Success);
        Assert.Contains("Stable", stable.Message);
        Assert.False(service.Inspect().IsInstalled);

        var preview = service.InstallFromPackage(
            package,
            null,
            UpdateChannel.Preview,
            SemanticVersion.Parse("2.2.0-preview.1"));
        Assert.True(preview.Success);
        Assert.Equal("Preview", service.Inspect().Manifest?.Channel);
    }

    [Fact]
    public void InstallFromPackage_RefusesDigestMismatchInvalidDigestAndMissingPackage()
    {
        using var temp = new TempDirectory();
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");
        var service = CreateService(temp);

        var mismatch = service.InstallFromPackage(
            package,
            new string('0', 64),
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.1.0"));
        Assert.False(mismatch.Success);
        Assert.Contains("SHA-256", mismatch.Message);

        var invalidDigest = service.InstallFromPackage(
            package,
            "nope",
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.1.0"));
        Assert.False(invalidDigest.Success);
        Assert.Contains("SHA-256", invalidDigest.Message);

        var missing = service.InstallFromPackage(
            temp.File("missing.zip"),
            null,
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.1.0"));
        Assert.False(missing.Success);

        var empty = service.InstallFromPackage(
            string.Empty,
            null,
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.1.0"));
        Assert.False(empty.Success);

        Assert.False(service.Inspect().IsInstalled);
    }

    [Fact]
    public void InstallFromPackage_RefusesNonEmptyUnmanagedDirectoryAndPackagesCarryingMetadata()
    {
        using var temp = new TempDirectory();
        var installDir = Path.Combine(temp.Path, "install");
        Directory.CreateDirectory(installDir);
        File.WriteAllText(Path.Combine(installDir, "stray.txt"), "keep");
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");
        var service = new InstallationService(installDir, Path.Combine(temp.Path, "config"), new FakeSignatureVerifier());

        var result = service.InstallFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0"));
        Assert.False(result.Success);
        Assert.Contains("already contains files", result.Message);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(installDir, "stray.txt")));

        var service2 = CreateService(temp, installName: "install2");
        var tampered = temp.File("tampered.zip");
        CreatePackage(tampered, "2.1.0", (InstallStateStore.ManifestFileName, "{}"));
        var refused = service2.InstallFromPackage(tampered, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0"));
        Assert.False(refused.Success);
        Assert.Contains("must not contain", refused.Message);
        Assert.False(service2.Inspect().IsInstalled);
    }

    // ---------------------------------------------------------------- upgrade, rollback, uninstall

    [Fact]
    public void UpgradeThenRollbackRestoresPreviousFilesRemovesNewFilesAndRecordsHistory()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp);
        var oldPackage = temp.File("old.zip");
        CreatePackage(oldPackage, "2.0.0");
        var newPackage = temp.File("new.zip");
        CreatePackage(newPackage, "2.1.0", ("data/new.txt", "new-only"));

        Assert.True(service.InstallFromPackage(oldPackage, null, UpdateChannel.Stable, SemanticVersion.Parse("2.0.0")).Success);
        var upgrade = service.UpgradeFromPackage(
            newPackage,
            null,
            UpdateChannel.Stable,
            SemanticVersion.Parse("2.1.0"),
            "upgrade notes");

        Assert.True(upgrade.Success);
        var installed = service.Inspect();
        Assert.True(installed.HasRollback);
        Assert.Equal("2.0.0", installed.PreviousVersion);
        Assert.Equal("2.1.0", installed.Manifest?.Version);
        Assert.Equal("2.0.0", installed.Manifest?.PreviousVersion);
        Assert.Equal("exe:2.1.0", File.ReadAllText(Path.Combine(installed.InstallDirectory, "Bread.exe")));
        Assert.Equal("new-only", File.ReadAllText(Path.Combine(installed.InstallDirectory, "data", "new.txt")));
        Assert.True(File.Exists(Path.Combine(installed.InstallDirectory, ".rollback", "previous", "Bread.exe")));
        Assert.Equal("exe:2.0.0", File.ReadAllText(Path.Combine(installed.InstallDirectory, ".rollback", "previous", "Bread.exe")));
        Assert.True(service.VerifyInstallation().Success);

        var rollback = service.Rollback();

        Assert.True(rollback.Success);
        var restored = service.Inspect();
        Assert.True(restored.IsInstalled);
        Assert.Equal("2.0.0", restored.Manifest?.Version);
        Assert.False(restored.HasRollback);
        Assert.Null(restored.PreviousVersion);
        Assert.Equal("exe:2.0.0", File.ReadAllText(Path.Combine(restored.InstallDirectory, "Bread.exe")));
        Assert.False(File.Exists(Path.Combine(restored.InstallDirectory, "data", "new.txt")));
        Assert.False(Directory.Exists(Path.Combine(restored.InstallDirectory, ".rollback")));
        Assert.True(service.VerifyInstallation().Success);

        var history = service.InspectHistory();
        Assert.Equal(3, history.Count);
        Assert.Equal(InstallActions.Upgrade, history[1].Action);
        Assert.Equal("2.0.0", history[1].FromVersion);
        Assert.Equal("2.1.0", history[1].ToVersion);
        Assert.Equal(InstallActions.Rollback, history[2].Action);
        Assert.Equal("2.1.0", history[2].FromVersion);
        Assert.Equal("2.0.0", history[2].ToVersion);

        var secondRollback = service.Rollback();
        Assert.False(secondRollback.Success);
        Assert.Contains("No previous version", secondRollback.Message);
    }

    [Fact]
    public void UpgradeWithoutManifestFailsAndRollbackWithoutManifestOrAssetsFails()
    {
        using var temp = new TempDirectory();
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");
        var service = CreateService(temp);

        var upgrade = service.UpgradeFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0"));
        Assert.False(upgrade.Success);
        Assert.Contains("No installation manifest", upgrade.Message);

        var rollback = service.Rollback();
        Assert.False(rollback.Success);
        Assert.Contains("No installation manifest", rollback.Message);

        Assert.True(service.InstallFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);
        var rollbackFresh = service.Rollback();
        Assert.False(rollbackFresh.Success);
        Assert.Contains("No previous version", rollbackFresh.Message);

        var nextPackage = temp.File("next.zip");
        CreatePackage(nextPackage, "2.2.0");
        Assert.True(service.UpgradeFromPackage(nextPackage, null, UpdateChannel.Stable, SemanticVersion.Parse("2.2.0")).Success);
        var installDir = Path.Combine(temp.Path, "install");
        Directory.Delete(Path.Combine(installDir, InstallStateStore.RollbackDirectoryName), recursive: true);
        var missingAssets = service.Rollback();
        Assert.False(missingAssets.Success);
        Assert.Contains("Rollback data", missingAssets.Message);
    }

    [Fact]
    public void VerifyInstallationReportsMissingChangedAndTruncatedFiles()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp);
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");

        var noManifest = service.VerifyInstallation();
        Assert.False(noManifest.Success);
        Assert.Contains("No installation manifest", noManifest.Message);

        Assert.True(service.InstallFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);
        var installDir = Path.Combine(temp.Path, "install");

        File.WriteAllText(Path.Combine(installDir, "data", "info.txt"), "info:2.1.9");
        var sameSize = service.VerifyInstallation();
        Assert.False(sameSize.Success);
        Assert.Contains(sameSize.Problems, problem => problem.StartsWith("Hash mismatch: data/info.txt"));

        File.WriteAllText(Path.Combine(installDir, "data", "info.txt"), "short");
        var size = service.VerifyInstallation();
        Assert.False(size.Success);
        Assert.Contains(size.Problems, problem => problem.StartsWith("Size mismatch: data/info.txt"));

        File.Delete(Path.Combine(installDir, "data", "info.txt"));
        var missing = service.VerifyInstallation();
        Assert.False(missing.Success);
        Assert.Contains(missing.Problems, problem => problem.StartsWith("Missing file: data/info.txt"));
        Assert.Equal(1, missing.VerifiedFiles);
    }

    [Fact]
    public void UninstallRemovesManifestedProgramFilesButPreservesConfiguration()
    {
        using var temp = new TempDirectory();
        var configDir = Path.Combine(temp.Path, "config");
        Directory.CreateDirectory(configDir);
        var settingsPath = Path.Combine(configDir, SettingsStore.FileName);
        File.WriteAllText(settingsPath, "settings-keep");
        var service = CreateService(temp);
        var oldPackage = temp.File("old.zip");
        CreatePackage(oldPackage, "2.0.0");
        var newPackage = temp.File("new.zip");
        CreatePackage(newPackage, "2.1.0", ("nested/extra.txt", "extra"));
        Assert.True(service.InstallFromPackage(oldPackage, null, UpdateChannel.Stable, SemanticVersion.Parse("2.0.0")).Success);
        Assert.True(service.UpgradeFromPackage(newPackage, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);
        var installDir = Path.Combine(temp.Path, "install");
        File.WriteAllText(Path.Combine(installDir, "unmanaged-user-file.txt"), "user data");

        var result = service.Uninstall();

        Assert.True(result.Success);
        Assert.Equal(3, result.FilesRemoved);
        Assert.True(result.ConfigPreserved);
        Assert.Equal(Path.GetFullPath(configDir), result.ConfigDirectory);
        Assert.Equal("settings-keep", File.ReadAllText(settingsPath));
        Assert.False(File.Exists(Path.Combine(installDir, "Bread.exe")));
        Assert.False(File.Exists(Path.Combine(installDir, "data", "info.txt")));
        Assert.False(File.Exists(Path.Combine(installDir, "nested", "extra.txt")));
        Assert.False(Directory.Exists(Path.Combine(installDir, ".rollback")));
        Assert.False(File.Exists(Path.Combine(installDir, InstallStateStore.ManifestFileName)));
        Assert.False(File.Exists(Path.Combine(installDir, InstallStateStore.HistoryFileName)));
        Assert.True(File.Exists(Path.Combine(installDir, "unmanaged-user-file.txt")));
        Assert.False(service.Inspect().IsInstalled);
        Assert.Empty(service.InspectHistory());

        var again = service.Uninstall();
        Assert.False(again.Success);
        Assert.Contains("No installation manifest", again.Message);
        Assert.Equal("settings-keep", File.ReadAllText(settingsPath));
    }

    [Fact]
    public void UninstallRemovesEmptyInstallDirectory()
    {
        using var temp = new TempDirectory();
        var service = CreateService(temp);
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");
        Assert.True(service.InstallFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);
        var installDir = Path.Combine(temp.Path, "install");

        var result = service.Uninstall();

        Assert.True(result.Success);
        Assert.False(Directory.Exists(installDir));
    }

    [Fact]
    public void Inspect_DetectsRunningFromInstallDirectoryAndHistorySurvivesReload()
    {
        using var temp = new TempDirectory();
        var installDir = Path.Combine(temp.Path, "install");
        var service = new InstallationService(
            installDir,
            Path.Combine(temp.Path, "config"),
            new FakeSignatureVerifier(),
            processPath: () => Path.Combine(installDir, "Bread.exe"));
        var package = temp.File("pkg.zip");
        CreatePackage(package, "2.1.0");
        Assert.True(service.InstallFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);

        Assert.True(service.Inspect().RunningFromInstallDirectory);

        var other = new InstallationService(
            installDir,
            Path.Combine(temp.Path, "config"),
            new FakeSignatureVerifier(),
            processPath: () => Path.Combine(temp.Path, "elsewhere", "Bread.exe"));
        Assert.False(other.Inspect().RunningFromInstallDirectory);
        Assert.Single(other.InspectHistory());
    }

    [Fact]
    public void ValidateDependencies_ReportsDriverAsWarningNotMissingAndVerifiesSignatureThroughVerifier()
    {
        using var temp = new TempDirectory();
        var verifier = new FakeSignatureVerifier { Status = SignatureStatus.NotSigned };
        var service = CreateService(temp, verifier);

        var withoutDriver = service.ValidateDependencies(driverInstalled: false);
        var driverCheck = Assert.Single(withoutDriver.Checks, check => check.Name == "Virtual controller driver");
        Assert.Equal(DependencyStatus.Warning, driverCheck.Status);
        Assert.Contains(withoutDriver.Checks, check => check.Name == "Operating system");
        Assert.Contains(withoutDriver.Checks, check => check.Name == ".NET runtime");
        Assert.Contains(withoutDriver.Checks, check => check.Name == "HIDMaestro runtime");
        Assert.Contains(withoutDriver.Checks, check => check.Name == "Installer/uninstaller helper");
        Assert.Contains(withoutDriver.Checks, check => check.Name == "Installation");
        Assert.StartsWith($"{withoutDriver.Checks.Count} check(s):", withoutDriver.Summary);
        Assert.Contains("warning", withoutDriver.Summary);
        Assert.Equal(withoutDriver.MissingCount == 0, withoutDriver.IsReady);

        var withDriver = service.ValidateDependencies(driverInstalled: true);
        Assert.Equal(DependencyStatus.Ok, Assert.Single(withDriver.Checks, check => check.Name == "Virtual controller driver").Status);

        var signature = service.VerifySignature(temp.File("anything.exe"));
        Assert.Equal(SignatureStatus.NotSigned, signature.Status);
        Assert.Equal(Path.GetFullPath(temp.File("anything.exe")), verifier.CheckedPaths[^1]);
    }

    // ---------------------------------------------------------------- UpdateService: check

    [Fact]
    public async Task CheckForUpdatesAsync_SelectsLatestForChannelAndReportsUpToDateOrNoReleases()
    {
        var body = CustomFeed(
            ReleaseObject("2.1.0", "Stable"),
            ReleaseObject("2.2.0-preview.1", "Preview"));
        var handler = new StubHttpMessageHandler(_ => BytesResponse(Encoding.UTF8.GetBytes(body)));
        using var http = new HttpClient(handler);
        var now = new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
        using var service = new UpdateService(http, new FakeSignatureVerifier(), () => now, "2.0.0");

        var stable = await service.CheckForUpdatesAsync(SemanticVersion.Parse("2.0.0"), UpdateChannel.Stable);
        var preview = await service.CheckForUpdatesAsync(SemanticVersion.Parse("2.0.0"), UpdateChannel.Preview);
        var upToDate = await service.CheckForUpdatesAsync(SemanticVersion.Parse("2.1.0"), UpdateChannel.Stable);
        var previewUpToDate = await service.CheckForUpdatesAsync(SemanticVersion.Parse("2.2.0-preview.1"), UpdateChannel.Preview);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, stable.Status);
        Assert.True(stable.Success);
        Assert.True(stable.IsUpdateAvailable);
        Assert.Equal("2.1.0", stable.Latest?.Version.ToString());
        Assert.Equal(UpdateChannel.Stable, stable.Channel);
        Assert.Equal(SemanticVersion.Parse("2.0.0"), stable.CurrentVersion);
        Assert.Equal(now, stable.CheckedUtc);
        Assert.Contains("2.1.0", stable.Message);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, preview.Status);
        Assert.Equal("2.2.0-preview.1", preview.Latest?.Version.ToString());

        Assert.Equal(UpdateCheckStatus.UpToDate, upToDate.Status);
        Assert.True(upToDate.Success);
        Assert.False(upToDate.IsUpdateAvailable);
        Assert.Equal("2.1.0", upToDate.Latest?.Version.ToString());

        Assert.Equal(UpdateCheckStatus.UpToDate, previewUpToDate.Status);

        Assert.NotEmpty(handler.Requests);
        var request = handler.Requests[^1];
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(new Uri(UpdateService.DefaultFeedUrl), request.RequestUri);
        Assert.Contains(UpdateService.AcceptHeader, request.Headers.Accept.Single().MediaType);
        Assert.StartsWith("Bread/2.0.0", request.Headers.UserAgent.ToString());

        var noReleasesHandler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        using var emptyHttp = new HttpClient(noReleasesHandler);
        using var emptyService = new UpdateService(emptyHttp, new FakeSignatureVerifier());
        var none = await emptyService.CheckForUpdatesAsync(SemanticVersion.Parse("2.0.0"), UpdateChannel.Stable);
        Assert.Equal(UpdateCheckStatus.NoReleases, none.Status);
        Assert.True(none.Success);
        Assert.Null(none.Latest);
        Assert.Contains("No releases", none.Message);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_UsesFeedUrlArgumentAndFailsOnHttpParseAndNetworkErrors()
    {
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/bad-json" => BytesResponse(Encoding.UTF8.GetBytes("{broken")),
            "/error" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            "/throw" => throw new HttpRequestException("network down"),
            "/huge" => BytesResponse(new byte[UpdateService.MaxFeedBytes + 1]),
            _ => BytesResponse(Encoding.UTF8.GetBytes(CustomFeed(ReleaseObject("2.1.0")))),
        });
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http, new FakeSignatureVerifier());
        var current = SemanticVersion.Parse("2.0.0");

        var feedUrl = "https://example.test/ok";
        var ok = await service.CheckForUpdatesAsync(current, UpdateChannel.Stable, feedUrl);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, ok.Status);
        Assert.Equal(new Uri(feedUrl), handler.Requests[^1].RequestUri);

        var badJson = await service.CheckForUpdatesAsync(current, UpdateChannel.Stable, "https://example.test/bad-json");
        Assert.Equal(UpdateCheckStatus.Failed, badJson.Status);
        Assert.False(badJson.Success);
        Assert.Contains("not valid JSON", badJson.Message);

        var httpError = await service.CheckForUpdatesAsync(current, UpdateChannel.Stable, "https://example.test/error");
        Assert.Equal(UpdateCheckStatus.Failed, httpError.Status);
        Assert.Contains("500", httpError.Message);

        var thrown = await service.CheckForUpdatesAsync(current, UpdateChannel.Stable, "https://example.test/throw");
        Assert.Equal(UpdateCheckStatus.Failed, thrown.Status);
        Assert.Contains("network down", thrown.Message);

        var huge = await service.CheckForUpdatesAsync(current, UpdateChannel.Stable, "https://example.test/huge");
        Assert.Equal(UpdateCheckStatus.Failed, huge.Status);
        Assert.Contains("limit", huge.Message);

        var invalidUrl = await service.CheckForUpdatesAsync(current, UpdateChannel.Stable, "not-a-url");
        Assert.Equal(UpdateCheckStatus.Failed, invalidUrl.Status);
        Assert.Contains("not an absolute HTTP(S) URL", invalidUrl.Message);

        var blankFeed = new StubHttpMessageHandler(_ => BytesResponse(Array.Empty<byte>()));
        using var blankHttp = new HttpClient(blankFeed);
        using var blankService = new UpdateService(blankHttp, new FakeSignatureVerifier());
        var blank = await blankService.CheckForUpdatesAsync(current, UpdateChannel.Stable, "https://example.test/blank");
        Assert.Equal(UpdateCheckStatus.Failed, blank.Status);
        Assert.Contains("empty", blank.Message);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ReportsTimeoutAndCancellationAsFailed()
    {
        var cancelled = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        using var http = new HttpClient(cancelled);
        using var service = new UpdateService(http, new FakeSignatureVerifier());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await service.CheckForUpdatesAsync(SemanticVersion.Parse("1.0.0"), UpdateChannel.Stable, "https://example.test/feed", cts.Token);
        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("cancelled", result.Message);
    }

    // ---------------------------------------------------------------- UpdateService: download

    [Fact]
    public async Task DownloadPackageAsync_VerifiesDigestExtractsAndMovesArchiveIntoPlace()
    {
        using var temp = new TempDirectory();
        var bytes = CreatePackageBytes("2.1.0");
        var digest = Sha256Hex(bytes);
        var handler = new StubHttpMessageHandler(_ => BytesResponse(bytes));
        using var http = new HttpClient(handler);
        var verifier = new FakeSignatureVerifier();
        using var service = new UpdateService(http, verifier);
        var asset = new ReleaseAsset("Bread-2.1.0-win-x64.zip", "https://example.test/Bread-2.1.0-win-x64.zip", digest, bytes.Length);
        var release = new ReleaseInfo(SemanticVersion.Parse("2.1.0"), UpdateChannel.Stable, "Bread 2.1.0", "notes", DateTimeOffset.UnixEpoch, "https://example.test/r", new[] { asset });
        var destination = temp.File(Path.Combine("updates", "Bread-2.1.0-win-x64.zip"));
        var progress = new List<double>();

        var result = await service.DownloadPackageAsync(
            release,
            asset,
            destination,
            new RecordingProgress(progress.Add),
            expectedSha256: digest);

        Assert.True(result.Success);
        Assert.Equal(Path.GetFullPath(destination), result.FilePath);
        Assert.Equal(digest, result.Sha256);
        Assert.Equal(bytes.Length, result.BytesWritten);
        Assert.Equal(SignatureStatus.Verified, result.SignatureStatus);
        Assert.Contains("Verified", result.Message);
        Assert.True(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));
        Assert.Equal(bytes, File.ReadAllBytes(destination));
        Assert.Single(verifier.CheckedPaths);
        Assert.EndsWith("Bread.exe", verifier.CheckedPaths[0]);
        Assert.NotEmpty(progress);
        Assert.Equal(1.0, progress[^1]);
        Assert.All(progress, value => Assert.InRange(value, 0.0, 1.0));
    }

    [Fact]
    public async Task DownloadPackageAsync_RefusesDigestMismatchAndInvalidDigest()
    {
        using var temp = new TempDirectory();
        var bytes = CreatePackageBytes("2.1.0");
        var handler = new StubHttpMessageHandler(_ => BytesResponse(bytes));
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http, new FakeSignatureVerifier());
        var asset = new ReleaseAsset("Bread-2.1.0-win-x64.zip", "https://example.test/pkg.zip", string.Empty, bytes.Length);
        var release = new ReleaseInfo(SemanticVersion.Parse("2.1.0"), UpdateChannel.Stable, "Bread 2.1.0", "notes", DateTimeOffset.UnixEpoch, "https://example.test/r", new[] { asset });

        var destination = temp.File("downloads/pkg.zip");
        var mismatch = await service.DownloadPackageAsync(release, asset, destination, expectedSha256: new string('0', 64));
        Assert.False(mismatch.Success);
        Assert.Contains("SHA-256 mismatch", mismatch.Message);
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));

        var invalid = await service.DownloadPackageAsync(release, asset, destination, expectedSha256: "not-a-digest");
        Assert.False(invalid.Success);
        Assert.Contains("not a valid", invalid.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task DownloadPackageAsync_EnforcesSignaturePolicy()
    {
        using var temp = new TempDirectory();
        var bytes = CreatePackageBytes("2.1.0");
        var handler = new StubHttpMessageHandler(_ => BytesResponse(bytes));
        using var http = new HttpClient(handler);
        var verifier = new FakeSignatureVerifier();
        using var service = new UpdateService(http, verifier);
        var asset = new ReleaseAsset("Bread-2.1.0-win-x64.zip", "https://example.test/pkg.zip", Sha256Hex(bytes), bytes.Length);
        var release = new ReleaseInfo(SemanticVersion.Parse("2.1.0"), UpdateChannel.Stable, "Bread 2.1.0", "notes", DateTimeOffset.UnixEpoch, "https://example.test/r", new[] { asset });
        var destination = temp.File("pkg.zip");

        verifier.Status = SignatureStatus.NotSigned;
        var unsignedRefused = await service.DownloadPackageAsync(release, asset, destination);
        Assert.False(unsignedRefused.Success);
        Assert.Equal(SignatureStatus.NotSigned, unsignedRefused.SignatureStatus);
        Assert.Contains("Not signed", unsignedRefused.Message);
        Assert.False(File.Exists(destination));

        var unsignedAllowed = await service.DownloadPackageAsync(release, asset, destination, allowUnsigned: true);
        Assert.True(unsignedAllowed.Success);
        Assert.Equal(SignatureStatus.NotSigned, unsignedAllowed.SignatureStatus);
        Assert.True(File.Exists(destination));

        verifier.Status = SignatureStatus.Invalid;
        verifier.Detail = "tampered";
        var invalidRefused = await service.DownloadPackageAsync(release, asset, temp.File("pkg2.zip"), allowUnsigned: true);
        Assert.False(invalidRefused.Success);
        Assert.Equal(SignatureStatus.Invalid, invalidRefused.SignatureStatus);
        Assert.Contains("Invalid", invalidRefused.Message);
        Assert.False(File.Exists(temp.File("pkg2.zip")));
    }

    [Fact]
    public async Task DownloadPackageAsync_EnforcesHttpErrorsSizeCapsAndPackageShape()
    {
        using var temp = new TempDirectory();
        var bytes = CreatePackageBytes("2.1.0");
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/404" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/huge" => DeclaredLengthResponse(UpdateService.MaxPackageBytes + 1),
            "/no-exe" => BytesResponse(NoExeZip()),
            "/corrupt" => BytesResponse(Encoding.UTF8.GetBytes("this is not a zip")),
            _ => BytesResponse(bytes),
        });
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http, new FakeSignatureVerifier());
        var release = new ReleaseInfo(SemanticVersion.Parse("2.1.0"), UpdateChannel.Stable, "Bread 2.1.0", "notes", DateTimeOffset.UnixEpoch, "https://example.test/r", Array.Empty<ReleaseAsset>());
        var destination = temp.File("pkg.zip");

        var notFound = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/404", string.Empty, 0),
            destination);
        Assert.False(notFound.Success);
        Assert.Contains("404", notFound.Message);

        var huge = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/huge", string.Empty, 0),
            destination);
        Assert.False(huge.Success);
        Assert.Contains("limit", huge.Message);
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));

        var declaredTooLarge = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/ok", string.Empty, UpdateService.MaxPackageBytes + 1),
            destination);
        Assert.False(declaredTooLarge.Success);
        Assert.Contains("limit", declaredTooLarge.Message);

        var noExe = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/no-exe", string.Empty, 0),
            destination);
        Assert.False(noExe.Success);
        Assert.Contains("Bread.exe", noExe.Message);

        var corrupt = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/corrupt", string.Empty, 0),
            destination);
        Assert.False(corrupt.Success);
        Assert.False(File.Exists(destination));

        var invalidUrl = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "file:///c:/pkg.zip", string.Empty, 0),
            destination);
        Assert.False(invalidUrl.Success);
        Assert.Contains("absolute HTTP(S) URL", invalidUrl.Message);

        var blankDestination = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/ok", string.Empty, 0),
            " ");
        Assert.False(blankDestination.Success);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_RefusesStreamExceedingLimitWithoutContentLength()
    {
        var oversized = new byte[UpdateService.MaxFeedBytes + 1];
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new UnknownLengthContent(oversized),
        });
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http, new FakeSignatureVerifier());

        var result = await service.CheckForUpdatesAsync(
            SemanticVersion.Parse("2.1.0"),
            UpdateChannel.Stable,
            "https://example.test/feed");

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("limit", result.Message);
    }

    private static HttpResponseMessage DeclaredLengthResponse(long length)
    {
        var content = new ByteArrayContent(Array.Empty<byte>());
        content.Headers.ContentLength = length;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    [Fact]
    public async Task DownloadPackageAsync_ReportsNetworkFailureAsFailedResult()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("connection refused"));
        using var http = new HttpClient(handler);
        using var service = new UpdateService(http, new FakeSignatureVerifier());
        var release = new ReleaseInfo(SemanticVersion.Parse("2.1.0"), UpdateChannel.Stable, "Bread 2.1.0", "notes", DateTimeOffset.UnixEpoch, "https://example.test/r", Array.Empty<ReleaseAsset>());

        var result = await service.DownloadPackageAsync(
            release,
            new ReleaseAsset("pkg.zip", "https://example.test/pkg.zip", string.Empty, 0),
            temp.File("pkg.zip"));

        Assert.False(result.Success);
        Assert.Contains("connection refused", result.Message);
        Assert.False(File.Exists(temp.File("pkg.zip")));
        Assert.False(File.Exists(temp.File("pkg.zip.part")));
    }

    private static byte[] NoExeZip()
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(archive, "readme.txt", "no executable here");
        }

        return memory.ToArray();
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        private readonly Action<double> _report;

        public RecordingProgress(Action<double> report) => _report = report;

        public void Report(double value) => _report(value);
    }

    // ---------------------------------------------------------------- AuthenticodeVerifier

    [Fact]
    public void AuthenticodeVerifier_MissingFileIsInvalid()
    {
        var verifier = new AuthenticodeVerifier();
        var result = verifier.Verify(Path.Combine(Path.GetTempPath(), "bread-missing-" + Guid.NewGuid().ToString("N") + ".exe"));
        Assert.Equal(SignatureStatus.Invalid, result.Status);
        Assert.Contains("not found", result.Detail);
        Assert.Equal("Invalid", result.StatusText);
        Assert.False(result.IsVerified);

        Assert.Equal(SignatureStatus.Invalid, verifier.Verify(string.Empty).Status);
    }

    [Fact]
    public void AuthenticodeVerifier_UnsignedFileIsNeverReportedAsVerified()
    {
        using var temp = new TempDirectory();
        var path = temp.File("not-signed.exe");
        File.WriteAllText(path, "not a portable executable");

        var result = new AuthenticodeVerifier().Verify(path);

        Assert.NotEqual(SignatureStatus.Verified, result.Status);
        Assert.False(result.IsVerified);
        Assert.False(string.IsNullOrWhiteSpace(result.Detail));
    }
}

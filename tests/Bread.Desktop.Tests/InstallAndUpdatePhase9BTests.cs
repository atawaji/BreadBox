namespace Bread.Desktop.Tests;

using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Bread.Application;
using Bread.Application.Installation;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Application.Tests;
using Bread.Core.Distribution;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

public sealed class InstallAndUpdatePhase9BTests
{
    private sealed class FakeSignatureVerifier : ISignatureVerifier
    {
        public SignatureStatus Status { get; set; } = SignatureStatus.Verified;

        public string Detail { get; set; } = "stub signature";

        public SignatureVerificationResult Verify(string filePath) =>
            new(Status, Detail);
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

    private sealed class TestStartup : IStartupRegistration
    {
        public bool Enabled { get; set; }

        public bool IsEnabled() => Enabled;

        public bool SetEnabled(bool enabled, out string? error)
        {
            Enabled = enabled;
            error = null;
            return true;
        }
    }

    // ---------------------------------------------------------------- helpers

    private static void AddEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void CreatePackage(string path, string marker, params (string Name, string Content)[] extra)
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

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static HttpResponseMessage BytesResponse(byte[] bytes, HttpStatusCode status = HttpStatusCode.OK)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentLength = bytes.Length;
        return new HttpResponseMessage(status) { Content = content };
    }

    private static string FeedJson(string version, string channel, string assetName, string assetUrl, string sha256, long size, string notes)
    {
        return $$"""
            {
              "schema": "bread-release-feed",
              "schemaVersion": 1,
              "releases": [
                {
                  "version": "{{version}}",
                  "channel": "{{channel}}",
                  "title": "Bread {{version}}",
                  "notes": "{{notes}}",
                  "publishedUtc": "2026-01-02T03:04:05Z",
                  "url": "https://example.test/releases/{{version}}",
                  "assets": [
                    { "name": "{{assetName}}", "url": "{{assetUrl}}", "sha256": "{{sha256}}", "sizeBytes": {{size}} }
                  ]
                }
              ]
            }
            """;
    }

    private static (InstallationService Installation, UpdateService Updates, SettingsService Settings, TempDirectory Temp) CreateRig(
        FakeSignatureVerifier verifier,
        StubHttpMessageHandler handler,
        string? installName = "install",
        string? configName = "config")
    {
        var temp = new TempDirectory();
        var settings = new SettingsService(temp.File(SettingsStore.FileName));
        settings.Load();
        var installation = new InstallationService(
            Path.Combine(temp.Path, installName!),
            Path.Combine(temp.Path, configName!),
            verifier,
            processPath: () => Path.Combine(temp.Path, "elsewhere", "Bread.exe"));
        var updates = new UpdateService(new HttpClient(handler), verifier, () => new DateTimeOffset(2026, 6, 7, 8, 9, 10, TimeSpan.Zero), "2.0.0-pre");
        return (installation, updates, settings, temp);
    }

    private static InstallAndUpdateViewModel CreatePage(
        HostFixture fixture,
        BreadHost host,
        InstallationService installation,
        UpdateService updates,
        SettingsService settings,
        string downloadDirectory,
        Func<bool>? installDriver = null,
        List<(string Message, bool IsError)>? statuses = null,
        Action? notify = null)
    {
        statuses ??= new List<(string, bool)>();
        return new InstallAndUpdateViewModel(
            installation,
            updates,
            host,
            settings,
            installDriver ?? (() => false),
            (message, isError) => statuses.Add((message, isError)),
            notify,
            downloadDirectory);
    }

    // ---------------------------------------------------------------- page state and driver wizard

    [Fact]
    public void Constructor_RefreshesDependenciesInstallStateHistoryAndSettings()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            using var vm = CreatePage(fixture, host, rig.Installation, rig.Updates, rig.Settings, Path.Combine(rig.Temp.Path, "updates"));

            Assert.NotEmpty(vm.Dependencies);
            Assert.Contains(vm.Dependencies, check => check.Name == "Operating system");
            Assert.Contains(vm.Dependencies, check => check.Name == ".NET runtime");
            Assert.Contains(vm.Dependencies, check => check.Name == "Virtual controller driver");
            Assert.Contains(vm.Dependencies, check => check.Name == "Installation");
            Assert.StartsWith($"{vm.Dependencies.Count} check(s):", vm.DependencySummary);
            Assert.True(vm.IsDriverInstalled);
            Assert.False(vm.IsDriverMissing);
            Assert.Contains("Installed", vm.DriverStateText);
            Assert.False(vm.IsInstalled);
            Assert.False(vm.HasRollback);
            Assert.False(vm.HasHistory);
            Assert.Contains("Not installed", vm.InstalledSummary);
            Assert.Contains("Running build", vm.InstalledSummary);
            Assert.Equal("No rollback copy available.", vm.RollbackSummary);
            Assert.Equal(Path.Combine(rig.Temp.Path, "install"), vm.InstallDirectory);
            Assert.Equal(Path.GetFullPath(Path.Combine(rig.Temp.Path, "config")), vm.ConfigDirectory);
            Assert.Equal(UpdateChannel.Stable, vm.EffectiveChannel);
            Assert.Equal("Stable channel", vm.ChannelText);
            Assert.True(vm.CheckOnStartupEnabled);
            Assert.Contains("startup check is on", vm.CheckOnStartupText);
            Assert.Equal("No update check has been run.", vm.UpdateStatus);
            Assert.False(vm.UpdateAvailable);
            Assert.False(vm.CanInstallUpdate);
            Assert.False(vm.CanInstallDriver);
            Assert.False(vm.CanRollback);
            Assert.False(vm.CanUninstall);
            Assert.False(vm.InstallDriverCommand.CanExecute(null));
            Assert.False(vm.DownloadAndInstallUpdateCommand.CanExecute(null));
            Assert.False(vm.RollbackCommand.CanExecute(null));
            Assert.False(vm.UninstallCommand.CanExecute(null));
            Assert.True(vm.RefreshCommand.CanExecute(null));
            Assert.True(vm.CheckForUpdatesCommand.CanExecute(null));
            Assert.Equal("Not downloading.", vm.DownloadProgressText);
            Assert.Equal("none", vm.LatestVersionText);
            Assert.False(vm.HasReleaseNotes);
            Assert.Equal("No release downloaded from the feed yet.", vm.ReleaseDetailsText);
            Assert.Equal("No package asset selected.", vm.PackageDetailsText);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public void DriverWizard_RequiresExplicitConsentInvokesDelegateOnceAndResetsConsent()
    {
        using var fixture = new HostFixture();
        fixture.Bus.DriverInstalled = false;
        using var host = fixture.CreateHost();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            var calls = 0;
            var statuses = new List<(string Message, bool IsError)>();
            var notified = 0;
            Func<bool> install = () =>
            {
                calls++;
                fixture.Bus.InstallDriver();
                return true;
            };
            using var vm = CreatePage(
                fixture,
                host,
                rig.Installation,
                rig.Updates,
                rig.Settings,
                Path.Combine(rig.Temp.Path, "updates"),
                install,
                statuses,
                () => notified++);

            Assert.True(vm.IsDriverMissing);
            Assert.False(vm.CanInstallDriver);
            Assert.False(vm.InstallDriverCommand.CanExecute(null));
            Assert.Contains("Not installed", vm.DriverStateText);
            Assert.Equal(DependencyStatus.Warning, vm.Dependencies.Single(check => check.Name == "Virtual controller driver").Status);

            vm.RunInstallDriver();
            Assert.Equal(0, calls);
            Assert.True(vm.IsDriverWizardStatusError);
            Assert.Contains("consent box", vm.DriverWizardStatus);
            Assert.Equal(0, fixture.Bus.InstallDriverCount);
            Assert.Equal(0, notified);

            vm.DriverInstallConsent = true;
            Assert.True(vm.CanInstallDriver);
            Assert.True(vm.InstallDriverCommand.CanExecute(null));
            vm.InstallDriverCommand.Execute(null);

            Assert.Equal(1, calls);
            Assert.Equal(1, fixture.Bus.InstallDriverCount);
            Assert.False(vm.IsDriverWizardStatusError);
            Assert.Contains("Driver installed", vm.DriverWizardStatus);
            Assert.False(vm.DriverInstallConsent);
            Assert.True(vm.IsDriverInstalled);
            Assert.False(vm.IsDriverMissing);
            Assert.False(vm.CanInstallDriver);
            Assert.Equal(DependencyStatus.Ok, vm.Dependencies.Single(check => check.Name == "Virtual controller driver").Status);
            Assert.Equal("Virtual controller driver installed. You can start emulation now.", statuses[^1].Message);
            Assert.False(statuses[^1].IsError);
            Assert.Equal(1, notified);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public void DriverWizard_ReportsFailureWhenDelegateCannotInstall()
    {
        using var fixture = new HostFixture();
        fixture.Bus.DriverInstalled = false;
        using var host = fixture.CreateHost();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            var calls = 0;
            var statuses = new List<(string Message, bool IsError)>();
            using var vm = CreatePage(
                fixture,
                host,
                rig.Installation,
                rig.Updates,
                rig.Settings,
                Path.Combine(rig.Temp.Path, "updates"),
                () =>
                {
                    calls++;
                    return false;
                },
                statuses);

            vm.DriverInstallConsent = true;
            vm.RunInstallDriver();

            Assert.Equal(1, calls);
            Assert.True(vm.IsDriverWizardStatusError);
            Assert.Contains("cancelled or failed", vm.DriverWizardStatus);
            Assert.True(vm.IsDriverMissing);
            Assert.True(vm.DriverInstallConsent);
            Assert.True(statuses[^1].IsError);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    // ---------------------------------------------------------------- check, download, install

    [Fact]
    public async Task CheckDownloadAndInstall_UpdatesPageStateAndInstallsVerifiedPackage()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var packageBytes = CreatePackageBytes("2.1.0");
        var digest = Sha256Hex(packageBytes);
        var feed = FeedJson("2.1.0", "Stable", "Bread-2.1.0-win-x64.zip", "https://example.test/Bread-2.1.0-win-x64.zip", digest, packageBytes.Length, "Release notes for 2.1.0");
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/feed" => BytesResponse(Encoding.UTF8.GetBytes(feed)),
            "/Bread-2.1.0-win-x64.zip" => BytesResponse(packageBytes),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var verifier = new FakeSignatureVerifier();
        var rig = CreateRig(verifier, handler);
        try
        {
            var statuses = new List<(string Message, bool IsError)>();
            var notified = 0;
            using var vm = CreatePage(
                fixture,
                host,
                rig.Installation,
                rig.Updates,
                rig.Settings,
                Path.Combine(rig.Temp.Path, "updates"),
                statuses: statuses,
                notify: () => notified++);

            var names = ViewModelTestHelpers.RecordPropertyChanged(vm);
            var check = await vm.CheckForUpdatesAsync("https://example.test/feed");

            Assert.NotNull(check);
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, check!.Status);
            Assert.Same(check, vm.LastCheckResult);
            Assert.True(vm.UpdateAvailable);
            Assert.False(vm.IsUpdateStatusError);
            Assert.Contains("2.1.0", vm.UpdateStatus);
            Assert.Equal("2.1.0", vm.LatestVersionText);
            Assert.Equal("Release notes for 2.1.0", vm.ReleaseNotesText);
            Assert.True(vm.HasReleaseNotes);
            Assert.Contains("Bread 2.1.0", vm.ReleaseDetailsText);
            Assert.Contains("Stable", vm.ReleaseDetailsText);
            Assert.Contains("2026-01-02", vm.ReleaseDetailsText);
            Assert.Contains("Bread-2.1.0-win-x64.zip", vm.PackageDetailsText);
            Assert.Contains(digest, vm.PackageDetailsText);
            Assert.Equal("https://example.test/releases/2.1.0", vm.ReleaseUrl);
            Assert.True(vm.CanInstallUpdate);
            Assert.True(vm.DownloadAndInstallUpdateCommand.CanExecute(null));
            Assert.Contains(nameof(InstallAndUpdateViewModel.UpdateAvailable), names);

            var download = await vm.DownloadAndInstallUpdateAsync();

            Assert.NotNull(download);
            Assert.True(download!.Success);
            Assert.False(vm.IsUpdateStatusError);
            Assert.False(vm.UpdateAvailable);
            Assert.Equal(100, vm.DownloadProgress);
            Assert.Equal("Download progress: 100%", vm.DownloadProgressText);
            Assert.True(vm.IsInstalled);
            Assert.Contains("2.1.0", vm.InstalledSummary);
            Assert.Contains("installed", vm.InstalledSummary);
            var entry = Assert.Single(vm.History);
            Assert.Equal(InstallActions.Install, entry.Action);
            Assert.Equal("2.1.0", entry.ToVersion);
            Assert.True(vm.HasHistory);
            Assert.Equal("exe:2.1.0", File.ReadAllText(Path.Combine(rig.Temp.Path, "install", "Bread.exe")));
            Assert.Equal("info:2.1.0", File.ReadAllText(Path.Combine(rig.Temp.Path, "install", "data", "info.txt")));
            Assert.Equal(1, notified);
            Assert.False(statuses[^1].IsError);
            Assert.True(rig.Installation.VerifyInstallation().Success);
            Assert.True(File.Exists(Path.Combine(rig.Temp.Path, "updates", "Bread-2.1.0-win-x64.zip")));
            Assert.False(File.Exists(Path.Combine(rig.Temp.Path, "updates", "Bread-2.1.0-win-x64.zip.part")));
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public async Task CheckForUpdates_AppliesUpToDateNoReleasesAndFailedResults()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var feed = FeedJson("1.0.0", "Stable", "Bread-1.0.0-win-x64.zip", "https://example.test/pkg.zip", new string('a', 64), 16, "Old notes");
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/uptodate" => BytesResponse(Encoding.UTF8.GetBytes(feed)),
            "/empty" => BytesResponse("[]"u8.ToArray()),
            "/error" => new HttpResponseMessage(HttpStatusCode.BadGateway),
            _ => BytesResponse(Encoding.UTF8.GetBytes("{broken")),
        });
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            using var vm = CreatePage(fixture, host, rig.Installation, rig.Updates, rig.Settings, Path.Combine(rig.Temp.Path, "updates"));

            var upToDate = await vm.CheckForUpdatesAsync("https://example.test/uptodate");
            Assert.Equal(UpdateCheckStatus.UpToDate, upToDate!.Status);
            Assert.False(vm.UpdateAvailable);
            Assert.False(vm.IsUpdateStatusError);
            Assert.Equal("1.0.0", vm.LatestVersionText);
            Assert.False(vm.CanInstallUpdate);
            Assert.False(vm.DownloadAndInstallUpdateCommand.CanExecute(null));
            Assert.True(vm.HasReleaseNotes);

            var none = await vm.CheckForUpdatesAsync("https://example.test/empty");
            Assert.Equal(UpdateCheckStatus.NoReleases, none!.Status);
            Assert.False(vm.UpdateAvailable);
            Assert.False(vm.IsUpdateStatusError);
            Assert.Equal("none", vm.LatestVersionText);
            Assert.False(vm.HasReleaseNotes);
            Assert.Equal(string.Empty, vm.ReleaseNotesText);

            var error = await vm.CheckForUpdatesAsync("https://example.test/error");
            Assert.Equal(UpdateCheckStatus.Failed, error!.Status);
            Assert.True(vm.IsUpdateStatusError);
            Assert.False(vm.UpdateAvailable);
            Assert.Contains("502", vm.UpdateStatus);
            Assert.Equal("none", vm.LatestVersionText);

            var malformed = await vm.CheckForUpdatesAsync("https://example.test/malformed");
            Assert.Equal(UpdateCheckStatus.Failed, malformed!.Status);
            Assert.True(vm.IsUpdateStatusError);
            Assert.Contains("not valid JSON", vm.UpdateStatus);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public async Task DownloadAndInstall_RefusesInvalidSignatureAndUnsignedWithoutExplicitOptIn()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var packageBytes = CreatePackageBytes("2.1.0");
        var digest = Sha256Hex(packageBytes);
        var feed = FeedJson("2.1.0", "Stable", "Bread-2.1.0-win-x64.zip", "https://example.test/pkg.zip", digest, packageBytes.Length, "notes");
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/feed" => BytesResponse(Encoding.UTF8.GetBytes(feed)),
            "/pkg.zip" => BytesResponse(packageBytes),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var verifier = new FakeSignatureVerifier();
        var rig = CreateRig(verifier, handler);
        try
        {
            using var vm = CreatePage(fixture, host, rig.Installation, rig.Updates, rig.Settings, Path.Combine(rig.Temp.Path, "updates"));

            verifier.Status = SignatureStatus.Invalid;
            verifier.Detail = "digest mismatch";
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, (await vm.CheckForUpdatesAsync("https://example.test/feed"))!.Status);

            var invalid = await vm.DownloadAndInstallUpdateAsync();
            Assert.NotNull(invalid);
            Assert.False(invalid!.Success);
            Assert.True(vm.IsUpdateStatusError);
            Assert.Contains("Invalid", vm.UpdateStatus);
            Assert.True(vm.UpdateAvailable);
            Assert.False(vm.IsInstalled);
            Assert.Equal(0, vm.DownloadProgress);

            verifier.Status = SignatureStatus.NotSigned;
            verifier.Detail = "no signature";
            var unsignedRefused = await vm.DownloadAndInstallUpdateAsync();
            Assert.False(unsignedRefused!.Success);
            Assert.True(vm.IsUpdateStatusError);
            Assert.Contains("Not signed", vm.UpdateStatus);
            Assert.False(vm.IsInstalled);

            vm.AllowUnsignedPackage = true;
            var unsignedAllowed = await vm.DownloadAndInstallUpdateAsync();
            Assert.True(unsignedAllowed!.Success);
            Assert.Equal(SignatureStatus.NotSigned, unsignedAllowed.SignatureStatus);
            Assert.False(vm.IsUpdateStatusError);
            Assert.True(vm.IsInstalled);
            Assert.False(vm.UpdateAvailable);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public async Task DownloadAndInstall_WithoutAvailableReleaseReportsErrorWithoutInstalling()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            using var vm = CreatePage(fixture, host, rig.Installation, rig.Updates, rig.Settings, Path.Combine(rig.Temp.Path, "updates"));

            var result = await vm.DownloadAndInstallUpdateAsync();

            Assert.Null(result);
            Assert.True(vm.IsUpdateStatusError);
            Assert.Contains("No downloadable package", vm.UpdateStatus);
            Assert.False(vm.IsInstalled);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    // ---------------------------------------------------------------- rollback, uninstall, verify, settings

    [Fact]
    public void RollbackAndUninstall_AreConsentGatedReportStatusAndPreserveConfig()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            var configDir = Path.Combine(rig.Temp.Path, "config");
            Directory.CreateDirectory(configDir);
            var marker = Path.Combine(configDir, "settings.json");
            File.WriteAllText(marker, "user-config");
            var oldPackage = rig.Temp.File("old.zip");
            CreatePackage(oldPackage, "2.0.0");
            var newPackage = rig.Temp.File("new.zip");
            CreatePackage(newPackage, "2.1.0", ("nested/extra.txt", "extra"));
            Assert.True(rig.Installation.InstallFromPackage(oldPackage, null, UpdateChannel.Stable, SemanticVersion.Parse("2.0.0")).Success);

            var statuses = new List<(string Message, bool IsError)>();
            var notified = 0;
            using var vm = CreatePage(
                fixture,
                host,
                rig.Installation,
                rig.Updates,
                rig.Settings,
                Path.Combine(rig.Temp.Path, "updates"),
                statuses: statuses,
                notify: () => notified++);

            Assert.True(vm.IsInstalled);
            Assert.Contains("2.0.0", vm.InstalledSummary);
            Assert.Single(vm.History);
            Assert.False(vm.HasRollback);
            Assert.False(vm.CanRollback);
            vm.RunRollback();
            Assert.True(vm.IsInstallationStatusError);
            Assert.Contains("No rollback copy", vm.InstallationStatus);
            Assert.Equal(0, notified);

            Assert.True(rig.Installation.UpgradeFromPackage(newPackage, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);
            vm.RefreshState();
            Assert.True(vm.HasRollback);
            Assert.True(vm.CanRollback);
            Assert.True(vm.RollbackCommand.CanExecute(null));
            Assert.Contains("2.0.0", vm.RollbackSummary);
            Assert.Equal("2.1.0", rig.Installation.Inspect().Manifest?.Version);

            vm.RollbackCommand.Execute(null);

            Assert.False(vm.IsInstallationStatusError);
            Assert.Contains("Rolled back", vm.InstallationStatus);
            Assert.True(vm.IsInstalled);
            Assert.False(vm.HasRollback);
            Assert.False(vm.RollbackCommand.CanExecute(null));
            Assert.Equal("2.0.0", rig.Installation.Inspect().Manifest?.Version);
            Assert.False(File.Exists(Path.Combine(rig.Temp.Path, "install", "nested", "extra.txt")));
            Assert.Equal("user-config", File.ReadAllText(marker));
            Assert.False(statuses[^1].IsError);
            Assert.Equal(1, notified);

            Assert.False(vm.CanUninstall);
            Assert.False(vm.UninstallCommand.CanExecute(null));
            vm.RunUninstall();
            Assert.True(vm.IsInstallationStatusError);
            Assert.Contains("uninstall confirmation", vm.InstallationStatus);
            Assert.True(vm.IsInstalled);

            vm.UninstallConsent = true;
            Assert.True(vm.CanUninstall);
            Assert.True(vm.UninstallCommand.CanExecute(null));
            vm.UninstallCommand.Execute(null);

            Assert.False(vm.IsInstallationStatusError);
            Assert.Contains("Uninstalled", vm.InstallationStatus);
            Assert.False(vm.IsInstalled);
            Assert.False(vm.UninstallConsent);
            Assert.False(vm.HasHistory);
            Assert.Empty(vm.History);
            Assert.Equal("user-config", File.ReadAllText(marker));
            Assert.False(File.Exists(Path.Combine(rig.Temp.Path, "install", "Bread.exe")));
            Assert.Equal(2, notified);
            Assert.False(statuses[^1].IsError);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public void VerifyInstallation_ReportsVerifiedAndTamperedInstallations()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var rig = CreateRig(new FakeSignatureVerifier(), handler);
        try
        {
            var statuses = new List<(string Message, bool IsError)>();
            using var vm = CreatePage(
                fixture,
                host,
                rig.Installation,
                rig.Updates,
                rig.Settings,
                Path.Combine(rig.Temp.Path, "updates"),
                statuses: statuses);

            vm.RunVerifyInstallation();
            Assert.True(vm.IsVerificationStatusError);
            Assert.Contains("No installation manifest", vm.VerificationStatus);
            Assert.True(statuses[^1].IsError);

            var package = rig.Temp.File("pkg.zip");
            CreatePackage(package, "2.1.0");
            Assert.True(rig.Installation.InstallFromPackage(package, null, UpdateChannel.Stable, SemanticVersion.Parse("2.1.0")).Success);
            vm.RefreshState();

            vm.RunVerifyInstallation();
            Assert.False(vm.IsVerificationStatusError);
            Assert.Contains("Installation verified", vm.VerificationStatus);
            Assert.False(statuses[^1].IsError);

            File.WriteAllText(Path.Combine(rig.Temp.Path, "install", "data", "info.txt"), "tampered!!");
            vm.RunVerifyInstallation();
            Assert.True(vm.IsVerificationStatusError);
            Assert.Contains("Hash mismatch", vm.VerificationStatus);
            Assert.True(statuses[^1].IsError);
        }
        finally
        {
            rig.Temp.Dispose();
        }
    }

    [Fact]
    public void SettingsPreferences_PersistValidateAndRefreshThePageChannel()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settingsPath = fixture.Temp.File(SettingsStore.FileName);
        var service = new SettingsService(settingsPath);
        service.Load();
        var handler = new StubHttpMessageHandler(_ => BytesResponse("[]"u8.ToArray()));
        var verifier = new FakeSignatureVerifier();
        var installation = new InstallationService(
            Path.Combine(fixture.Temp.Path, "install"),
            Path.Combine(fixture.Temp.Path, "config"),
            verifier);
        using var updates = new UpdateService(new HttpClient(handler), verifier);
        using var page = new InstallAndUpdateViewModel(
            installation,
            updates,
            host,
            service,
            () => false,
            (_, _) => { },
            downloadDirectory: Path.Combine(fixture.Temp.Path, "updates"));

        var settingsVm = new SettingsViewModel(service, host, new TestStartup());
        Assert.Equal(new[] { "Stable", "Preview" }, settingsVm.UpdateChannelOptions);
        Assert.Equal("Stable", settingsVm.UpdateChannel);
        Assert.True(settingsVm.CheckForUpdatesOnStartup);

        settingsVm.UpdateChannel = "Preview";
        settingsVm.CheckForUpdatesOnStartup = false;
        settingsVm.Save();

        Assert.False(settingsVm.IsStatusError);
        Assert.Equal("Preview", settingsVm.UpdateChannel);
        var reloaded = new SettingsService(settingsPath).Load();
        Assert.Equal("Preview", reloaded.Update.Channel);
        Assert.False(reloaded.Update.CheckOnStartup);
        Assert.Equal(UpdateChannel.Preview, page.EffectiveChannel);
        Assert.Equal("Preview channel", page.ChannelText);
        Assert.False(page.CheckOnStartupEnabled);
        Assert.Contains("startup check is off", page.CheckOnStartupText);

        var invalidVm = new SettingsViewModel(new SettingsService(fixture.Temp.File("other-settings.json")), host, new TestStartup());
        invalidVm.UpdateChannel = "Nightly";
        invalidVm.Save();
        Assert.True(invalidVm.IsStatusError);
        Assert.Contains("Update channel must be Stable or Preview.", invalidVm.ValidationErrors);
        Assert.False(File.Exists(fixture.Temp.File("other-settings.json")));
    }

    // ---------------------------------------------------------------- MainViewModel startup check

    [Fact]
    public async Task MainViewModel_StartupCheckRaisesEventUpdatesStatusAndPageWhenUpdateAvailable()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settingsService = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        settingsService.Load();
        var feed = FeedJson("2.1.0", "Stable", "Bread-2.1.0-win-x64.zip", "https://example.test/pkg.zip", new string('a', 64), 16, "notes");
        var handler = new StubHttpMessageHandler(_ => BytesResponse(Encoding.UTF8.GetBytes(feed)));
        var verifier = new FakeSignatureVerifier();
        var installation = new InstallationService(
            Path.Combine(fixture.Temp.Path, "install"),
            Path.Combine(fixture.Temp.Path, "config"),
            verifier);
        using var updateService = new UpdateService(new HttpClient(handler), verifier, currentVersion: "2.0.0-pre");
        using var vm = new MainViewModel(
            host,
            new LogHub(),
            settingsService: settingsService,
            startupRegistration: new TestStartup(),
            installationService: installation,
            updateService: updateService);
        var messages = new List<string>();
        vm.UpdateAvailableRaised += (_, message) => messages.Add(message);

        await vm.CheckForUpdatesOnStartupAsync();

        var message = Assert.Single(messages);
        Assert.Contains("2.1.0", message);
        Assert.Equal(message, vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, vm.Updates.LastCheckResult?.Status);
        Assert.True(vm.Updates.UpdateAvailable);
        Assert.Equal("2.1.0", vm.Updates.LatestVersionText);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task MainViewModel_StartupCheckSkipsWhenDisabledAndStaysQuietOnNoUpdateOrFailure()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settingsService = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        settingsService.Load();
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/error" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            _ => BytesResponse("[]"u8.ToArray()),
        });
        var verifier = new FakeSignatureVerifier();
        var installation = new InstallationService(
            Path.Combine(fixture.Temp.Path, "install"),
            Path.Combine(fixture.Temp.Path, "config"),
            verifier);
        using var updateService = new UpdateService(new HttpClient(handler), verifier, currentVersion: "2.0.0-pre");
        using var vm = new MainViewModel(
            host,
            new LogHub(),
            settingsService: settingsService,
            startupRegistration: new TestStartup(),
            installationService: installation,
            updateService: updateService);
        var messages = new List<string>();
        vm.UpdateAvailableRaised += (_, message) => messages.Add(message);

        await vm.CheckForUpdatesOnStartupAsync();
        Assert.Empty(messages);
        Assert.Equal(UpdateCheckStatus.NoReleases, vm.Updates.LastCheckResult?.Status);
        Assert.Equal("Ready.", vm.StatusMessage);
        Assert.Single(handler.Requests);

        settingsService.Current.Update.CheckOnStartup = false;
        await vm.CheckForUpdatesOnStartupAsync();
        Assert.Single(handler.Requests);
        Assert.Empty(messages);

        settingsService.Current.Update.CheckOnStartup = true;
        await vm.CheckForUpdatesOnStartupAsync();
        Assert.Equal(2, handler.Requests.Count);
        Assert.Empty(messages);
    }

    [Fact]
    public async Task MainViewModel_StartupCheckFailureAndSettingsSaveRefreshTheUpdatePage()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settingsService = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        settingsService.Load();
        var feed = FeedJson("2.1.0-preview.1", "Preview", "Bread-2.1.0-preview.1-win-x64.zip", "https://example.test/pkg.zip", new string('a', 64), 16, "preview notes");
        var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/error" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            _ => BytesResponse(Encoding.UTF8.GetBytes(feed)),
        });
        var verifier = new FakeSignatureVerifier();
        var installation = new InstallationService(
            Path.Combine(fixture.Temp.Path, "install"),
            Path.Combine(fixture.Temp.Path, "config"),
            verifier);
        using var updateService = new UpdateService(new HttpClient(handler), verifier, currentVersion: "2.0.0-pre");
        using var vm = new MainViewModel(
            host,
            new LogHub(),
            settingsService: settingsService,
            startupRegistration: new TestStartup(),
            installationService: installation,
            updateService: updateService);

        vm.Settings.UpdateChannel = "Preview";
        vm.Settings.Save();
        Assert.False(vm.Settings.IsStatusError);
        Assert.Equal(UpdateChannel.Preview, vm.Updates.EffectiveChannel);
        Assert.Equal("Preview channel", vm.Updates.ChannelText);

        await vm.CheckForUpdatesOnStartupAsync();
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, vm.Updates.LastCheckResult?.Status);
        Assert.Equal("2.1.0-preview.1", vm.Updates.LatestVersionText);

        // A failed startup check is logged and reflected on the page without raising the tray event.
        settingsService.Current.Update.CheckOnStartup = true;
        var failingHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var failingService = new UpdateService(new HttpClient(failingHandler), verifier, currentVersion: "2.0.0-pre");
        using var failingVm = new MainViewModel(
            host,
            new LogHub(),
            settingsService: settingsService,
            startupRegistration: new TestStartup(),
            installationService: installation,
            updateService: failingService);
        var raised = 0;
        failingVm.UpdateAvailableRaised += (_, _) => raised++;
        await failingVm.CheckForUpdatesOnStartupAsync();
        Assert.Equal(0, raised);
        Assert.Equal(UpdateCheckStatus.Failed, failingVm.Updates.LastCheckResult?.Status);
        Assert.True(failingVm.Updates.IsUpdateStatusError);
        Assert.Equal("Ready.", failingVm.StatusMessage);
    }
}

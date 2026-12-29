namespace Bread.Desktop.Tests;

using Bread.Application.Diagnostics;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Application.Tests;
using Bread.Core.Diagnostics;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;
using Microsoft.Extensions.Logging;

public class DiagnosticsLabViewModelTests
{
    private static DiagnosticRecorder CreateRecorder() =>
        new(
            new DiagnosticRedactor(@"C:\Users\alice", "alice"),
            new DiagnosticRecordingLimits(50, 5, 5),
            () => 100);

    [Fact]
    public void Update_RendersCollectionsSummariesAndEmptyStateFlags()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub();
        logHub.CreateLogger("Bread.Tests").LogError("boom at {Path}", @"C:\Users\alice\x");
        using var service = new DiagnosticsLabService(
            host,
            logHub,
            CreateRecorder(),
            () => new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero),
            "1.0.0");
        using var vm = new DiagnosticsLabViewModel(service, action => action(), () => true);
        var initial = service.Sample(developerMode: true);
        Assert.NotEmpty(initial.Devices);

        vm.Update(initial);

        Assert.True(vm.DeveloperMode);
        Assert.True(vm.HasDevices);
        Assert.True(vm.HasControllerOutputs);
        Assert.True(vm.HasPipelineStages);
        Assert.True(vm.HasHealthMonitors);
        Assert.True(vm.HasErrors);
        Assert.True(vm.HasCompatibilityFindings);
        Assert.False(vm.HasMacroHistory);
        Assert.False(vm.HasProfileHistory);
        Assert.False(vm.HasLiveEvents);
        Assert.Single(vm.Errors);
        Assert.Contains("%USERPROFILE%", vm.Errors[0].Message);
        Assert.Contains("Capture stopped", vm.SessionSummary);
        Assert.Contains("Driver ready", vm.SessionSummary);
        Assert.Contains("Asynchronous pipeline", vm.PipelineSummaryText);
        Assert.NotEqual("-", vm.PerformanceThreads);
        Assert.StartsWith("Updated 0", vm.LastUpdatedText);
        Assert.Contains("Bread 1.0.0", vm.LastUpdatedText);
        Assert.Contains("Developer mode on", vm.DeveloperEnvironmentText);
        Assert.Equal("Start recording", vm.RecordingToggleText);
        Assert.NotEqual("No snapshot yet.", vm.CompatibilitySummary);
        Assert.Empty(vm.QueueGraphPoints);
        Assert.Empty(vm.LatencyGraphPoints);
    }

    [Fact]
    public void ToggleRecording_StartsStopsAndFillsGraphsAndHistory()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        using var service = new DiagnosticsLabService(host, new LogHub(), CreateRecorder());
        using var vm = new DiagnosticsLabViewModel(service, action => action(), () => true);

        vm.ToggleRecording();
        Assert.True(vm.IsRecording);
        Assert.Equal("Stop recording", vm.RecordingToggleText);
        Assert.StartsWith("REC", vm.RecordingStatusText);

        vm.Update(service.Sample());
        vm.Update(service.Sample());
        Assert.Equal(2, vm.QueueGraphPoints.Count);
        Assert.Equal(2, vm.LatencyGraphPoints.Count);
        Assert.Contains("Last 2 sample(s)", vm.QueueGraphSummary);
        Assert.Contains("Last 2 sample(s)", vm.LatencyGraphSummary);
        Assert.All(vm.QueueGraphPoints, p =>
        {
            Assert.InRange(p.X, 0, DiagnosticsLabViewModel.GraphWidth);
            Assert.InRange(p.Y, 0, DiagnosticsLabViewModel.GraphHeight);
        });

        vm.Update(service.Sample());
        Assert.Equal(3, vm.QueueGraphPoints.Count);

        vm.ToggleRecording();
        Assert.False(vm.IsRecording);
        Assert.Equal("Start recording", vm.RecordingToggleText);
        Assert.StartsWith("Not recording", vm.RecordingStatusText);

        vm.ClearHistoryCommand.Execute(null);
        Assert.Empty(vm.QueueGraphPoints);
        Assert.Equal("No queue samples recorded yet.", vm.QueueGraphSummary);
        Assert.Equal("No latency samples recorded yet.", vm.LatencyGraphSummary);
    }

    [Fact]
    public void LiveMonitor_IsOptInCapsRowsAndIgnoresEventsWhenOff()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        using var service = new DiagnosticsLabService(host, new LogHub(), CreateRecorder());
        using var vm = new DiagnosticsLabViewModel(service, action => action(), () => true);

        service.Recorder.Publish(DiagnosticCategory.Input, DiagnosticSeverity.Info, "k", "A", "pressed");
        Assert.Empty(vm.LiveEvents);

        vm.IsLiveMonitorEnabled = true;
        for (var i = 0; i < 130; i++)
        {
            service.Recorder.Publish(DiagnosticCategory.Input, DiagnosticSeverity.Info, "k", $"K{i}", "pressed");
        }

        Assert.Equal(DiagnosticsLabViewModel.MaxLiveEvents, vm.LiveEvents.Count);
        Assert.Equal("K129", vm.LiveEvents[^1].Text.Split('·')[1].Trim());
        Assert.True(vm.HasLiveEvents);

        vm.ClearLiveCommand.Execute(null);
        Assert.Empty(vm.LiveEvents);
        Assert.False(vm.HasLiveEvents);

        service.Recorder.Publish(DiagnosticCategory.Input, DiagnosticSeverity.Info, "k", "B", "pressed");
        Assert.Single(vm.LiveEvents);

        vm.IsLiveMonitorEnabled = false;
        Assert.Empty(vm.LiveEvents);
        service.Recorder.Publish(DiagnosticCategory.Input, DiagnosticSeverity.Info, "k", "C", "pressed");
        Assert.Empty(vm.LiveEvents);
    }

    [Fact]
    public void ExportBundle_WritesRedactedZipAndReportsErrorsWithoutThrowing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "bread-vm-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var fixture = new HostFixture();
            using var host = fixture.CreateHost();
            var logHub = new LogHub();
            logHub.CreateLogger("Bread.Tests").LogWarning("warn at {Path}", @"C:\Users\alice\y");
            using var service = new DiagnosticsLabService(host, logHub, CreateRecorder());
            using var vm = new DiagnosticsLabViewModel(service, action => action(), () => true);
            vm.IsLiveMonitorEnabled = true;
            service.Recorder.Publish(DiagnosticCategory.Input, DiagnosticSeverity.Info, "k", "A", "pressed");
            vm.ToggleRecording();
            vm.Update(service.Sample());
            var path = Path.Combine(directory, "bundle.zip");
            vm.BundlePath = path;

            vm.ExportBundleCommand.Execute(null);

            Assert.False(vm.IsExportError);
            Assert.Contains("Exported 4 entries", vm.ExportStatus);
            Assert.Contains("redacted", vm.ExportStatus);
            Assert.True(File.Exists(path));
            using (var archive = System.IO.Compression.ZipFile.OpenRead(path))
            {
                var entry = archive.GetEntry(DiagnosticBundleExporter.SnapshotEntry)!;
                using var reader = new StreamReader(entry.Open());
                var json = reader.ReadToEnd();
                Assert.DoesNotContain("alice", json, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("%USERPROFILE%", json);
                Assert.Contains("pressed", json);
            }

            vm.BundlePath = Path.Combine(directory, "as-directory");
            Directory.CreateDirectory(vm.BundlePath);
            vm.ExportBundleCommand.Execute(null);
            Assert.True(vm.IsExportError);
            Assert.Contains("Bundle export failed", vm.ExportStatus);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void SettingsViewModel_DeveloperModeDefaultsFalsePersistsAndReloads()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var filePath = fixture.Temp.File(SettingsStore.FileName);
        var service = new SettingsService(filePath);
        var vm = new SettingsViewModel(service, host, new NoopStartup());

        Assert.False(vm.DeveloperMode);
        Assert.False(vm.BuildCandidate().Diagnostics.DeveloperMode);

        vm.DeveloperMode = true;
        vm.Save();
        Assert.False(vm.IsStatusError);
        Assert.True(service.Current.Diagnostics.DeveloperMode);
        Assert.True(vm.BuildCandidate().Diagnostics.DeveloperMode);

        var reloaded = new SettingsService(filePath);
        reloaded.Load();
        Assert.True(reloaded.Current.Diagnostics.DeveloperMode);
        var secondVm = new SettingsViewModel(reloaded, host, new NoopStartup());
        Assert.True(secondVm.DeveloperMode);
        secondVm.DeveloperMode = false;
        secondVm.Save();
        Assert.False(reloaded.Current.Diagnostics.DeveloperMode);
        Assert.False(secondVm.DeveloperMode);
    }

    [Fact]
    public void MainViewModel_ExposesLabAndTracksDeveloperModeThroughSettingsSave()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub();
        var settingsPath = fixture.Temp.File(SettingsStore.FileName);
        var settings = new SettingsService(settingsPath);
        settings.Load();
        using var vm = new MainViewModel(
            host,
            logHub,
            dispatch: action => action(),
            installDriver: () => true,
            confirmDiscard: _ => true,
            settingsService: settings,
            startupRegistration: new NoopStartup());

        Assert.False(vm.IsDeveloperModeEnabled);
        Assert.NotNull(vm.LabService);
        Assert.NotNull(vm.Lab);
        var changes = ViewModelTestHelpers.RecordPropertyChanged(vm);

        vm.Settings.DeveloperMode = true;
        vm.Settings.Save();
        Assert.True(vm.IsDeveloperModeEnabled);
        Assert.Contains(nameof(MainViewModel.IsDeveloperModeEnabled), changes);

        vm.RefreshDiagnosticsCommand.Execute(null);
        Assert.NotNull(vm.Lab.Snapshot);
        Assert.True(vm.Lab.DeveloperMode);

        vm.Settings.DeveloperMode = false;
        vm.Settings.Save();
        Assert.False(vm.IsDeveloperModeEnabled);
    }

    private sealed class NoopStartup : IStartupRegistration
    {
        public bool IsEnabled() => false;

        public bool SetEnabled(bool enabled, out string? error)
        {
            error = null;
            return true;
        }
    }
}

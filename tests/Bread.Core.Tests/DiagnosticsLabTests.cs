namespace Bread.Core.Tests;

using System.IO.Compression;
using System.Text.Json;
using Bread.Core.Diagnostics;

public class DiagnosticsLabTests
{
    private static DiagnosticRedactor CreateRedactor() =>
        new(@"C:\Users\alice", "alice");

    [Fact]
    public void Redactor_ReplacesProfileUserNameAndDeviceInstancePaths()
    {
        var redactor = CreateRedactor();

        Assert.Equal("%USERPROFILE%\\Documents\\log.txt", redactor.Redact(@"C:\Users\alice\Documents\log.txt"));
        Assert.Equal("%USERPROFILE%\\Desktop", redactor.Redact(@"D:\Users\bob\Desktop"));
        Assert.Equal("user <user> pressed A", redactor.Redact("user alice pressed A"));
        Assert.DoesNotContain("serial-1234", redactor.Redact(@"hid#vid_045e&pid_028e#serial-1234"));
        Assert.StartsWith(@"hid#<redacted-device-", redactor.Redact(@"hid#vid_045e&pid_028e#serial-1234"));
        Assert.Equal(string.Empty, redactor.Redact(null));
        Assert.Equal(string.Empty, redactor.Redact("   ").Trim());
    }

    [Fact]
    public void Redactor_DeviceKeysAreStableAndKindPrefixed()
    {
        var redactor = CreateRedactor();
        var first = redactor.RedactDeviceKey("keyboard|strong|1", "keyboard");
        var second = redactor.RedactDeviceKey("keyboard|strong|1", "keyboard");
        var other = redactor.RedactDeviceKey("mouse|other|2", "mouse");

        Assert.Equal(first, second);
        Assert.StartsWith("keyboard-", first);
        Assert.StartsWith("mouse-", other);
        Assert.NotEqual(first, other);
        Assert.DoesNotContain("strong", first);
        Assert.Equal("device-00000000", redactor.RedactDeviceKey(null));
    }

    [Fact]
    public void Recorder_PublishesLiveEventsButRetainsNothingUntilRecordingStarts()
    {
        var recorder = new DiagnosticRecorder(CreateRedactor(), new DiagnosticRecordingLimits(3, 2, 2), () => 1);
        var live = new List<DiagnosticEvent>();
        recorder.LiveEventPublished += (_, e) => live.Add(e);

        recorder.Publish(DiagnosticCategory.Input, DiagnosticSeverity.Info, "keyboard", "A", "pressed");
        recorder.RecordQueueSample(new QueueSample(1, 1, 8, 4, 0, 0));
        recorder.RecordMacroExecution(new MacroExecutionRecord(1, "m", "Macro", "Started", null, 0, 1));
        recorder.RecordProfileSwitch(new ProfileSwitchRecord(1, null, "a", "A", "b", "B", "manual"));

        Assert.False(recorder.IsRecording);
        Assert.Single(live);
        var idle = recorder.Snapshot();
        Assert.Empty(idle.Events);
        Assert.Empty(idle.QueueSamples);
        Assert.Empty(idle.LatencySamples);
        Assert.Empty(idle.MacroHistory);
        Assert.Empty(idle.ProfileSwitchHistory);
    }

    [Fact]
    public void Recorder_RetainsBoundedRedactedHistoryAndRaisesStateChanges()
    {
        var recorder = new DiagnosticRecorder(CreateRedactor(), new DiagnosticRecordingLimits(3, 2, 2), () => 1);
        var stateChanges = 0;
        recorder.RecordingStateChanged += (_, _) => stateChanges++;

        recorder.StartRecording();
        recorder.StartRecording();
        Assert.Equal(1, stateChanges);

        for (var i = 0; i < 5; i++)
        {
            recorder.Publish(
                DiagnosticCategory.Input,
                DiagnosticSeverity.Info,
                "keyboard",
                $"k{i}",
                $@"C:\Users\alice\file{i} alice");
        }

        recorder.RecordQueueSample(new QueueSample(1, 1, 8, 4, 0, 0));
        recorder.RecordQueueSample(new QueueSample(2, 2, 8, 4, 0, 0));
        recorder.RecordQueueSample(new QueueSample(3, 3, 8, 4, 0, 0));
        recorder.RecordLatencySample(new LatencySample(1, 1, 2, 3, 4));
        recorder.RecordLatencySample(new LatencySample(2, 1, 2, 3, 4));
        recorder.RecordLatencySample(new LatencySample(3, 1, 2, 3, 4));

        for (var i = 0; i < 4; i++)
        {
            recorder.RecordMacroExecution(new MacroExecutionRecord(
                i, $"m{i}", $@"Macro alice {i}", "Started", "TriggerPressed", 0, 2));
            recorder.RecordProfileSwitch(new ProfileSwitchRecord(
                i, 1, "from", "From", "to", "To", "automatic"));
        }

        var snapshot = recorder.Snapshot();
        Assert.True(snapshot.IsRecording);
        Assert.Equal(new long[] { 3, 4, 5 }, snapshot.Events.Select(e => e.Sequence));
        Assert.All(snapshot.Events, e =>
        {
            Assert.DoesNotContain("alice", e.Detail);
            Assert.StartsWith("%USERPROFILE%", e.Detail);
            Assert.Equal("1", e.TimestampTicks.ToString());
        });
        Assert.Equal(3, snapshot.Events.Count);
        Assert.Equal(3, snapshot.EventCapacity);
        Assert.Equal(new long[] { 2, 3 }, snapshot.QueueSamples.Select(s => s.TimestampTicks));
        Assert.Equal(new long[] { 2, 3 }, snapshot.LatencySamples.Select(s => s.TimestampTicks));
        Assert.Equal(new[] { "m2", "m3" }, snapshot.MacroHistory.Select(m => m.MacroId));
        Assert.All(snapshot.MacroHistory, m => Assert.StartsWith("Macro <user> ", m.Name));
        Assert.Equal(new[] { "m2", "m3" }, snapshot.MacroHistory.Select(m => m.MacroId));
        Assert.Equal(2, snapshot.ProfileSwitchHistory.Count);

        recorder.StopRecording();
        Assert.Equal(2, stateChanges);
        var stopped = recorder.Snapshot();
        Assert.False(stopped.IsRecording);
        Assert.Equal(3, stopped.Events.Count);

        recorder.Clear();
        Assert.Empty(recorder.Snapshot().Events);
        Assert.Empty(recorder.Snapshot().MacroHistory);
    }

    [Fact]
    public void Recorder_RejectsNonPositiveLimits()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DiagnosticRecorder(limits: new DiagnosticRecordingLimits(0, 1, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DiagnosticRecordingLimits(1, 0, 1).Validate());
    }

    [Fact]
    public void CompatibilityReport_IsSoftwareOnlyAndReportsEachArea()
    {
        var generated = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var report = HardwareCompatibilityEvaluator.Evaluate(
            new HardwareCompatibilityInput(
                DriverReady: false,
                DriverDetail: null,
                InputCaptureRunning: false,
                KeyboardCount: 0,
                MouseCount: 0,
                PhysicalControllerCount: 0,
                MaskingAvailable: false,
                MaskingSuspended: false,
                MaskingRuleCount: 0,
                SlotCount: 0,
                EmulationStarted: false),
            generated);

        Assert.Equal(generated, report.GeneratedUtc);
        Assert.Equal(DiagnosticsStatus.Error, report.OverallStatus);
        Assert.Contains(report.Findings, f => f.Area == "Virtual controller driver" && f.Status == DiagnosticsStatus.Error);
        Assert.Contains(report.Findings, f => f.Area == "Input capture" && f.Status == DiagnosticsStatus.Attention);
        Assert.Contains(report.Findings, f => f.Area == "Physical controllers" && f.Status == DiagnosticsStatus.Info);
        Assert.Contains(report.Findings, f => f.Area == "HID masking" && f.Status == DiagnosticsStatus.Unavailable);
        Assert.Contains(report.Findings, f => f.Area == "Emulation slots" && f.Status == DiagnosticsStatus.Attention);
        var validation = report.Findings.Single(f => f.Area == "Hardware validation");
        Assert.Equal(DiagnosticsStatus.Info, validation.Status);
        Assert.Contains("hardware session", validation.Detail, StringComparison.OrdinalIgnoreCase);

        var healthy = HardwareCompatibilityEvaluator.Evaluate(
            new HardwareCompatibilityInput(
                DriverReady: true,
                DriverDetail: "HidMaestro ready",
                InputCaptureRunning: true,
                KeyboardCount: 1,
                MouseCount: 1,
                PhysicalControllerCount: 1,
                MaskingAvailable: true,
                MaskingSuspended: false,
                MaskingRuleCount: 2,
                SlotCount: 1,
                EmulationStarted: true),
            generated);
        Assert.Equal(DiagnosticsStatus.Ok, healthy.OverallStatus);
        Assert.Equal("HidMaestro ready", healthy.Findings[0].Detail);
        Assert.Contains(healthy.Findings, f => f.Area == "Input capture" && f.Status == DiagnosticsStatus.Ok);
    }

    [Fact]
    public void BundleExporter_WritesManifestSnapshotEventsErrorsAndRedactsNothingFurther()
    {
        var temp = Path.Combine(Path.GetTempPath(), "bread-diag-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var snapshot = BuildSnapshot();
            var path = Path.Combine(temp, "nested", "bundle.zip");
            var result = DiagnosticBundleExporter.Export(snapshot, path);

            Assert.True(File.Exists(path));
            Assert.Equal(4, result.EntryCount);
            Assert.Equal(1, result.EventCount);
            Assert.Equal(2, result.ErrorCount);
            Assert.True(result.WasRedacted);
            Assert.Equal(new FileInfo(path).Length, result.SizeBytes);
            Assert.False(File.Exists(path + ".tmp"));

            using var archive = ZipFile.OpenRead(path);
            Assert.Equal(
                new[] { DiagnosticBundleExporter.ManifestEntry, DiagnosticBundleExporter.SnapshotEntry, DiagnosticBundleExporter.EventsEntry, DiagnosticBundleExporter.ErrorsEntry },
                archive.Entries.Select(e => e.FullName).ToArray());

            var manifest = ReadEntry(archive, DiagnosticBundleExporter.ManifestEntry);
            using var manifestJson = JsonDocument.Parse(manifest);
            Assert.True(manifestJson.RootElement.GetProperty("redacted").GetBoolean());
            Assert.Equal("1.2.3", manifestJson.RootElement.GetProperty("appVersion").GetString());
            Assert.Equal(1, manifestJson.RootElement.GetProperty("recording").GetProperty("events").GetInt32());
            Assert.Equal(2, manifestJson.RootElement.GetProperty("errorCount").GetInt32());

            var snapshotJson = ReadEntry(archive, DiagnosticBundleExporter.SnapshotEntry);
            Assert.Contains("%USERPROFILE%", snapshotJson);
            Assert.DoesNotContain("alice", snapshotJson, StringComparison.OrdinalIgnoreCase);
            var eventsJson = ReadEntry(archive, DiagnosticBundleExporter.EventsEntry);
            Assert.Contains("A", eventsJson);
            var errorsText = ReadEntry(archive, DiagnosticBundleExporter.ErrorsEntry);
            Assert.Contains("[Warning] Tests: warning message", errorsText);
            Assert.Contains("[Error] Tests: error message", errorsText);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void BundleExporter_RejectsEmptyPath()
    {
        var snapshot = BuildSnapshot();
        Assert.Throws<ArgumentException>(() => DiagnosticBundleExporter.Export(snapshot, " "));
    }

    private static string ReadEntry(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name)!;
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private static DiagnosticsLabSnapshot BuildSnapshot()
    {
        var generated = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var recording = new DiagnosticsRecordingSnapshot(
            true,
            100,
            10,
            10,
            new[]
            {
                new DiagnosticEvent(1, 10, DiagnosticCategory.Input, DiagnosticSeverity.Info, "keyboard", "A", "pressed in %USERPROFILE%"),
            },
            new[] { new QueueSample(10, 2, 8, 4, 0, 0) },
            new[] { new LatencySample(10, 1.5, 2.5, 0.5, 1.0) },
            Array.Empty<MacroExecutionRecord>(),
            Array.Empty<ProfileSwitchRecord>());
        return new DiagnosticsLabSnapshot(
            generated,
            "1.2.3",
            ".NET test",
            "Windows test",
            "X64",
            DeveloperMode: true,
            InputCaptureRunning: true,
            EmulationStarted: false,
            SlotCount: 1,
            DriverReady: true,
            ActiveGameProfile: "Demo",
            MaskingAvailable: false,
            MaskingRuleCount: 0,
            MaskingSuspended: false,
            new RawInputDiagnosticSummary(true, true, 1, 1, 10, 5, 5, 0, 0, 0, 0),
            new PipelineSummary(false, 5, 1, 5, 0, 0, 0, 0, 0, 0, 1, 2, 1.5, 0.5, 1, 1, 5, 0, 0, 0, 8, 4),
            Array.Empty<DiagnosticsDeviceInfo>(),
            Array.Empty<ControllerOutputSnapshot>(),
            Array.Empty<PipelineStageReading>(),
            Array.Empty<HealthMonitorReading>(),
            new[]
            {
                new ErrorHistoryRecord(1, generated, "Tests", "warning message", false),
                new ErrorHistoryRecord(2, generated, "Tests", "error message", true),
            },
            new PerformanceMetrics(1, 1, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), 1, 5, 0, 0, 1.5, 2.5, 0.5, 1.0),
            HardwareCompatibilityEvaluator.Evaluate(
                new HardwareCompatibilityInput(true, "ready", true, 1, 1, 0, false, false, 0, 1, false),
                generated),
            recording);
    }
}

namespace Bread.Application.Tests;

using Bread.Application.Diagnostics;
using Bread.Application.Logging;
using Bread.Core.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Macros;
using Bread.Core.Profiles;
using Microsoft.Extensions.Logging;

public class DiagnosticsLabServiceTests
{
    private static DiagnosticRecorder CreateRecorder(Func<long>? clock = null) =>
        new(
            new DiagnosticRedactor(@"C:\Users\alice", "alice"),
            new DiagnosticRecordingLimits(50, 10, 10),
            clock);

    [Fact]
    public void Sample_CapturesSessionDevicesOutputsStagesHealthAndErrors()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 20);
        logHub.CreateLogger("Bread.Tests").LogWarning("warning at {Path}", @"C:\Users\alice\file");
        using var service = new DiagnosticsLabService(
            host,
            logHub,
            CreateRecorder(() => 100),
            () => new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero),
            "9.9.9");

        var snapshot = service.Sample(developerMode: true);

        Assert.Equal("9.9.9", snapshot.AppVersion);
        Assert.True(snapshot.DeveloperMode);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero), snapshot.CapturedUtc);
        Assert.False(snapshot.Recording.IsRecording);
        Assert.Empty(snapshot.Recording.QueueSamples);
        Assert.Empty(snapshot.Recording.LatencySamples);
        Assert.Contains(snapshot.Devices, d => d.Kind == "Keyboard" && d.DeviceKey.StartsWith("keyboard-"));
        Assert.Contains(snapshot.Devices, d => d.Kind == "Virtual controller");
        var output = Assert.Single(snapshot.ControllerOutputs);
        Assert.Equal(1u, output.SlotNumber);
        Assert.False(output.IsConnected);
        Assert.Equal("not plugged in", output.ConnectedText);
        Assert.Equal("none", output.ButtonsText);
        Assert.Equal("center", output.DpadText);
        Assert.Equal("LT 0, RT 0", output.TriggerText);
        Assert.Equal(5, snapshot.PipelineStages.Count);
        Assert.Equal(4, snapshot.HealthMonitors.Count);
        Assert.Contains(snapshot.HealthMonitors, h => h.Name == "Virtual controller driver" && h.Status == DiagnosticsStatus.Ok);
        var error = Assert.Single(snapshot.Errors);
        Assert.Equal("warning at %USERPROFILE%\\file", error.Message);
        Assert.False(error.IsError);
        Assert.False(snapshot.RawInput.IsAvailable);
        Assert.DoesNotContain(snapshot.Compatibility.Findings, f => f.Area == "Hardware validation" && f.Detail.Length == 0);
        Assert.Contains(snapshot.Compatibility.Findings, f => f.Detail.Contains("hardware session", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Sample_RecordsQueueAndLatencySamplesOnlyWhileRecordingAndRespectsHistoryLimits()
    {
        var tick = 0L;
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        using var service = new DiagnosticsLabService(
            host,
            new LogHub(),
            CreateRecorder(() => ++tick));

        service.Sample();
        service.Sample();
        Assert.Empty(service.Recorder.Snapshot().QueueSamples);

        service.StartRecording();
        Assert.True(service.IsRecording);
        for (var i = 0; i < 13; i++)
        {
            service.Sample();
        }

        var snapshot = service.Recorder.Snapshot();
        Assert.Equal(10, snapshot.QueueSamples.Count);
        Assert.Equal(10, snapshot.LatencySamples.Count);
        Assert.Equal(2048, snapshot.QueueSamples[0].InputCapacity);
        Assert.Equal(64, snapshot.QueueSamples[0].MovementCapacity);

        service.StopRecording();
        Assert.False(service.IsRecording);
        var afterStop = service.Recorder.Snapshot();
        service.Sample();
        Assert.Equal(afterStop.QueueSamples.Count, service.Recorder.Snapshot().QueueSamples.Count);
    }

    [Fact]
    public void InputActivity_PublishesLiveRedactedEventAndRecordsOnlyWhenRecording()
    {
        using var fixture = new HostFixture();
        var keyboard = new Bread.Core.Domain.Keyboard(1, @"hid#vid_045e&pid_0001#serial-xyz", "strong-name", @"C:\Users\alice\keyboard");
        fixture.Monitor.KeyboardsList.Add(keyboard);
        using var host = fixture.CreateHost(keyboardOutput: new FakeKeyboardOutput());
        using var service = new DiagnosticsLabService(host, new LogHub(), CreateRecorder());
        var live = new List<DiagnosticEvent>();
        service.Recorder.LiveEventPublished += (_, e) => live.Add(e);

        fixture.Monitor.RaiseInput(keyboard, InputKey.A, isDown: true, timestampTicks: 420);

        var published = Assert.Single(live);
        Assert.Equal(DiagnosticCategory.Input, published.Category);
        Assert.Equal("A", published.Control);
        Assert.Equal("pressed", published.Detail);
        Assert.Equal(420, published.TimestampTicks);
        Assert.StartsWith("keyboard [keyboard-", published.Source);
        Assert.DoesNotContain("serial", published.Source);
        Assert.Empty(service.Recorder.Snapshot().Events);

        service.StartRecording();
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, isDown: false, timestampTicks: 430);
        var stored = Assert.Single(service.Recorder.Snapshot().Events);
        Assert.Equal("released", stored.Detail);
        Assert.Equal(430, stored.TimestampTicks);
    }

    [Fact]
    public void GameProfileSwitch_IsRaisedForManualSwitchAndRecordedWhenRecording()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        using var service = new DiagnosticsLabService(host, new LogHub(), CreateRecorder());
        var switches = new List<GameProfileSwitchedEventArgs>();
        host.GameProfileSwitched += (_, e) => switches.Add(e);

        host.ApplyGameProfile(new GameProfile { Name = "Game A" });
        host.ApplyGameProfile(new GameProfile { Name = "Game A" });
        host.ApplyGameProfile(new GameProfile { Name = "Game B" });
        host.ApplyGameProfile(null);

        Assert.Equal(3, switches.Count);
        Assert.Equal("(none)", switches[0].FromProfileName);
        Assert.Equal("Game A", switches[0].ToProfileName);
        Assert.Equal("manual", switches[0].Source);
        Assert.Equal("Game A", switches[1].FromProfileName);
        Assert.Equal("Game B", switches[1].ToProfileName);
        Assert.Equal("(none)", switches[2].ToProfileName);
        Assert.Empty(service.Recorder.Snapshot().ProfileSwitchHistory);

        service.StartRecording();
        host.ApplyGameProfile(new GameProfile { Name = "Game C" });
        var stored = Assert.Single(service.Recorder.Snapshot().ProfileSwitchHistory);
        Assert.Equal("Game C", stored.ToProfileName);
        Assert.Equal("manual", stored.Source);
        Assert.Contains("Game C", stored.Summary);
    }

    [Fact]
    public void MacroSchedulerEvent_IsRecordedInMacroHistoryWhileRecording()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        using var service = new DiagnosticsLabService(host, new LogHub(), CreateRecorder());

        service.StartRecording();
        var method = typeof(BreadHost).GetMethod(
            "RaiseMacroRunChangedIfAny",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        var transition = new MacroSchedulerEvent(
            MacroSchedulerEventKind.Started,
            "macro-1",
            "Burst",
            null,
            100);
        method!.Invoke(host, new object[] { new[] { transition } });

        var stored = Assert.Single(service.Recorder.Snapshot().MacroHistory);
        Assert.Equal("macro-1", stored.MacroId);
        Assert.Equal("Burst", stored.Name);
        Assert.Equal("Started", stored.Kind);
        Assert.Equal(-1, stored.StepIndex);
        Assert.Equal(0, stored.StepCount);
        Assert.Contains("Burst [macro-1] Started", stored.Summary);
        Assert.Contains(service.Recorder.Snapshot().Events, e => e.Category == DiagnosticCategory.Macro && e.Severity == DiagnosticSeverity.Info);
    }

    [Fact]
    public void Dispose_UnsubscribesFromHostEvents()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var service = new DiagnosticsLabService(host, new LogHub(), CreateRecorder());
        var live = 0;
        service.Recorder.LiveEventPublished += (_, _) => live++;
        service.Dispose();
        service.Dispose();

        host.ApplyGameProfile(new GameProfile { Name = "Game A" });
        Assert.Equal(0, live);
    }
}

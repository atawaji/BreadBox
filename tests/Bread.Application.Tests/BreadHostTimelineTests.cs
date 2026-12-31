namespace Bread.Application.Tests;

using System.Diagnostics;
using System.Text.Json;
using Bread.Core.Analog;
using Bread.Core.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Input;

public class BreadHostTimelineTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static InputMapping KeyButton(string id, InputKey key, string semanticId, XboxButton button) =>
        new(
            id,
            KeyId(key),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = semanticId,
            },
            MappingDirection.KeyboardToGamepad);

    private static MappingProfile ProfileWith(string id, params InputMapping[] mappings)
    {
        var profile = new MappingProfile(
            id,
            id,
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        foreach (var mapping in mappings)
        {
            profile.AddOrUpdate(mapping);
        }

        return profile;
    }

    private static AnalogTrajectoryDefinition Trajectory(string id = "line", double duration = 1.0) => new()
    {
        Id = id,
        Name = "Timeline trajectory",
        Stick = AnalogStickId.Right,
        Waypoints = new List<TrajectoryWaypoint>
        {
            new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
            new() { TimeSeconds = duration / 2, X = 0.8, Y = 0.0 },
            new() { TimeSeconds = duration, X = 0.0, Y = 0.0 },
        },
    };

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static ManualTimer AnalogTimer(HostFixture fixture) =>
        Assert.Single(fixture.Time.ActiveTimers, timer => timer.Period == TimeSpan.FromMilliseconds(8));

    private static long Ms(double milliseconds) => (long)(milliseconds * Stopwatch.Frequency / 1000.0);

    [Fact]
    public void Host_Timeline_RecordsOnlyWhileExplicitlyStartedAndKeepsCapturedEvents()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];

        fixture.Monitor.RaiseInput(keyboard, InputKey.W, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, false);
        Assert.False(host.Timeline.IsRecording);
        Assert.Equal(0, host.Timeline.Count);

        host.StartTimelineRecording();
        Assert.True(host.Timeline.IsRecording);
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, false);
        Assert.Equal(2, host.Timeline.Count);

        host.StopTimelineRecording();
        Assert.False(host.Timeline.IsRecording);
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, true);
        Assert.Equal(2, host.Timeline.Count);

        host.ClearTimeline();
        Assert.Equal(0, host.Timeline.Count);
        Assert.False(host.Timeline.IsRecording);
    }

    [Fact]
    public void Host_Timeline_IgnoresZeroDeltaMouseMovement_ButStillObservesItForLiveUi()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var mouse = fixture.Monitor.MiceList[0];
        var observed = new List<(int X, int Y)>();
        host.MouseMovementObserved += (_, e) => observed.Add((e.DeltaX, e.DeltaY));
        host.StartTimelineRecording();

        fixture.Monitor.RaiseMouseMovement(mouse, 0, 0, fixture.Time.Timestamp + Ms(5));
        fixture.Monitor.RaiseMouseMovement(mouse, 9, -4, fixture.Time.Timestamp + Ms(10));
        fixture.Monitor.RaiseMouseMovement(mouse, 0, 0, fixture.Time.Timestamp + Ms(15));

        var snapshot = host.Timeline.GetSnapshot();
        var movement = Assert.Single(snapshot.Events, item => item.Category == TimelineCategory.MouseMovement);
        Assert.Contains("dx=9", movement.Detail);
        Assert.Contains("dy=-4", movement.Detail);
        Assert.DoesNotContain(snapshot.Events, item => item.Category == TimelineCategory.MouseMovement && item.Detail.Contains("dx=0 dy=0", StringComparison.Ordinal));
        Assert.Equal(new[] { (0, 0), (9, -4), (0, 0) }, observed);
    }

    [Fact]
    public void Host_Timeline_RecordsKeyboardMouseMappingAndControllerOutputTransitions()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var mouse = fixture.Monitor.MiceList[0];
        var profile = ProfileWith(
            "timeline-profile",
            KeyButton("w-south", InputKey.W, "Pad.FaceSouth", XboxButton.A));
        host.SaveMappingProfile(profile);
        host.AssignMappingProfileToSlot(1, "timeline-profile");
        host.StartEmulation();
        host.StartTimelineRecording();

        fixture.Monitor.RaiseInput(keyboard, InputKey.W, true);
        fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, true);
        fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, false);
        fixture.Monitor.RaiseMouseMovement(mouse, 12, -3, fixture.Time.Timestamp + Stopwatch.Frequency);
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, false);

        var snapshot = host.Timeline.GetSnapshot();
        var inputEvents = snapshot.Events.Where(item => item.Category == TimelineCategory.Input).ToList();
        Assert.Contains(inputEvents, item => item.Input == "W" && item.Detail == "Pressed");
        Assert.Contains(inputEvents, item => item.Input == "W" && item.Detail == "Released");
        Assert.Contains(inputEvents, item => item.Detail == "Pressed" && item.Device.StartsWith("Test Mouse", StringComparison.Ordinal));
        Assert.Contains(inputEvents, item => item.Detail == "Released" && item.Device.StartsWith("Test Mouse", StringComparison.Ordinal));

        var movement = Assert.Single(snapshot.Events, item => item.Category == TimelineCategory.MouseMovement);
        Assert.Contains("dx=12", movement.Detail);
        Assert.Contains("dy=-3", movement.Detail);

        var decisions = snapshot.Events.Where(item => item.Category == TimelineCategory.MappingDecision).ToList();
        Assert.NotEmpty(decisions);
        Assert.Contains(decisions, item => item.ProfileId == "timeline-profile" && item.VirtualControl.Contains("w-south"));
        Assert.All(decisions, item => Assert.Equal("timeline-profile", item.ProfileId));

        var outputs = snapshot.Events.Where(item => item.Category == TimelineCategory.ControllerOutput).ToList();
        Assert.Contains(outputs, item => item.VirtualControl == "Button.A" && item.Detail.Contains("pressed"));
        Assert.Contains(outputs, item => item.VirtualControl == "Button.A" && item.Detail.Contains("released"));
        Assert.All(outputs, item => Assert.Equal("timeline-profile", item.ProfileId));
    }

    [Fact]
    public void Host_Timeline_RecordsTrajectoryTransitionsAndRequestedVersusEmittedAnalog()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        host.StartEmulation();
        var timer = AnalogTimer(fixture);
        host.StartTimelineRecording();

        Assert.True(host.TryPlayTrajectory(Trajectory(), out var error), error);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(300));
        timer.Fire();
        fixture.Time.Advance(TimeSpan.FromMilliseconds(700));
        timer.Fire();

        var snapshot = host.Timeline.GetSnapshot();
        var transitions = snapshot.Events
            .Where(item => item.Category == TimelineCategory.TrajectoryTransition)
            .ToList();
        Assert.Contains(transitions, item => item.TransitionPhase == "Started");
        Assert.Contains(transitions, item => item.TransitionPhase == "Progress");
        Assert.Contains(transitions, item => item.TransitionPhase == "Completed");
        Assert.All(transitions, item => Assert.Equal("Trajectory 'line'", item.Device));

        var analog = snapshot.Events
            .Where(item => item.Category == TimelineCategory.AnalogPosition)
            .ToList();
        Assert.NotEmpty(analog);
        var activeSample = Assert.Single(analog, item =>
            item.TransitionPhase == "Active" && Math.Abs(item.RequestedX ?? 0) > 0.05);
        Assert.NotNull(activeSample.RequestedY);
        Assert.NotNull(activeSample.EmittedX);
        Assert.NotNull(activeSample.EmittedY);
        Assert.NotEqual(activeSample.RequestedX, activeSample.EmittedX);
        Assert.Contains("Requested", activeSample.Detail);
        Assert.Contains("emitted", activeSample.Detail);
        Assert.Contains(analog, item => item.TransitionPhase == "Released" && item.Detail == "Stick released");
    }

    [Fact]
    public void Host_Timeline_ExportRedactsDevicesByDefaultSupportsRawAndReportErrors()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        host.StartTimelineRecording();
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, false);
        host.StopTimelineRecording();

        var redactedPath = fixture.Temp.File("timeline-redacted.json");
        Assert.True(host.TryExportTimeline(redactedPath, filter: null, includeDeviceIdentifiers: false, out var error), error);
        var redacted = File.ReadAllText(redactedPath);
        Assert.DoesNotContain("Test Keyboard 1", redacted);
        using (var document = JsonDocument.Parse(redacted))
        {
            var root = document.RootElement;
            Assert.True(root.GetProperty("redactedDeviceIdentifiers").GetBoolean());
            Assert.Equal(2, root.GetProperty("eventCount").GetInt32());
            Assert.Equal("device-1", root.GetProperty("events")[0].GetProperty("device").GetString());
            Assert.Equal(0, root.GetProperty("events")[0].GetProperty("timeSeconds").GetDouble(), 6);
        }

        var filteredPath = fixture.Temp.File("timeline-filtered.json");
        Assert.True(host.TryExportTimeline(
            filteredPath,
            new TimelineFilter(Category: TimelineCategory.Input, Search: "released"),
            includeDeviceIdentifiers: false,
            out error), error);
        using (var document = JsonDocument.Parse(File.ReadAllText(filteredPath)))
        {
            Assert.Equal(1, document.RootElement.GetProperty("eventCount").GetInt32());
        }

        var rawPath = fixture.Temp.File("timeline-raw.json");
        Assert.True(host.TryExportTimeline(rawPath, new TimelineFilter(Category: TimelineCategory.Input), includeDeviceIdentifiers: true, out error), error);
        var raw = File.ReadAllText(rawPath);
        Assert.Contains("Test Keyboard 1", raw);
        using (var document = JsonDocument.Parse(raw))
        {
            Assert.False(document.RootElement.GetProperty("redactedDeviceIdentifiers").GetBoolean());
        }

        Assert.False(host.TryExportTimeline("  ", null, false, out var emptyError));
        Assert.Contains("path", emptyError, StringComparison.OrdinalIgnoreCase);
        Assert.False(host.TryExportTimeline(fixture.Temp.Path, null, false, out var pathError));
        Assert.StartsWith("The timeline could not be exported: ", pathError);
        Assert.False(File.Exists(fixture.Temp.Path + ".tmp"));
    }
}

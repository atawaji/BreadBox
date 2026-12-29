namespace Bread.Desktop.Tests;

using System.Diagnostics;
using System.Text.Json;
using Bread.Application;
using Bread.Application.Logging;
using Bread.Application.Tests;
using Bread.Core.Analog;
using Bread.Core.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;

public class TimelineViewModelTests
{
    private sealed class TestContext : IDisposable
    {
        public TestContext()
        {
            Fixture = new HostFixture();
            ViewModelTestHelpers.AddDefaultDevices(Fixture);
            Host = Fixture.CreateHost();
            Status = new StatusRecorder();
            Vm = new TimelineViewModel(Host, Status.Report);
            Keyboard = Fixture.Monitor.KeyboardsList[0];
            Mouse = Fixture.Monitor.MiceList[0];
        }

        public HostFixture Fixture { get; }

        public BreadHost Host { get; }

        public StatusRecorder Status { get; }

        public TimelineViewModel Vm { get; }

        public Keyboard Keyboard { get; }

        public Mouse Mouse { get; }

        public void Dispose()
        {
            Vm.Dispose();
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    [Fact]
    public void Constructor_StartsIdleWithRedactedExportDefaultAndCommandsWired()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        Assert.False(vm.IsRecording);
        Assert.Equal("Stopped", vm.RecordingStateText);
        Assert.Equal("IDLE", vm.RecordingBadgeText);
        Assert.False(vm.HasEvents);
        Assert.Empty(vm.Events);
        Assert.Equal(0, vm.VisibleEvents);
        Assert.Equal(0, vm.TotalRecorded);
        Assert.Contains("4096", vm.CapacityText);
        Assert.Equal("0.000 s", vm.DurationText);
        Assert.Equal("All categories", vm.SelectedCategory.Label);
        Assert.Null(vm.SelectedCategory.Value);
        Assert.Equal(7, vm.CategoryOptions.Count);
        Assert.False(vm.IncludeDeviceIdentifiers);
        Assert.Contains("Redacted", vm.ExportRedactionText);
        Assert.EndsWith("bread-timeline.json", vm.ExportPath, StringComparison.Ordinal);
        Assert.True(vm.StartCommand.CanExecute(null));
        Assert.False(vm.StopCommand.CanExecute(null));
        Assert.True(vm.ClearCommand.CanExecute(null));
        Assert.True(vm.ExportCommand.CanExecute(null));
        Assert.Contains("Select an event", vm.SelectedEventDetail);
        Assert.Equal("Timeline idle. Start recording to capture events.", vm.StatusMessage);
    }

    [Fact]
    public void StartCaptureStopAndClear_UpdateRowsStatsAndHostRecordingState()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.StartCommand.Execute(null);
        Assert.True(context.Host.Timeline.IsRecording);
        Assert.True(vm.IsRecording);
        Assert.Equal("REC", vm.RecordingBadgeText);
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.True(vm.StopCommand.CanExecute(null));

        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.W, true);
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.W, false);
        vm.RefreshNow();
        Assert.True(vm.HasEvents);
        Assert.Equal(2, vm.Events.Count);
        Assert.Equal(2, vm.VisibleEvents);
        Assert.Equal(2, vm.TotalRecorded);
        Assert.Contains("W", vm.Events[0].Input);
        Assert.Equal("Pressed", vm.Events[0].Detail);
        Assert.Equal("Released", vm.Events[1].Detail);
        Assert.Contains("2 shown", vm.StatsText);
        Assert.Contains("dropped 0", vm.StatsText);
        Assert.Equal(0, vm.Events[0].Sequence);
        Assert.True(vm.Events[0].TimeSeconds >= 0);

        vm.StopCommand.Execute(null);
        Assert.False(context.Host.Timeline.IsRecording);
        Assert.False(vm.IsRecording);
        Assert.True(vm.StartCommand.CanExecute(null));
        Assert.Equal(2, vm.Events.Count);
        Assert.Contains("Stopped timeline recording. 2 event(s) captured", vm.StatusMessage);
        Assert.Contains("2 event(s) captured", context.Status.Last.Message);

        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.W, true);
        vm.RefreshNow();
        Assert.Equal(2, vm.Events.Count);

        vm.ClearCommand.Execute(null);
        Assert.False(vm.HasEvents);
        Assert.Empty(vm.Events);
        Assert.Equal(0, vm.TotalRecorded);
        Assert.Equal("Cleared all captured timeline events.", vm.StatusMessage);
        Assert.False(context.Host.Timeline.IsRecording);
    }

    [Fact]
    public void Filters_ApplyAllDimensionsImmediatelyAndBuildHostFilter()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        context.Host.StartTimelineRecording();
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.W, true);
        context.Fixture.Monitor.RaiseInput(context.Mouse, InputKey.MouseLeftButton, true);
        context.Fixture.Monitor.RaiseMouseMovement(context.Mouse, 12, -3, context.Fixture.Time.Timestamp + Stopwatch.Frequency);
        vm.RefreshNow();
        Assert.True(vm.Events.Count >= 3);
        var total = vm.Events.Count;

        vm.SelectedCategory = vm.CategoryOptions.Single(option => option.Value == TimelineCategory.MouseMovement);
        Assert.Single(vm.Events);
        Assert.Equal(TimelineCategory.MouseMovement, vm.Events[0].Source.Category);
        Assert.Contains("dx=12", vm.Events[0].Detail);
        Assert.Contains("dy=-3", vm.Events[0].Detail);
        Assert.Equal(TimelineCategory.MouseMovement, vm.BuildFilter().Category);

        vm.SelectedCategory = vm.CategoryOptions[0];
        vm.SearchText = "no-such-text-anywhere";
        Assert.Empty(vm.Events);
        Assert.False(vm.HasEvents);
        Assert.Equal("no-such-text-anywhere", vm.BuildFilter().Search);
        vm.SearchText = string.Empty;
        Assert.Equal(total, vm.Events.Count);

        vm.DeviceFilter = "Test Keyboard 1";
        Assert.NotEmpty(vm.Events);
        Assert.All(vm.Events, row => Assert.Contains("Test Keyboard 1", row.Device));
        Assert.Equal("Test Keyboard 1", vm.BuildFilter().Device);

        vm.DeviceFilter = string.Empty;
        vm.InputFilter = "Mouse.Left";
        var mouseButton = Assert.Single(vm.Events);
        Assert.Equal("Mouse.Left", mouseButton.Input);
        Assert.Contains("Test Mouse", mouseButton.Device);
        Assert.Equal("Mouse.Left", vm.BuildFilter().Input);

        vm.InputFilter = "   ";
        vm.VirtualControlFilter = "button";
        Assert.Empty(vm.Events);
        vm.VirtualControlFilter = string.Empty;
        vm.ProfileFilter = "missing-profile";
        Assert.Empty(vm.Events);
        Assert.Equal("missing-profile", vm.BuildFilter().Profile);
    }

    [Fact]
    public void MappingAnalogTrajectoryAndSelectionDetail_AreVisibleInGrid()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var profile = new MappingProfile("timeline-profile", "timeline-profile", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "w-south",
            new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.W, "Key.W"),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "A") { SemanticId = "Pad.FaceSouth" },
            MappingDirection.KeyboardToGamepad));
        context.Host.SaveMappingProfile(profile);
        context.Host.AssignMappingProfileToSlot(1, "timeline-profile");
        context.Host.StartEmulation();
        var timer = Assert.Single(context.Fixture.Time.ActiveTimers, timer => timer.Period == TimeSpan.FromMilliseconds(8));
        context.Host.StartTimelineRecording();

        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.W, true);
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.W, false);
        var trajectory = new AnalogTrajectoryDefinition
        {
            Id = "line",
            Name = "Timeline line",
            Stick = AnalogStickId.Right,
            Waypoints = new List<TrajectoryWaypoint>
            {
                new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
                new() { TimeSeconds = 0.5, X = 0.8, Y = 0.0 },
                new() { TimeSeconds = 1.0, X = 0.0, Y = 0.0 },
            },
        };
        // InputEventArgs timestamps come from the real Stopwatch, so move the fake clock past
        // them before starting playback or the trajectory would be anchored in the future.
        context.Fixture.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(context.Host.TryPlayTrajectory(trajectory, out var error), error);
        context.Fixture.Time.Advance(TimeSpan.FromMilliseconds(300));
        timer.Fire();
        vm.RefreshNow();

        Assert.Contains(vm.Events, row => row.CategoryText == "MappingDecision" && row.ProfileId == "timeline-profile");
        Assert.Contains(vm.Events, row => row.CategoryText == "ControllerOutput" && row.VirtualControl == "Button.A" && row.Detail.Contains("pressed"));
        Assert.Contains(vm.Events, row => row.CategoryText == "ControllerOutput" && row.VirtualControl == "Button.A" && row.Detail.Contains("released"));
        Assert.Contains(vm.Events, row => row.CategoryText == "AnalogPosition" && row.HasAnalogComparison && row.AnalogComparisonText.Contains("requested") && row.AnalogComparisonText.Contains("emitted"));
        Assert.Contains(vm.Events, row => row.CategoryText == "TrajectoryTransition" && row.Phase == "Started");
        Assert.Contains(vm.Events, row => row.CategoryText == "TrajectoryTransition" && row.Phase == "Progress");

        vm.ProfileFilter = "timeline-profile";
        Assert.NotEmpty(vm.Events);
        Assert.All(vm.Events, row => Assert.Equal("timeline-profile", row.ProfileId));
        Assert.Contains(vm.Events, row => row.CategoryText == "MappingDecision");
        vm.ProfileFilter = string.Empty;
        vm.RefreshNow(force: true);

        vm.SelectedCategory = vm.CategoryOptions.Single(option => option.Value == TimelineCategory.AnalogPosition);
        vm.RefreshNow();
        var analogRow = vm.Events.First(row => row.HasAnalogComparison && Math.Abs(row.Source.RequestedX ?? 0) > 0.05);
        vm.SelectedEvent = analogRow;
        Assert.True(vm.HasSelectedEvent);
        Assert.Contains("phase Active", vm.SelectedEventDetail);
        Assert.Contains("Virtual control: Right stick", vm.SelectedEventDetail);
        Assert.Contains("requested", vm.SelectedEventDetail);
        Assert.Contains("emitted", vm.SelectedEventDetail);
        Assert.Contains("Analog:", vm.SelectedEventDetail);

        vm.SelectedEvent = null;
        Assert.False(vm.HasSelectedEvent);
    }

    [Fact]
    public void Export_RedactsByDefaultSupportsExplicitRawAndReportsErrors()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        context.Host.StartTimelineRecording();
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.A, true);
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.A, false);
        context.Host.StopTimelineRecording();
        vm.RefreshNow();

        var redactedPath = context.Fixture.Temp.File("view-redacted.json");
        vm.ExportPath = redactedPath;
        vm.ExportCommand.Execute(null);
        Assert.True(File.Exists(redactedPath));
        var redacted = File.ReadAllText(redactedPath);
        Assert.DoesNotContain("Test Keyboard 1", redacted);
        using (var document = JsonDocument.Parse(redacted))
        {
            Assert.True(document.RootElement.GetProperty("redactedDeviceIdentifiers").GetBoolean());
            Assert.Equal(2, document.RootElement.GetProperty("eventCount").GetInt32());
            Assert.Equal("device-1", document.RootElement.GetProperty("events")[0].GetProperty("device").GetString());
        }

        Assert.Contains("Exported 2 timeline event(s)", vm.StatusMessage);
        Assert.Contains("device identifiers redacted", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.Equal(vm.StatusMessage, context.Status.Last.Message);

        vm.SelectedCategory = vm.CategoryOptions.Single(option => option.Value == TimelineCategory.Input);
        vm.SearchText = "released";
        var filteredPath = context.Fixture.Temp.File("view-filtered.json");
        vm.ExportPath = filteredPath;
        vm.ExportCommand.Execute(null);
        using (var document = JsonDocument.Parse(File.ReadAllText(filteredPath)))
        {
            Assert.Equal(1, document.RootElement.GetProperty("eventCount").GetInt32());
        }

        vm.SearchText = string.Empty;
        vm.IncludeDeviceIdentifiers = true;
        Assert.Contains("Raw export", vm.ExportRedactionText);
        var rawPath = context.Fixture.Temp.File("view-raw.json");
        vm.ExportPath = rawPath;
        vm.ExportCommand.Execute(null);
        Assert.Contains("Test Keyboard 1", File.ReadAllText(rawPath));
        Assert.Contains("raw device identifiers", vm.StatusMessage);
        Assert.False(vm.IsStatusError);

        vm.ExportPath = "   ";
        vm.ExportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("path", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(context.Status.Last.IsError);

        vm.ExportPath = context.Fixture.Temp.Path;
        vm.ExportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.StartsWith("The timeline could not be exported: ", vm.StatusMessage);
    }

    [Fact]
    public void Dispose_DisablesCommandsAndRefreshIsSafe()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.Dispose();
        vm.Dispose();
        Assert.False(vm.StartCommand.CanExecute(null));
        Assert.False(vm.ClearCommand.CanExecute(null));
        Assert.False(vm.ExportCommand.CanExecute(null));
        vm.RefreshNow();
    }

    [Fact]
    public void MainViewModel_OwnsAndDisposesTimelineViewModel()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 20);
        using var main = new MainViewModel(host, logHub);
        var timeline = main.Timeline;
        Assert.NotNull(timeline);
        timeline.StartCommand.Execute(null);
        Assert.True(host.Timeline.IsRecording);
        main.Dispose();
        Assert.False(timeline.StartCommand.CanExecute(null));
    }
}

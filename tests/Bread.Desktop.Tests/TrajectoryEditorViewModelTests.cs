namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Desktop.ViewModels;

public class TrajectoryEditorViewModelTests
{
    private sealed class TestContext : IDisposable
    {
        public TestContext(Func<string, bool>? confirmDiscard = null)
        {
            Fixture = new HostFixture();
            ViewModelTestHelpers.AddDefaultDevices(Fixture);
            Host = Fixture.CreateHost();
            Status = new StatusRecorder();
            Confirm = confirmDiscard ?? (_ => true);
            Vm = new TrajectoryEditorViewModel(Host, Status.Report, prompt =>
            {
                Prompts.Add(prompt);
                return Confirm(prompt);
            });
        }

        public HostFixture Fixture { get; }

        public BreadHost Host { get; }

        public StatusRecorder Status { get; }

        public Func<string, bool> Confirm { get; set; }

        public List<string> Prompts { get; } = new();

        public TrajectoryEditorViewModel Vm { get; }

        public void Dispose()
        {
            Vm.Dispose();
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    private static AnalogTrajectoryDefinition Basic(
        string id = "traj-a",
        string name = "Saved A",
        InputKey activation = InputKey.F5,
        bool loop = false) => new()
        {
            Id = id,
            Name = name,
            Stick = AnalogStickId.Right,
            Loop = loop,
            ActivationKey = activation,
            Waypoints = new List<TrajectoryWaypoint>
            {
                new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
                new() { TimeSeconds = 0.25, X = 0.5, Y = 0.25 },
                new() { TimeSeconds = 0.5, X = 0.0, Y = 0.0 },
            },
        };

    [Fact]
    public void Constructor_EmptyLibrary_StartsWithCleanValidDefaultDraft()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        Assert.Empty(vm.SavedTrajectories);
        Assert.Null(vm.SelectedSaved);
        Assert.Equal("No saved trajectories yet.", vm.LibraryStatusText);
        Assert.Equal("New trajectory", vm.DraftName);
        Assert.False(string.IsNullOrWhiteSpace(vm.DraftId));
        Assert.Equal(3, vm.Waypoints.Count);
        Assert.True(vm.IsDraftValid);
        Assert.Equal("Trajectory is valid.", vm.ValidationSummary);
        Assert.Empty(vm.ValidationErrors);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("Ready.", vm.StatusMessage);
        Assert.False(vm.HasActivePlayback);
        Assert.Equal("No trajectory playing.", vm.ActivePlaybackText);
        Assert.Equal(5, vm.Templates.Count);
        Assert.Contains(vm.ActivationKeyOptions, option => option.Value == InputKey.None && option.Label.Contains("manual", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(vm.OptionalKeyOptions, option => option.Value == InputKey.None);
        Assert.NotEmpty(vm.PreviewPathPoints);
        Assert.False(vm.IsPreviewRunning);
        Assert.True(vm.NewCommand.CanExecute(null));
        Assert.True(vm.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public void Constructor_LoadsFirstSavedTrajectoryCleanAndListsLibrary()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        var host = fixture.CreateHost();
        host.TrySaveTrajectory(Basic("traj-a", "Saved A"), out _);
        host.TrySaveTrajectory(Basic("traj-b", "Saved B", InputKey.F6, loop: true), out _);
        using var vm = new TrajectoryEditorViewModel(host, new StatusRecorder().Report);
        try
        {
            Assert.Equal(2, vm.SavedTrajectories.Count);
            Assert.Equal("2 saved trajectories", vm.LibraryStatusText);
            Assert.NotNull(vm.SelectedSaved);
            Assert.Equal("traj-a", vm.SelectedSaved!.DefinitionId);
            Assert.Equal("Saved A", vm.DraftName);
            Assert.Equal("traj-a", vm.DraftId);
            Assert.Equal(InputKey.F5, vm.SelectedActivationKey);
            Assert.False(vm.Loop);
            Assert.False(vm.HasUnsavedChanges);
            Assert.True(vm.IsDraftValid);
            Assert.Contains("Saved A", vm.StatusMessage);
        }
        finally
        {
            vm.Dispose();
            host.Dispose();
            fixture.Dispose();
        }
    }

    [Fact]
    public void Template_New_And_Duplicate_CreateDirtyDrafts()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        var template = vm.Templates.Single(option => option.Name.Contains("Circle", StringComparison.OrdinalIgnoreCase));
        vm.ApplyTemplateCommand.Execute(template);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Equal(template.Name, vm.DraftName);
        Assert.True(vm.Loop);
        Assert.True(vm.Waypoints.Count >= 4);
        Assert.True(vm.IsDraftValid);
        Assert.True(vm.SelectedActivationKey == InputKey.None);
        Assert.Contains("template", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        var templateId = vm.DraftId;
        vm.DuplicateCommand.Execute(null);
        Assert.True(vm.HasUnsavedChanges);
        Assert.NotEqual(templateId, vm.DraftId);
        Assert.EndsWith(" copy", vm.DraftName, StringComparison.Ordinal);
        Assert.Equal(template.Name, vm.DraftName[..^" copy".Length]);
        Assert.Contains("Duplicated", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        vm.DraftName = "Long name for duplication";
        vm.DuplicateCommand.Execute(null);
        Assert.EndsWith(" copy", vm.DraftName, StringComparison.Ordinal);

        vm.NewCommand.Execute(null);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Equal("New trajectory", vm.DraftName);
        Assert.Equal(3, vm.Waypoints.Count);
        Assert.Equal(AnalogStickId.Right, vm.SelectedStick);
        Assert.Equal(TrajectoryTriggerMode.Press, vm.SelectedTriggerMode);
        Assert.Contains("New unsaved", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_ValidatesPersistsAndReloadsClean()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.DraftName = "My path";
        vm.SelectedStick = AnalogStickId.Left;
        vm.SelectedDirection = TrajectoryPlaybackDirection.PingPong;
        vm.SelectedTriggerMode = TrajectoryTriggerMode.Hold;
        vm.SelectedActivationKey = InputKey.F7;
        vm.SelectedInterruptKey = InputKey.F8;
        vm.SelectedCancelKey = InputKey.F9;
        vm.ProfileBindingText = "profile-x";
        vm.Loop = true;
        vm.Waypoints[1].X = 0.75;
        Assert.True(vm.HasUnsavedChanges);

        vm.SaveCommand.Execute(null);

        var saved = Assert.Single(context.Host.Trajectories);
        Assert.Equal("My path", saved.Name);
        Assert.Equal(AnalogStickId.Left, saved.Stick);
        Assert.Equal(TrajectoryPlaybackDirection.PingPong, saved.Direction);
        Assert.Equal(TrajectoryTriggerMode.Hold, saved.TriggerMode);
        Assert.Equal(InputKey.F7, saved.ActivationKey);
        Assert.Equal(InputKey.F8, saved.InterruptKey);
        Assert.Equal(InputKey.F9, saved.CancelKey);
        Assert.Equal("profile-x", saved.ProfileId);
        Assert.True(saved.Loop);
        Assert.Equal(0.75, saved.Waypoints[1].X, 9);
        Assert.True(File.Exists(context.Fixture.Options.TrajectoriesFilePath));

        Assert.False(vm.HasUnsavedChanges);
        Assert.True(vm.IsDraftValid);
        var item = Assert.Single(vm.SavedTrajectories);
        Assert.Equal("My path", item.Name);
        Assert.Same(item, vm.SelectedSaved);
        Assert.Equal("1 saved trajectory", vm.LibraryStatusText);
        Assert.Contains("Saved trajectory 'My path'", vm.StatusMessage);
        Assert.False(vm.StatusMessage.Contains("Cannot save", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Left stick", item.Summary);
        Assert.Contains("PingPong", item.Summary);

        // Saving again replaces the same id instead of duplicating it.
        vm.DraftName = "My path v2";
        vm.SaveCommand.Execute(null);
        Assert.Single(context.Host.Trajectories);
        Assert.Equal("My path v2", context.Host.Trajectories[0].Name);
        Assert.Single(vm.SavedTrajectories);
    }

    [Fact]
    public void ValidationErrors_BlockSaveAndTestAndAreClearedOnFix()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        context.Host.StartEmulation();

        vm.Waypoints[1].X = 2.0;
        Assert.True(vm.HasUnsavedChanges);
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("outside stick range", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("validation issue", vm.ValidationSummary, StringComparison.OrdinalIgnoreCase);

        vm.SaveCommand.Execute(null);
        Assert.Empty(context.Host.Trajectories);
        Assert.Empty(vm.SavedTrajectories);
        Assert.True(vm.IsStatusError);
        Assert.StartsWith("Cannot save:", vm.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("validation issue", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(context.Status.Last.IsError);

        vm.TestCommand.Execute(null);
        Assert.Empty(context.Host.ActiveTrajectories);
        Assert.False(vm.IsPreviewRunning);
        Assert.StartsWith("Cannot play:", vm.StatusMessage, StringComparison.Ordinal);
        Assert.True(context.Status.Last.IsError);

        vm.Waypoints[1].X = 0.6;
        Assert.True(vm.IsDraftValid);
        Assert.Empty(vm.ValidationErrors);
        Assert.Equal("Trajectory is valid.", vm.ValidationSummary);
    }

    [Fact]
    public void WaypointRows_AddRemoveAndTransformsUpdateDraftAndPreview()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.Waypoints[1].X = 0.5;

        vm.AddWaypointCommand.Execute(null);
        Assert.Equal(4, vm.Waypoints.Count);
        Assert.Equal(0.75, vm.Waypoints[3].TimeSeconds, 9);
        Assert.Equal(vm.Waypoints[2].X, vm.Waypoints[3].X, 9);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Equal(new[] { 0, 1, 2, 3 }, vm.Waypoints.Select(row => row.Index));
        Assert.Equal("Waypoint 4", vm.Waypoints[3].Header);

        var remove = vm.Waypoints[3];
        vm.RemoveWaypointCommand.Execute(remove);
        Assert.Equal(3, vm.Waypoints.Count);
        Assert.Equal(new[] { 0, 1, 2 }, vm.Waypoints.Select(row => row.Index));
        Assert.DoesNotContain(remove, vm.Waypoints);

        vm.ScaleX = 0.5;
        vm.ScaleY = 0.5;
        vm.ApplyScaleCommand.Execute(null);
        Assert.Equal(0.25, vm.Waypoints[1].X, 9);
        Assert.Equal(0.3, vm.Waypoints[1].Y, 9);
        Assert.Contains("Scaled", vm.StatusMessage);

        vm.RotationDegrees = 90;
        vm.ApplyRotationCommand.Execute(null);
        Assert.Equal(-0.3, vm.Waypoints[1].X, 9);
        Assert.Equal(0.25, vm.Waypoints[1].Y, 9);
        Assert.Contains("Rotated", vm.StatusMessage);

        vm.MirrorXCommand.Execute(null);
        Assert.Equal(0.3, vm.Waypoints[1].X, 9);
        Assert.Equal(0.25, vm.Waypoints[1].Y, 9);
        Assert.Contains("Mirrored", vm.StatusMessage);
        vm.MirrorYCommand.Execute(null);
        Assert.Equal(0.3, vm.Waypoints[1].X, 9);
        Assert.Equal(-0.25, vm.Waypoints[1].Y, 9);

        vm.TargetDurationSeconds = 2.0;
        vm.SetDurationCommand.Execute(null);
        Assert.Equal(2.0, vm.Waypoints[^1].TimeSeconds, 9);
        Assert.Equal(1.0, vm.Waypoints[1].TimeSeconds, 9);
        Assert.Equal(2.0, vm.TargetDurationSeconds, 9);
        Assert.Contains("duration", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        Assert.True(vm.IsDraftValid);
        Assert.NotEmpty(vm.PreviewPathPoints);
        Assert.True(vm.HasUnsavedChanges);
    }

    [Fact]
    public void PreviewAndTest_RequireEmulationThenAnimateThumbAndCancel()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.TestCommand.Execute(null);
        Assert.False(vm.IsPreviewRunning);
        Assert.True(vm.IsStatusError);
        Assert.Equal("Start emulation before playing a trajectory.", vm.StatusMessage);
        Assert.Empty(context.Host.ActiveTrajectories);

        context.Host.StartEmulation();
        vm.TestCommand.Execute(null);
        Assert.False(vm.IsStatusError);
        Assert.True(vm.IsPreviewRunning);
        Assert.Single(context.Host.ActiveTrajectories);
        Assert.True(vm.HasActivePlayback);
        Assert.Contains("New trajectory", vm.ActivePlaybackText);
        Assert.Contains("Right stick", vm.ActivePlaybackText);
        Assert.Equal(0.0, vm.PreviewElapsedSeconds, 9);
        var startLeft = vm.PreviewThumbX;
        var startTop = vm.PreviewThumbY;
        Assert.Equal(93.0, startLeft, 9);
        Assert.Equal(93.0, startTop, 9);

        vm.AdvancePreview(TimeSpan.FromMilliseconds(250));
        Assert.Equal(0.25, vm.PreviewElapsedSeconds, 9);
        Assert.True(vm.PreviewY > 0);
        Assert.NotEqual(startTop, vm.PreviewThumbY);
        Assert.Contains("t 0.25", vm.PreviewPositionText);

        vm.AdvancePreview(TimeSpan.FromMilliseconds(500));
        Assert.False(vm.IsPreviewRunning);
        Assert.Equal(0.5, vm.PreviewElapsedSeconds, 9);
        Assert.Contains("idle", vm.PreviewStatusText, StringComparison.OrdinalIgnoreCase);

        // Preview no longer advances once complete.
        vm.AdvancePreview(TimeSpan.FromMilliseconds(100));
        Assert.Equal(0.5, vm.PreviewElapsedSeconds, 9);

        vm.CancelCommand.Execute(null);
        Assert.Empty(context.Host.ActiveTrajectories);
        Assert.False(vm.HasActivePlayback);
        Assert.False(vm.IsPreviewRunning);
        Assert.Equal("Cancelled active trajectory playback.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);

        vm.CancelCommand.Execute(null);
        Assert.Equal("No active trajectory playback to cancel.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
    }

    [Fact]
    public void Preview_LoopWrapsElapsedAndEditingStopsLocalPreview()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        context.Host.StartEmulation();
        vm.Loop = true;
        vm.SaveCommand.Execute(null);
        vm.TestCommand.Execute(null);
        Assert.True(vm.IsPreviewRunning);
        Assert.Contains("loop", vm.PreviewStatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0.5, vm.PreviewDurationSeconds, 9);

        vm.AdvancePreview(TimeSpan.FromMilliseconds(650));
        Assert.True(vm.IsPreviewRunning);
        Assert.Equal(0.15, vm.PreviewElapsedSeconds, 9);

        vm.DraftName = "Edited while playing";
        Assert.False(vm.IsPreviewRunning);
        Assert.True(vm.HasUnsavedChanges);
        // Host playback keeps running until explicitly cancelled.
        Assert.Single(context.Host.ActiveTrajectories);
    }

    [Fact]
    public void SelectionAndReplaceCommands_HonorDiscardPrompt()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        var host = fixture.CreateHost();
        host.TrySaveTrajectory(Basic("traj-a", "Saved A"), out _);
        host.TrySaveTrajectory(Basic("traj-b", "Saved B", InputKey.F6), out _);
        var prompts = new List<string>();
        var confirm = false;
        var status = new StatusRecorder();
        using var vm = new TrajectoryEditorViewModel(host, status.Report, prompt =>
        {
            prompts.Add(prompt);
            return confirm;
        });
        try
        {
            var itemA = vm.SavedTrajectories[0];
            var itemB = vm.SavedTrajectories[1];
            vm.DraftName = "Unsaved edit";
            Assert.True(vm.HasUnsavedChanges);

            vm.SelectedSaved = itemB;
            Assert.Single(prompts);
            Assert.Same(itemA, vm.SelectedSaved);
            Assert.Equal("Unsaved edit", vm.DraftName);
            Assert.True(vm.HasUnsavedChanges);

            confirm = true;
            vm.SelectedSaved = itemB;
            Assert.Equal(2, prompts.Count);
            Assert.Same(itemB, vm.SelectedSaved);
            Assert.Equal("Saved B", vm.DraftName);
            Assert.Equal(InputKey.F6, vm.SelectedActivationKey);
            Assert.False(vm.HasUnsavedChanges);
            Assert.Equal("Editing saved trajectory 'Saved B'.", vm.StatusMessage);

            // New / template / duplicate are blocked when the prompt is declined.
            vm.DraftName = "Dirty again";
            confirm = false;
            vm.NewCommand.Execute(null);
            Assert.Equal("Dirty again", vm.DraftName);
            vm.ApplyTemplateCommand.Execute(vm.Templates[0]);
            Assert.Equal("Dirty again", vm.DraftName);
            vm.DuplicateCommand.Execute(null);
            Assert.Equal("Dirty again", vm.DraftName);
            Assert.Equal(5, prompts.Count);

            confirm = true;
            vm.NewCommand.Execute(null);
            Assert.Equal("New trajectory", vm.DraftName);
            Assert.True(vm.HasUnsavedChanges);
            Assert.NotEqual("traj-a", vm.DraftId);
            Assert.NotEqual("traj-b", vm.DraftId);
            Assert.Null(vm.SelectedSaved);
        }
        finally
        {
            vm.Dispose();
            host.Dispose();
            fixture.Dispose();
        }
    }

    [Fact]
    public void Delete_RemovesSelectedSavedAndLoadsNextOrDefault()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.DraftName = "Delete me";
        vm.SaveCommand.Execute(null);
        var savedAId = vm.DraftId;
        vm.NewCommand.Execute(null);
        vm.DraftName = "Keep me";
        vm.SaveCommand.Execute(null);
        var savedBId = vm.DraftId;
        Assert.Equal(2, vm.SavedTrajectories.Count);

        // Select the first saved entry and delete it.
        vm.SelectedSaved = vm.SavedTrajectories.Single(item => item.DefinitionId == savedAId);
        Assert.Equal("Delete me", vm.DraftName);
        vm.DeleteCommand.Execute(null);

        var remaining = Assert.Single(vm.SavedTrajectories);
        Assert.Equal(savedBId, remaining.DefinitionId);
        Assert.Equal(remaining, vm.SelectedSaved);
        Assert.Equal("Keep me", vm.DraftName);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("1 saved trajectory", vm.LibraryStatusText);
        Assert.Contains("Deleted trajectory 'Delete me'", vm.StatusMessage);
        Assert.Single(context.Host.Trajectories);

        vm.DeleteCommand.Execute(null);
        Assert.Empty(vm.SavedTrajectories);
        Assert.Empty(context.Host.Trajectories);
        Assert.Null(vm.SelectedSaved);
        Assert.Equal("New trajectory", vm.DraftName);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("No saved trajectories yet.", vm.LibraryStatusText);

        // Deleting an unsaved draft reports an error instead of persisting.
        vm.DeleteCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("not been saved", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HostEvents_RefreshLibraryAndActivePlaybackState()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        Assert.True(context.Host.TrySaveTrajectory(Basic("direct", "Direct save"), out _));
        Assert.Single(vm.SavedTrajectories);
        Assert.Equal("Direct save", vm.SavedTrajectories[0].Name);
        Assert.Equal("1 saved trajectory", vm.LibraryStatusText);

        context.Host.StartEmulation();
        Assert.True(context.Host.TryPlayTrajectory(Basic("direct", "Direct save", loop: true), out _));
        Assert.True(vm.HasActivePlayback);
        Assert.Contains("Direct save", vm.ActivePlaybackText);
        Assert.Contains("Press", vm.ActivePlaybackText);

        context.Host.CancelActiveTrajectory();
        Assert.False(vm.HasActivePlayback);
        Assert.Equal("No trajectory playing.", vm.ActivePlaybackText);

        context.Host.StopEmulation();
        Assert.False(vm.IsPreviewRunning);
    }

    [Fact]
    public void MainViewModel_OwnsAndDisposesTrajectoryEditor()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        var host = fixture.CreateHost();
        try
        {
            using var main = new MainViewModel(host, new Bread.Application.Logging.LogHub(capacity: 50));
            Assert.NotNull(main.Trajectories);
            Assert.Empty(main.Trajectories.SavedTrajectories);
        }
        finally
        {
            host.Dispose();
            fixture.Dispose();
        }
    }
}

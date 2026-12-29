namespace Bread.Application.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;

public class BreadHostTrajectoryTests
{
    private static AnalogTrajectoryDefinition Basic(
        string id = "traj-a",
        string name = "Trajectory A",
        AnalogStickId stick = AnalogStickId.Right,
        InputKey activation = InputKey.None,
        TrajectoryTriggerMode mode = TrajectoryTriggerMode.Press,
        bool loop = false,
        double duration = 1.0,
        string? profileId = null,
        InputKey interrupt = InputKey.None,
        InputKey cancel = InputKey.None) => new()
        {
            Id = id,
            Name = name,
            Stick = stick,
            Loop = loop,
            ProfileId = profileId,
            ActivationKey = activation,
            TriggerMode = mode,
            InterruptKey = interrupt,
            CancelKey = cancel,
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

    [Fact]
    public void Host_TryPlayTrajectory_RequiresEmulationAndValidDefinition()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var definition = Basic();
            Assert.False(host.TryPlayTrajectory(definition, out var error));
            Assert.Equal("Start emulation before playing a trajectory.", error);
            Assert.Empty(host.ActiveTrajectories);

            host.StartEmulation();
            var invalid = Basic();
            invalid.Name = " ";
            Assert.False(host.TryPlayTrajectory(invalid, out error));
            Assert.Contains("name", error, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(host.ActiveTrajectories);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_ManualTrajectoryDrivesStickAndCompletionReleasesOutput()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
            var timer = AnalogTimer(fixture);
            var events = new List<TrajectoryPlaybackChangedEventArgs>();
            host.TrajectoryPlaybackChanged += (_, e) => events.Add(e);

            Assert.True(host.TryPlayTrajectory(Basic(duration: 1.0), out var error), error);
            var active = Assert.Single(host.ActiveTrajectories);
            Assert.Equal("traj-a", active.DefinitionId);
            Assert.Equal(AnalogStickId.Right, active.Stick);
            Assert.Equal(TrajectoryTriggerMode.Press, active.TriggerMode);
            Assert.Single(events);
            Assert.Equal(TrajectoryPlaybackEventKind.Started, events[0].Events[0].Kind);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));

            fixture.Time.Advance(TimeSpan.FromMilliseconds(500));
            timer.Fire();
            var rx = gamepad.GetAxisState((uint)XboxAxis.Rx);
            Assert.True(rx > 0, $"Expected right stick X to move with the trajectory, got {rx}");
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.Single(host.ActiveTrajectories);

            fixture.Time.Advance(TimeSpan.FromMilliseconds(600));
            timer.Fire();
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
            Assert.False(host.AnalogRuntime.LastFrame.Motion.RightStick.Active);
            var completed = Assert.Single(events[^1].Events);
            Assert.Equal(TrajectoryStopReason.Completed, completed.Reason);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_ActivationKeyPressStartsLegacyStickAndProfileFilteredDefinitions()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profileId = host.ActiveMappingProfile.ProfileId;
            Assert.True(host.TrySaveTrajectory(Basic(id: "other", profileId: "some-other-profile", activation: InputKey.F5, loop: true), out _));
            Assert.True(host.TrySaveTrajectory(Basic(id: "bound", profileId: profileId, activation: InputKey.F5, loop: true), out _));
            Assert.True(host.TrySaveTrajectory(Basic(id: "universal", stick: AnalogStickId.Left, activation: InputKey.F6, loop: true), out _));

            // No key activity runs while emulation is stopped.
            host.StartEmulation();
            var keyboard = fixture.Monitor.KeyboardsList[0];
            var timer = AnalogTimer(fixture);
            var events = new List<TrajectoryPlaybackChangedEventArgs>();
            host.TrajectoryPlaybackChanged += (_, e) => events.Add(e);

            fixture.Monitor.RaiseInput(keyboard, InputKey.F5, true);
            var active = Assert.Single(host.ActiveTrajectories);
            Assert.Equal("bound", active.DefinitionId);

            fixture.Time.Advance(TimeSpan.FromMilliseconds(100));
            timer.Fire();
            Assert.Equal("bound", Assert.Single(host.ActiveTrajectories).DefinitionId);

            fixture.Monitor.RaiseInput(keyboard, InputKey.F5, false);
            Assert.Single(host.ActiveTrajectories);

            fixture.Monitor.RaiseInput(keyboard, InputKey.F6, true);
            Assert.Equal(2, host.ActiveTrajectories.Count);
            Assert.Contains(host.ActiveTrajectories, state => state.DefinitionId == "universal");
            Assert.All(events, e => Assert.NotEmpty(e.Events));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_HoldToggleInterruptAndCancelKeysStopPlaybackWithReasons()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            Assert.True(host.TrySaveTrajectory(Basic(
                id: "hold",
                stick: AnalogStickId.Left,
                activation: InputKey.F5,
                mode: TrajectoryTriggerMode.Hold,
                loop: true,
                interrupt: InputKey.F6,
                cancel: InputKey.F7), out _));
            Assert.True(host.TrySaveTrajectory(Basic(
                id: "toggle",
                stick: AnalogStickId.Right,
                activation: InputKey.F8,
                mode: TrajectoryTriggerMode.Toggle,
                loop: true,
                interrupt: InputKey.F9,
                cancel: InputKey.F10), out _));
            host.StartEmulation();
            var keyboard = fixture.Monitor.KeyboardsList[0];
            var reasons = new List<TrajectoryStopReason>();
            host.TrajectoryPlaybackChanged += (_, e) =>
            {
                foreach (var playbackEvent in e.Events)
                {
                    if (playbackEvent.Reason is { } reason)
                    {
                        reasons.Add(reason);
                    }
                }
            };

            fixture.Monitor.RaiseInput(keyboard, InputKey.F5, true);
            Assert.Equal("hold", Assert.Single(host.ActiveTrajectories).DefinitionId);
            fixture.Monitor.RaiseInput(keyboard, InputKey.F5, false);
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.TriggerReleased, Assert.Single(reasons));

            fixture.Monitor.RaiseInput(keyboard, InputKey.F8, true);
            fixture.Monitor.RaiseInput(keyboard, InputKey.F8, false);
            Assert.Equal("toggle", Assert.Single(host.ActiveTrajectories).DefinitionId);
            fixture.Monitor.RaiseInput(keyboard, InputKey.F8, true);
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.ToggledOff, reasons[^1]);

            fixture.Monitor.RaiseInput(keyboard, InputKey.F8, true);
            fixture.Monitor.RaiseInput(keyboard, InputKey.F9, true);
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Interrupted, reasons[^1]);

            fixture.Monitor.RaiseInput(keyboard, InputKey.F8, true);
            fixture.Monitor.RaiseInput(keyboard, InputKey.F10, true);
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Cancelled, reasons[^1]);

            fixture.Monitor.RaiseInput(keyboard, InputKey.F5, true);
            fixture.Monitor.RaiseInput(keyboard, InputKey.F6, true);
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Interrupted, reasons[^1]);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_StopEmulationResetAndSwitchSlotCancelActiveTrajectories()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            var reasons = new List<TrajectoryStopReason>();
            host.TrajectoryPlaybackChanged += (_, e) =>
            {
                foreach (var playbackEvent in e.Events)
                {
                    if (playbackEvent.Reason is { } reason)
                    {
                        reasons.Add(reason);
                    }
                }
            };

            Assert.True(host.TryPlayTrajectory(Basic(id: "loop", loop: true), out _));
            Assert.Single(host.ActiveTrajectories);
            host.StopEmulation();
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Reset, Assert.Single(reasons));

            host.StartEmulation();
            Assert.True(host.TryPlayTrajectory(Basic(id: "loop", loop: true), out _));
            Assert.True(host.CancelActiveTrajectory());
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Cancelled, reasons[^1]);
            Assert.False(host.CancelActiveTrajectory());
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_SaveReplaceAndDeleteCancelMatchingActivePlayback()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var saved = Basic(id: "traj-save", loop: true);
            Assert.True(host.TrySaveTrajectory(saved, out var error), error);
            Assert.True(File.Exists(fixture.Options.TrajectoriesFilePath));
            Assert.Single(host.Trajectories);
            Assert.Equal("traj-save", host.Trajectories[0].Id);

            host.StartEmulation();
            var reasons = new List<TrajectoryStopReason>();
            host.TrajectoryPlaybackChanged += (_, e) =>
            {
                foreach (var playbackEvent in e.Events)
                {
                    if (playbackEvent.Reason is { } reason)
                    {
                        reasons.Add(reason);
                    }
                }
            };

            Assert.True(host.TryPlayTrajectory(saved, out _));
            Assert.True(host.TrySaveTrajectory(saved, out _));
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Replaced, reasons[^1]);

            Assert.True(host.TryPlayTrajectory(saved, out _));
            Assert.True(host.TryDeleteTrajectory("traj-save", out error), error);
            Assert.Empty(host.ActiveTrajectories);
            Assert.Equal(TrajectoryStopReason.Cancelled, reasons[^1]);
            Assert.Empty(host.Trajectories);
            Assert.False(host.TryDeleteTrajectory("traj-save", out error));
            Assert.Contains("was not found", error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_SaveValidatesAndReloadsFromDiskAndBackup()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var invalid = Basic();
        invalid.Waypoints[1].X = 2.0;

        var host = fixture.CreateHost();
        try
        {
            Assert.False(host.TrySaveTrajectory(invalid, out var error));
            Assert.Contains("outside stick range", error, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(host.Trajectories);
            Assert.False(File.Exists(fixture.Options.TrajectoriesFilePath));

            var first = Basic(id: "first", activation: InputKey.F5, interrupt: InputKey.F6);
            Assert.True(host.TrySaveTrajectory(first, out error), error);
            Assert.True(host.TrySaveTrajectory(Basic(id: "second"), out error), error);
            Assert.Equal(2, host.Trajectories.Count);
        }
        finally
        {
            host.Dispose();
        }

        // Second save left the first document in .bak; corrupting the main file must recover it.
        File.WriteAllText(fixture.Options.TrajectoriesFilePath, "{ broken");
        var recoveredHost = fixture.CreateHost();
        try
        {
            Assert.True(recoveredHost.TrajectoriesRecoveredFromBackup);
            var recovered = Assert.Single(recoveredHost.Trajectories);
            Assert.Equal("first", recovered.Id);
            Assert.Equal(InputKey.F5, recovered.ActivationKey);
            Assert.Equal(InputKey.F6, recovered.InterruptKey);
        }
        finally
        {
            recoveredHost.Dispose();
        }
    }

    [Fact]
    public void Host_SaveFailureReturnsErrorAndLeavesLibraryUnchanged()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var blocker = fixture.Temp.File("blocker");
        File.WriteAllText(blocker, "not a directory");
        var options = new BreadHostOptions
        {
            PresetsFilePath = fixture.Temp.File("splitter_presets.xml"),
            GameProfilesFilePath = fixture.Temp.File("game_profiles.yaml"),
            MappingProfilesFilePath = fixture.Temp.File("mapping_profiles.json"),
            TrajectoriesFilePath = Path.Combine(blocker, "trajectories.json"),
            GameProfilePollInterval = TimeSpan.Zero,
            EmulationManagerOptions = fixture.Options.EmulationManagerOptions,
        };
        var host = fixture.CreateHost(options);
        try
        {
            var payload = Basic();
            Assert.False(host.TrySaveTrajectory(payload, out var error));
            Assert.StartsWith("The trajectory library could not be saved:", error, StringComparison.Ordinal);
            Assert.Empty(host.Trajectories);

            Assert.False(host.TryDeleteTrajectory("missing", out var deleteError));
            Assert.Contains("was not found", deleteError, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            host.Dispose();
        }
    }
}

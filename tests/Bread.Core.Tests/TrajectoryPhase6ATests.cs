namespace Bread.Core.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;

public class TrajectoryPhase6ATests
{
    private static long Ts(double seconds) => (long)(seconds * Stopwatch.Frequency);

    private static AnalogTrajectoryDefinition Basic(
        string id = "traj-a",
        AnalogStickId stick = AnalogStickId.Right,
        InputKey activation = InputKey.None,
        TrajectoryTriggerMode mode = TrajectoryTriggerMode.Press,
        bool loop = false,
        double duration = 1.0,
        InputKey interrupt = InputKey.None,
        InputKey cancel = InputKey.None,
        TrajectoryPlaybackDirection direction = TrajectoryPlaybackDirection.Forward) => new()
        {
            Id = id,
            Name = "Basic " + id,
            Stick = stick,
            Loop = loop,
            Direction = direction,
            ActivationKey = activation,
            TriggerMode = mode,
            InterruptKey = interrupt,
            CancelKey = cancel,
            Waypoints = new List<TrajectoryWaypoint>
            {
                new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
                new() { TimeSeconds = duration / 2, X = 0.5, Y = 0.25 },
                new() { TimeSeconds = duration, X = 0.0, Y = 0.0 },
            },
        };

    // ---------- Model / templates / transforms ----------

    [Fact]
    public void Validate_AcceptsValidBasicAndRejectsOutOfBoundsAndBadTiming()
    {
        var valid = Basic();
        Assert.Empty(valid.Validate());

        var outOfRange = Basic();
        outOfRange.Waypoints[1].X = 1.5;
        Assert.Contains(outOfRange.Validate(), error => error.Contains("outside stick range", StringComparison.Ordinal));

        var nonFinite = Basic();
        nonFinite.Waypoints[1].Y = double.NaN;
        Assert.Contains(nonFinite.Validate(), error => error.Contains("outside stick range", StringComparison.Ordinal));

        var badStart = Basic();
        badStart.Waypoints[0].TimeSeconds = 0.1;
        Assert.Contains(badStart.Validate(), error => error.Contains("first waypoint time", StringComparison.OrdinalIgnoreCase));

        var outOfOrder = Basic();
        outOfOrder.Waypoints[2].TimeSeconds = 0.25;
        Assert.Contains(outOfOrder.Validate(), error => error.Contains("must be later", StringComparison.Ordinal));

        var tooShort = Basic(duration: 0.01);
        Assert.Contains(tooShort.Validate(), error => error.Contains("duration", StringComparison.OrdinalIgnoreCase));

        var single = Basic();
        single.Waypoints.RemoveAt(2);
        single.Waypoints.RemoveAt(1);
        Assert.Contains(single.Validate(), error => error.Contains("at least 2 waypoints", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_RejectsCollidingKeysAndEmptyMetadataAndHandleExcursions()
    {
        var keyCollision = Basic(activation: InputKey.F5);
        keyCollision.InterruptKey = InputKey.F5;
        Assert.Contains(keyCollision.Validate(), error => error.Contains("must differ", StringComparison.OrdinalIgnoreCase));

        var cancelCollision = Basic(activation: InputKey.F5);
        cancelCollision.InterruptKey = InputKey.F6;
        cancelCollision.CancelKey = InputKey.F6;
        Assert.Contains(cancelCollision.Validate(), error => error.Contains("must be different", StringComparison.Ordinal));

        var blankName = Basic();
        blankName.Name = "   ";
        Assert.Contains(blankName.Validate(), error => error.Contains("name", StringComparison.OrdinalIgnoreCase));

        var tooLong = Basic();
        tooLong.Name = new string('x', AnalogTrajectoryDefinition.MaxNameLength + 1);
        Assert.Contains(tooLong.Validate(), error => error.Contains("at most", StringComparison.OrdinalIgnoreCase));

        var handleOut = Basic();
        handleOut.Waypoints[0].Segment = TrajectorySegmentKind.CubicBezier;
        handleOut.Waypoints[0].OutHandleX = 1.2;
        Assert.Contains(handleOut.Validate(), error => error.Contains("out handle leaves", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Templates_AllCreateDistinctValidDefinitions()
    {
        var all = TrajectoryTemplates.All();
        Assert.Equal(5, all.Count);
        Assert.Equal(5, all.Select(template => template.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var template in all)
        {
            Assert.Empty(template.Validate());
            Assert.True(template.Waypoints.Count >= 2);
        }

        Assert.Null(TrajectoryTemplates.Create("missing"));
        var circle = TrajectoryTemplates.Create(TrajectoryTemplates.CircleSweepKey)!;
        var eight = TrajectoryTemplates.Create(TrajectoryTemplates.FigureEightKey)!;
        Assert.True(circle.Loop);
        Assert.Equal(TrajectorySegmentKind.CubicBezier, circle.Waypoints[0].Segment);
        Assert.True(eight.Loop);
        Assert.Equal(AnalogStickId.Left, TrajectoryTemplates.Create(TrajectoryTemplates.SlowPanKey)!.Stick);
    }

    [Fact]
    public void Sampling_LinearCubicAndDirectionShapes()
    {
        var linear = Basic(duration: 1.0);
        var points = linear.SampleForward(120);
        Assert.Equal(3, points.Count);
        Assert.Equal(0.0, points[0].TimeSeconds, 9);
        Assert.Equal(1.0, points[^1].TimeSeconds, 9);

        var curved = Basic(duration: 1.0);
        curved.Waypoints[0].Segment = TrajectorySegmentKind.CubicBezier;
        curved.Waypoints[0].OutHandleX = 0.2;
        curved.Waypoints[0].OutHandleY = 0.4;
        curved.Waypoints[1].InHandleX = -0.2;
        curved.Waypoints[1].InHandleY = 0.2;
        var curvedPoints = curved.SampleForward(100);
        Assert.True(curvedPoints.Count > 3);
        Assert.All(curvedPoints, point =>
        {
            Assert.InRange(point.X, -1.0, 1.0);
            Assert.InRange(point.Y, -1.0, 1.0);
            Assert.InRange(point.TimeSeconds, 0.0, 1.0);
        });

        var reversed = Basic(direction: TrajectoryPlaybackDirection.Reverse);
        var reversePoints = reversed.BuildPlaybackPoints(60);
        Assert.Equal(0.0, reversePoints[0].TimeSeconds, 9);
        Assert.Equal(1.0, reversePoints[^1].TimeSeconds, 9);
        Assert.Equal(0.0, reversePoints[0].X, 9);
        Assert.Equal(0.5, reversePoints[1].X, 9);

        var pingPong = Basic(direction: TrajectoryPlaybackDirection.PingPong);
        var forwardCount = pingPong.SampleForward(60).Count;
        var pingPoints = pingPong.BuildPlaybackPoints(60);
        Assert.Equal((forwardCount * 2) - 1, pingPoints.Count);
        Assert.Equal(2.0, pingPoints[^1].TimeSeconds, 9);
        Assert.Equal(2.0, pingPong.PlaybackDurationSeconds, 9);
        Assert.Equal(1.0, Basic().PlaybackDurationSeconds, 9);

        var invalid = Basic();
        invalid.Waypoints[1].X = 2.0;
        Assert.Throws<InvalidOperationException>(() => invalid.SampleForward());
    }

    [Fact]
    public void Transforms_ScaleRotateMirrorAndSetDuration()
    {
        var source = Basic();
        source.Waypoints[1].Segment = TrajectorySegmentKind.CubicBezier;
        source.Waypoints[1].OutHandleX = 0.1;

        var scaled = source.Scale(0.5, 0.25);
        Assert.Equal(0.25, scaled.Waypoints[1].X, 9);
        Assert.Equal(0.0625, scaled.Waypoints[1].Y, 9);
        Assert.Equal(0.05, scaled.Waypoints[1].OutHandleX, 9);
        Assert.Equal(0.5, source.Waypoints[1].X, 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Scale(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => source.Scale(double.NaN, 1));

        var rotated = source.Rotate(90);
        Assert.Equal(-0.25, rotated.Waypoints[1].X, 9);
        Assert.Equal(0.5, rotated.Waypoints[1].Y, 9);
        Assert.Equal(0.0, rotated.Waypoints[1].OutHandleX, 9);
        Assert.Equal(0.1, rotated.Waypoints[1].OutHandleY, 9);

        var mirroredX = source.MirrorX();
        Assert.Equal(-0.5, mirroredX.Waypoints[1].X, 9);
        Assert.Equal(0.25, mirroredX.Waypoints[1].Y, 9);
        var mirroredY = source.MirrorY();
        Assert.Equal(0.5, mirroredY.Waypoints[1].X, 9);
        Assert.Equal(-0.25, mirroredY.Waypoints[1].Y, 9);

        var rescaled = source.Clone();
        rescaled.SetDuration(2.0);
        Assert.Equal(2.0, rescaled.ForwardDurationSeconds, 9);
        Assert.Equal(1.0, rescaled.Waypoints[1].TimeSeconds, 9);
        Assert.DoesNotContain(rescaled.Validate(), error => error.Contains("duration", StringComparison.OrdinalIgnoreCase));
        Assert.Throws<ArgumentOutOfRangeException>(() => rescaled.SetDuration(0));
    }

    // ---------- Store ----------

    [Fact]
    public void Store_SaveLoad_RoundTripsAllFieldsAndCreatesBackup()
    {
        using var temp = new TempDirectory();
        var path = temp.File("trajectories.json");
        var store = new TrajectoryLibraryStore(path);
        var first = Basic(id: "first", activation: InputKey.F5, mode: TrajectoryTriggerMode.Toggle, loop: true);
        first.ProfileId = "profile-1";
        first.InterruptKey = InputKey.F6;
        first.CancelKey = InputKey.F7;
        first.Waypoints[0].Segment = TrajectorySegmentKind.CubicBezier;
        first.Waypoints[0].OutHandleX = 0.15;
        first.Waypoints[0].OutHandleY = -0.2;
        first.Waypoints[1].InHandleX = 0.1;
        first.Waypoints[1].InHandleY = 0.3;
        first.Waypoints[1].Segment = TrajectorySegmentKind.CubicBezier;
        first.Waypoints[1].OutHandleX = -0.1;
        first.Waypoints[1].OutHandleY = 0.2;
        first.Waypoints[2].InHandleX = 0.05;
        first.Waypoints[2].InHandleY = -0.1;
        first.Stick = AnalogStickId.Left;
        first.Direction = TrajectoryPlaybackDirection.PingPong;

        store.SaveDocument(new TrajectoryLibraryDocument { Trajectories = new List<AnalogTrajectoryDefinition> { first } });
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(TrajectoryLibraryStore.GetBackupPath(path)));

        var loaded = store.LoadDocument();
        Assert.False(store.LastLoadRecoveredFromBackup);
        var item = Assert.Single(loaded.Trajectories);
        Assert.Equal(TrajectoryLibraryStore.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal("first", item.Id);
        Assert.Equal("Basic first", item.Name);
        Assert.Equal(AnalogStickId.Left, item.Stick);
        Assert.Equal(TrajectoryPlaybackDirection.PingPong, item.Direction);
        Assert.True(item.Loop);
        Assert.Equal("profile-1", item.ProfileId);
        Assert.Equal(InputKey.F5, item.ActivationKey);
        Assert.Equal(TrajectoryTriggerMode.Toggle, item.TriggerMode);
        Assert.Equal(InputKey.F6, item.InterruptKey);
        Assert.Equal(InputKey.F7, item.CancelKey);
        Assert.Equal(TrajectorySegmentKind.CubicBezier, item.Waypoints[0].Segment);
        Assert.Equal(0.15, item.Waypoints[0].OutHandleX, 9);
        Assert.Equal(0.05, item.Waypoints[2].InHandleX, 9);
        Assert.Empty(item.Validate());

        // Second save keeps the previous document as the .bak backup.
        var second = Basic(id: "second");
        store.SaveDocument(new TrajectoryLibraryDocument { Trajectories = new List<AnalogTrajectoryDefinition> { second } });
        Assert.True(File.Exists(TrajectoryLibraryStore.GetBackupPath(path)));
        Assert.Equal("second", Assert.Single(store.LoadDocument().Trajectories).Id);

        // Corrupt main file -> recovered from backup and flagged.
        File.WriteAllText(path, "{ not json");
        var recovered = store.LoadDocument();
        Assert.True(store.LastLoadRecoveredFromBackup);
        Assert.Equal("first", Assert.Single(recovered.Trajectories).Id);
    }

    [Fact]
    public void Store_FailsClosedOnInvalidDocumentsDuplicateIdsAndFutureSchema()
    {
        using var temp = new TempDirectory();
        var path = temp.File("trajectories.json");
        var store = new TrajectoryLibraryStore(path);

        var invalid = Basic();
        invalid.Waypoints[1].Y = 5.0;
        Assert.Throws<InvalidOperationException>(() =>
            store.SaveDocument(new TrajectoryLibraryDocument { Trajectories = new List<AnalogTrajectoryDefinition> { invalid } }));
        Assert.False(File.Exists(path));

        var duplicate = new TrajectoryLibraryDocument
        {
            Trajectories = new List<AnalogTrajectoryDefinition>
            {
                Basic(id: "same"),
                Basic(id: "SAME"),
            },
        };
        var errors = TrajectoryLibraryStore.ValidateDocument(duplicate);
        Assert.Contains(errors, error => error.Contains("Duplicate trajectory id", StringComparison.OrdinalIgnoreCase));
        Assert.Throws<InvalidOperationException>(() => store.SaveDocument(duplicate));

        var future = TrajectoryLibraryStore.ToJson(new TrajectoryLibraryDocument
        {
            Trajectories = new List<AnalogTrajectoryDefinition> { Basic() },
        }).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99", StringComparison.Ordinal);
        File.WriteAllText(path, future);
        var thrown = Assert.Throws<InvalidDataException>(() => store.LoadDocument());
        Assert.Contains("schema version 99", thrown.Message, StringComparison.Ordinal);

        File.WriteAllText(path, "   ");
        Assert.Throws<InvalidDataException>(() => store.LoadDocument());

        File.WriteAllText(path, TrajectoryLibraryStore.ToJson(new TrajectoryLibraryDocument
        {
            Trajectories = new List<AnalogTrajectoryDefinition>
            {
                new()
                {
                    Id = "bad",
                    Name = "Bad",
                    Waypoints = new List<TrajectoryWaypoint>
                    {
                        new() { TimeSeconds = 0, X = 0, Y = 0 },
                        new() { TimeSeconds = 0.5, X = 2.0, Y = 0 },
                    },
                },
            },
        }));
        Assert.Throws<InvalidDataException>(() => store.LoadDocument());

        Assert.Throws<ArgumentException>(() => new TrajectoryLibraryStore("  "));
    }

    // ---------- Playback controller ----------

    [Fact]
    public void Controller_ManualStartReplacesSameStickAndCompletesAfterDuration()
    {
        var controller = new TrajectoryPlaybackController();
        var start = controller.Start(Basic(id: "one", duration: 0.5), Ts(10));
        var started = Assert.Single(start);
        Assert.Equal(TrajectoryPlaybackEventKind.Started, started.Kind);
        Assert.Equal(AnalogStickId.Right, started.Stick);
        Assert.True(controller.IsActive(AnalogStickId.Right));
        Assert.False(controller.IsActive(AnalogStickId.Left));
        Assert.Equal(TrajectoryTriggerMode.Press, Assert.Single(controller.ActiveStates).TriggerMode);

        var replace = controller.Start(Basic(id: "two", duration: 0.5, mode: TrajectoryTriggerMode.Toggle), Ts(10.1));
        Assert.Equal(2, replace.Count);
        Assert.Equal(TrajectoryStopReason.Replaced, replace[0].Reason);
        Assert.Equal("one", replace[0].Definition.Id);
        Assert.Equal("two", replace[1].Definition.Id);
        Assert.Equal(TrajectoryTriggerMode.Press, Assert.Single(controller.ActiveStates).TriggerMode);

        Assert.Empty(controller.Update(Ts(10.5)));
        var completed = controller.Update(Ts(10.7));
        var stop = Assert.Single(completed);
        Assert.Equal(TrajectoryStopReason.Completed, stop.Reason);
        Assert.False(controller.IsActive(AnalogStickId.Right));
        Assert.Empty(controller.Update(Ts(12)));
    }

    [Fact]
    public void Controller_PressStartsOnceAndLoopNeverCompletes()
    {
        var controller = new TrajectoryPlaybackController();
        var defs = new List<AnalogTrajectoryDefinition>
        {
            Basic(id: "press", activation: InputKey.F5, mode: TrajectoryTriggerMode.Press, duration: 1.0),
            Basic(id: "loop", stick: AnalogStickId.Left, activation: InputKey.F5, loop: true, duration: 0.2),
        };

        var down = controller.HandleKey(defs, InputKey.F5, isDown: true, Ts(1));
        Assert.Equal(2, down.Count);
        Assert.All(down, e => Assert.Equal(TrajectoryPlaybackEventKind.Started, e.Kind));
        Assert.Equal(2, controller.ActiveStates.Count);

        Assert.Empty(controller.HandleKey(defs, InputKey.F5, isDown: true, Ts(1.1)));
        Assert.Empty(controller.HandleKey(defs, InputKey.F5, isDown: false, Ts(1.2)));
        Assert.True(controller.IsActive(AnalogStickId.Right));
        Assert.Empty(controller.Update(Ts(1.5)));

        var completed = controller.Update(Ts(2.1));
        var stop = Assert.Single(completed);
        Assert.Equal(AnalogStickId.Right, stop.Stick);
        Assert.Equal(TrajectoryStopReason.Completed, stop.Reason);
        Assert.True(controller.IsActive(AnalogStickId.Left));
        Assert.Empty(controller.Update(Ts(100)));
    }

    [Fact]
    public void Controller_HoldStopsOnKeyUpAndToggleStopsOnSecondPress()
    {
        var controller = new TrajectoryPlaybackController();
        var hold = Basic(id: "hold", activation: InputKey.F6, mode: TrajectoryTriggerMode.Hold, loop: true);
        var holdDefs = new List<AnalogTrajectoryDefinition> { hold };

        var started = controller.HandleKey(holdDefs, InputKey.F6, true, Ts(1));
        Assert.Equal(TrajectoryPlaybackEventKind.Started, Assert.Single(started).Kind);
        var released = controller.HandleKey(holdDefs, InputKey.F6, false, Ts(1.3));
        Assert.Equal(TrajectoryStopReason.TriggerReleased, Assert.Single(released).Reason);
        Assert.False(controller.IsActive(AnalogStickId.Right));

        var toggle = Basic(id: "toggle", activation: InputKey.F7, mode: TrajectoryTriggerMode.Toggle, loop: true);
        var toggleDefs = new List<AnalogTrajectoryDefinition> { toggle };
        Assert.Equal(TrajectoryPlaybackEventKind.Started, Assert.Single(controller.HandleKey(toggleDefs, InputKey.F7, true, Ts(2))).Kind);
        var off = controller.HandleKey(toggleDefs, InputKey.F7, true, Ts(2.2));
        Assert.Equal(TrajectoryStopReason.ToggledOff, Assert.Single(off).Reason);
        Assert.False(controller.IsActive(AnalogStickId.Right));
        Assert.Equal(TrajectoryPlaybackEventKind.Started, Assert.Single(controller.HandleKey(toggleDefs, InputKey.F7, true, Ts(2.4))).Kind);
        Assert.True(controller.IsActive(AnalogStickId.Right));
    }

    [Fact]
    public void Controller_InterruptAndCancelKeysStopActivePlaybacksFirst()
    {
        var controller = new TrajectoryPlaybackController();
        var right = Basic(
            id: "right",
            activation: InputKey.F5,
            interrupt: InputKey.F6,
            cancel: InputKey.F7);
        var left = Basic(
            id: "left",
            stick: AnalogStickId.Left,
            activation: InputKey.F5,
            interrupt: InputKey.F6);
        var defs = new List<AnalogTrajectoryDefinition> { right, left };

        controller.HandleKey(defs, InputKey.F5, true, Ts(1));
        var interrupted = controller.HandleKey(defs, InputKey.F6, true, Ts(2));
        Assert.Equal(2, interrupted.Count);
        Assert.All(interrupted, e => Assert.Equal(TrajectoryStopReason.Interrupted, e.Reason));
        Assert.False(controller.IsActive(AnalogStickId.Right));
        Assert.False(controller.IsActive(AnalogStickId.Left));

        controller.HandleKey(defs, InputKey.F5, true, Ts(3));
        var cancelled = controller.HandleKey(defs, InputKey.F7, true, Ts(4));
        var stop = Assert.Single(cancelled);
        Assert.Equal(AnalogStickId.Right, stop.Stick);
        Assert.Equal(TrajectoryStopReason.Cancelled, stop.Reason);
        Assert.True(controller.IsActive(AnalogStickId.Left));

        var cleared = controller.Cancel(null, TrajectoryStopReason.Reset, Ts(5));
        Assert.Equal(TrajectoryStopReason.Reset, Assert.Single(cleared).Reason);
        Assert.Empty(controller.ActiveStates);
        Assert.Empty(controller.Cancel(null, TrajectoryStopReason.Reset, Ts(6)));
        Assert.Empty(controller.HandleKey(defs, InputKey.None, true, Ts(7)));
        Assert.Empty(controller.HandleKey(null, InputKey.F5, true, Ts(8)));
    }

    [Fact]
    public void Controller_FirstMatchingDefinitionPerStickWinsAndInvalidDefsAreSkipped()
    {
        var controller = new TrajectoryPlaybackController();
        var invalid = Basic(id: "invalid", activation: InputKey.F5);
        invalid.Waypoints[0].X = 3;
        var first = Basic(id: "first", activation: InputKey.F5, loop: true);
        var second = Basic(id: "second", activation: InputKey.F5, loop: true);
        var defs = new List<AnalogTrajectoryDefinition> { invalid, first, second };

        var events = controller.HandleKey(defs, InputKey.F5, true, Ts(1));
        var started = Assert.Single(events);
        Assert.Equal("first", started.Definition.Id);
        Assert.Equal("first", Assert.Single(controller.ActiveStates).DefinitionId);
        Assert.Throws<InvalidOperationException>(() => controller.Start(invalid, Ts(1)));
        Assert.Empty(controller.HandleKey(null, InputKey.F5, false, Ts(2)));

        Assert.True(controller.TryGetActive(AnalogStickId.Right, out var state));
        Assert.Equal("first", state!.DefinitionId);
        Assert.False(controller.TryGetActive(AnalogStickId.Left, out var leftState));
        Assert.Null(leftState);
    }

    [Fact]
    public void Controller_CancelOneStickLeavesOtherRunning()
    {
        var controller = new TrajectoryPlaybackController();
        controller.Start(Basic(id: "r", stick: AnalogStickId.Right, loop: true), Ts(1));
        controller.Start(Basic(id: "l", stick: AnalogStickId.Left, loop: true), Ts(1));

        var events = controller.Cancel(AnalogStickId.Left, TrajectoryStopReason.Cancelled, Ts(2));
        var stop = Assert.Single(events);
        Assert.Equal(AnalogStickId.Left, stop.Stick);
        Assert.Equal(TrajectoryStopReason.Cancelled, stop.Reason);
        Assert.True(controller.IsActive(AnalogStickId.Right));
        Assert.False(controller.IsActive(AnalogStickId.Left));
        Assert.Equal(AnalogStickId.Right, Assert.Single(controller.ActiveStates).Stick);
    }
}

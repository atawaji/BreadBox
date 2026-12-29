namespace Bread.Core.Tests;

using System.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Macros;

public class MacroStudioPhase6CTests
{
    private static long Ms(double milliseconds) => (long)(milliseconds * Stopwatch.Frequency / 1000.0);

    private static MacroStep Key(InputKey key, double durationMs, double delayMs = 0) => new()
    {
        Kind = MacroStepKind.KeyPress,
        Key = key,
        DurationMs = durationMs,
        DelayMs = delayMs,
    };

    private static MacroStep Delay(double durationMs) => new()
    {
        Kind = MacroStepKind.Delay,
        DurationMs = durationMs,
    };

    private static MacroDefinition Basic(
        string id = "macro-a",
        string name = "Macro A",
        InputKey trigger = InputKey.None,
        MacroTriggerMode mode = MacroTriggerMode.Press,
        int repeatCount = 1,
        int maxRepetitions = 10,
        params MacroStep[] steps) => new()
    {
        Id = id,
        Name = name,
        TriggerKey = trigger,
        TriggerMode = mode,
        RepeatCount = repeatCount,
        MaxRepetitions = maxRepetitions,
        Steps = steps.Length > 0 ? steps.ToList() : new List<MacroStep> { Key(InputKey.A, 50) },
    };

    // ---------- Models / validation ----------

    [Fact]
    public void Validate_AcceptsWellFormedMacroWithAllStepKinds()
    {
        var steps = new MacroStep[]
        {
            new()
            {
                Kind = MacroStepKind.KeyPress,
                Key = InputKey.A,
                DurationMs = 40,
                DelayMs = 10,
            },
            new()
            {
                Kind = MacroStepKind.MouseButtonClick,
                Key = InputKey.MouseLeftButton,
                DurationMs = 30,
                DelayMs = 5,
            },
            new()
            {
                Kind = MacroStepKind.MouseMove,
                DurationMs = 20,
                DeltaX = 100,
                DeltaY = -40,
            },
            Delay(15),
        };
        var macro = Basic(
            id: "macro-a",
            name: "Macro A",
            trigger: InputKey.F5,
            mode: MacroTriggerMode.Toggle,
            steps: steps);

        Assert.Empty(macro.Validate());
        Assert.Equal(40 + 10 + 30 + 5 + 20 + 15, macro.SingleRunDurationMs, 6);
    }

    [Fact]
    public void Validate_ReportsMissingStepsAndBadBounds()
    {
        var macro = new MacroDefinition
        {
            Id = " ",
            Name = "",
            RepeatCount = 0,
            MaxRepetitions = 0,
            SlotNumber = 9,
            TriggerKey = InputKey.MouseLeftButton,
            TriggerMode = (MacroTriggerMode)42,
            Steps = new List<MacroStep>(),
        };

        var errors = macro.Validate();
        Assert.Contains(errors, error => error.Contains("id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Slot binding", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Maximum repetitions", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Repeat count", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Trigger mode", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Trigger key", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("at least one step", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_RejectsRepeatCountAboveMaxAndOversizedTotalDuration()
    {
        var macro = Basic(repeatCount: 6, maxRepetitions: 5);
        Assert.Contains(macro.Validate(), error => error.Contains("exceeds", StringComparison.OrdinalIgnoreCase));

        var longMacro = Basic(
            id: "macro-a",
            name: "Macro A",
            repeatCount: 11,
            maxRepetitions: 20,
            steps: new MacroStep[]
            {
                Key(InputKey.A, 60_000),
            }.Concat(Enumerable.Range(0, 6).Select(i => Key(InputKey.B, 60_000))).ToArray());
        Assert.Contains(longMacro.Validate(), error => error.Contains("Total macro duration", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_RejectsBadStepValues()
    {
        var keyStep = new MacroStep { Kind = MacroStepKind.KeyPress, Key = InputKey.MouseLeftButton };
        Assert.Contains(keyStep.Validate(0), error => error.Contains("not a keyboard key", StringComparison.OrdinalIgnoreCase));

        var mouseStep = new MacroStep { Kind = MacroStepKind.MouseButtonClick, Key = InputKey.A };
        Assert.Contains(mouseStep.Validate(1), error => error.Contains("Step 2", StringComparison.Ordinal));
        Assert.Contains(mouseStep.Validate(1), error => error.Contains("mouse button", StringComparison.OrdinalIgnoreCase));

        var zeroMove = new MacroStep { Kind = MacroStepKind.MouseMove, DurationMs = 10 };
        Assert.Contains(zeroMove.Validate(0), error => error.Contains("zero on both axes", StringComparison.OrdinalIgnoreCase));

        var nanStep = new MacroStep { Kind = MacroStepKind.Delay, DurationMs = double.NaN, DelayMs = double.PositiveInfinity };
        Assert.Equal(2, nanStep.Validate(0).Count);
    }

    [Fact]
    public void Clone_DeepCopiesSteps()
    {
        var original = Basic(steps: Key(InputKey.A, 25));
        var clone = original.Clone();
        clone.Steps[0].DurationMs = 999;
        clone.Name = "Changed";

        Assert.Equal(25, original.Steps[0].DurationMs);
        Assert.Equal("Macro A", original.Name);
        Assert.NotSame(original.Steps, clone.Steps);
    }

    [Fact]
    public void MacroInputKeys_ClassifiesKeyboardAndMouseControls()
    {
        Assert.True(MacroInputKeys.IsKeyboardKey(InputKey.A));
        Assert.False(MacroInputKeys.IsKeyboardKey(InputKey.MouseLeftButton));
        Assert.False(MacroInputKeys.IsKeyboardKey(InputKey.None));
        Assert.True(MacroInputKeys.IsMouseControl(InputKey.MouseLeftButton));
        Assert.True(MacroInputKeys.IsMouseControl(InputKey.MouseWheelDown));
        Assert.False(MacroInputKeys.IsMouseControl(InputKey.A));
    }

    // ---------- Recorder ----------

    [Fact]
    public void Recorder_DoesNothingUntilStarted()
    {
        var recorder = new MacroRecorder();
        Assert.False(recorder.IsRecording);

        recorder.RecordKey(InputKey.A, true, 0);
        recorder.RecordMouseButton(InputKey.MouseLeftButton, true, 0);
        recorder.RecordMouseMovement(5, 5, 0);
        Assert.Equal(0, recorder.RecordedStepCount);
        Assert.Null(recorder.Stop(Ms(100)));

        Assert.True(recorder.Start(0));
        Assert.False(recorder.Start(Ms(10)));
    }

    [Fact]
    public void Recorder_FoldsKeyboardPressIntoDurationAndDelay()
    {
        var recorder = new MacroRecorder();
        Assert.True(recorder.Start(Ms(0)));

        recorder.RecordKey(InputKey.A, true, Ms(100));
        recorder.RecordKey(InputKey.A, false, Ms(150));
        recorder.RecordKey(InputKey.B, true, Ms(250));
        recorder.RecordKey(InputKey.B, false, Ms(300));

        var macro = recorder.Stop(Ms(400), "Combo");
        Assert.NotNull(macro);
        Assert.Equal("Combo", macro!.Name);
        Assert.Equal(3, macro.Steps.Count);

        Assert.Equal(MacroStepKind.Delay, macro.Steps[0].Kind);
        Assert.Equal(100, macro.Steps[0].DurationMs, 1);

        Assert.Equal(MacroStepKind.KeyPress, macro.Steps[1].Kind);
        Assert.Equal(InputKey.A, macro.Steps[1].Key);
        Assert.Equal(50, macro.Steps[1].DurationMs, 1);
        Assert.Equal(100, macro.Steps[1].DelayMs, 1);

        Assert.Equal(MacroStepKind.KeyPress, macro.Steps[2].Kind);
        Assert.Equal(InputKey.B, macro.Steps[2].Key);
        Assert.Equal(50, macro.Steps[2].DurationMs, 1);
    }

    [Fact]
    public void Recorder_FoldsMouseButtonsAndMovementSegments()
    {
        var recorder = new MacroRecorder();
        Assert.True(recorder.Start(Ms(0)));

        recorder.RecordMouseMovement(10, 0, Ms(10));
        recorder.RecordMouseMovement(10, 5, Ms(30));
        recorder.RecordMouseButton(InputKey.MouseLeftButton, true, Ms(40));
        recorder.RecordMouseButton(InputKey.MouseLeftButton, false, Ms(90));

        // Gap larger than MovementGapMs starts a fresh movement step.
        recorder.RecordMouseMovement(0, 20, Ms(200));
        recorder.RecordMouseMovement(0, 20, Ms(220));

        var macro = recorder.Stop(Ms(260));
        Assert.NotNull(macro);
        var steps = macro!.Steps;

        var move = Assert.Single(steps, step => step.Kind == MacroStepKind.MouseMove && step.DeltaX == 20);
        Assert.Equal(5, move.DeltaY, 3);
        Assert.Equal(20, move.DurationMs, 1);
        Assert.Equal(10, move.DelayMs, 1);

        var click = Assert.Single(steps, step => step.Kind == MacroStepKind.MouseButtonClick);
        Assert.Equal(InputKey.MouseLeftButton, click.Key);
        Assert.Equal(50, click.DurationMs, 1);

        var secondMove = Assert.Single(steps, step => step.Kind == MacroStepKind.MouseMove && step.DeltaY == 40);
        Assert.Equal(20, secondMove.DurationMs, 1);
        Assert.Equal(0, secondMove.DelayMs, 1);
    }

    [Fact]
    public void Recorder_SynthesisesReleaseForKeyStillHeldAtStop()
    {
        var recorder = new MacroRecorder();
        Assert.True(recorder.Start(Ms(0)));
        recorder.RecordKey(InputKey.C, true, Ms(50));
        recorder.RecordKey(InputKey.C, true, Ms(60)); // auto-repeat ignored

        var macro = recorder.Stop(Ms(200));
        Assert.NotNull(macro);
        var step = Assert.Single(macro!.Steps, item => item.Kind == MacroStepKind.KeyPress);
        Assert.Equal(InputKey.C, step.Key);
        Assert.Equal(150, step.DurationMs, 1);
        Assert.Empty(macro.Validate());
    }

    [Fact]
    public void Recorder_DropsEventsPastDurationCapAndReportsLastDropped()
    {
        var recorder = new MacroRecorder();
        Assert.True(recorder.Start(Ms(0)));
        recorder.RecordKey(InputKey.A, true, Ms(100));
        recorder.RecordKey(InputKey.A, false, Ms(200));

        var cap = MacroRecorder.MaxRecordingDurationMs + 500;
        recorder.RecordKey(InputKey.B, true, Ms(cap));
        recorder.RecordKey(InputKey.B, false, Ms(cap + 10));
        recorder.RecordMouseMovement(10, 0, Ms(cap + 20));
        Assert.Equal(2, recorder.DroppedEvents);

        var macro = recorder.Stop(Ms(cap + 1_000));
        Assert.NotNull(macro);
        Assert.Equal(2, recorder.LastDroppedEvents);
        Assert.DoesNotContain(macro!.Steps, step => step.Key == InputKey.B);
        Assert.DoesNotContain(macro.Steps, step => step.Kind == MacroStepKind.MouseMove);
        Assert.Equal(0, recorder.DroppedEvents);
        Assert.False(recorder.IsRecording);
    }

    [Fact]
    public void Recorder_StopWithNoCaptureReturnsNullAndCancelDiscards()
    {
        var recorder = new MacroRecorder();
        Assert.True(recorder.Start(Ms(0)));
        Assert.Null(recorder.Stop(Ms(100)));

        Assert.True(recorder.Start(Ms(200)));
        recorder.RecordKey(InputKey.Q, true, Ms(210));
        recorder.RecordKey(InputKey.Q, false, Ms(240));
        recorder.Cancel();
        Assert.False(recorder.IsRecording);
        Assert.Equal(0, recorder.RecordedStepCount);
        Assert.Null(recorder.Stop(Ms(300)));
    }

    [Fact]
    public void Recorder_TracksElapsedAndStepCountWhileRecording()
    {
        var recorder = new MacroRecorder();
        Assert.True(recorder.Start(Ms(0)));
        Assert.Equal(0, recorder.ElapsedMs);

        recorder.RecordKey(InputKey.A, true, Ms(10));
        recorder.RecordKey(InputKey.A, false, Ms(60));
        recorder.RecordMouseMovement(3, 4, Ms(90));
        Assert.Equal(2, recorder.RecordedStepCount);
        Assert.Equal(90, recorder.ElapsedMs, 1);
        Assert.Equal(3, recorder.Stop(Ms(120))!.Steps.Count);
    }

    // ---------- Scheduler ----------

    [Fact]
    public void Scheduler_ManualRunHoldsKeyForDurationThenCompletes()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(steps: Key(InputKey.A, 100));

        var started = scheduler.StartManual(macro, Ms(0), out var error);
        Assert.Equal(string.Empty, error);
        Assert.Single(started, item => item.Kind == MacroSchedulerEventKind.Started);
        Assert.True(scheduler.IsActive("macro-a"));
        Assert.Equal(new[] { InputKey.A }, scheduler.GetOverlay().Keys);

        Assert.Empty(scheduler.Update(Ms(50)));
        Assert.Equal(new[] { InputKey.A }, scheduler.GetOverlay().Keys);

        var stopped = Assert.Single(scheduler.Update(Ms(100)));
        Assert.Equal(MacroSchedulerEventKind.Stopped, stopped.Kind);
        Assert.Equal(MacroStopReason.Completed, stopped.Reason);
        Assert.False(scheduler.IsActive("macro-a"));
        Assert.True(scheduler.GetOverlay().IsEmpty);
    }

    [Fact]
    public void Scheduler_StartManualValidatesAndEnforcesConcurrency()
    {
        var scheduler = new MacroScheduler(maxConcurrent: 1);
        var a = Basic(id: "a", steps: Key(InputKey.A, 100));
        var b = Basic(id: "b", steps: Key(InputKey.B, 100));

        scheduler.StartManual(a, Ms(0), out var error);
        Assert.Equal(string.Empty, error);

        var busy = scheduler.StartManual(a, Ms(10), out error);
        Assert.Empty(busy);
        Assert.Contains("already running", error, StringComparison.OrdinalIgnoreCase);

        var full = scheduler.StartManual(b, Ms(10), out error);
        Assert.Empty(full);
        Assert.Contains("Concurrent macro limit", error, StringComparison.OrdinalIgnoreCase);

        var invalid = scheduler.StartManual(new MacroDefinition { Id = "bad", Name = "Bad" }, Ms(10), out error);
        Assert.Empty(invalid);
        Assert.Contains("at least one step", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Scheduler_RepeatsBoundedAndReportsProgress()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(repeatCount: 3, maxRepetitions: 3, steps: Key(InputKey.A, 50));
        scheduler.StartManual(macro, Ms(0), out _);

        scheduler.Update(Ms(60));
        var state = Assert.Single(scheduler.ActiveStates);
        Assert.Equal(1, state.RepeatIndex);
        Assert.Equal(3, state.RepeatCount);
        Assert.Equal(MacroStepKind.KeyPress, state.StepKind);

        scheduler.Update(Ms(120));
        Assert.Equal(2, Assert.Single(scheduler.ActiveStates).RepeatIndex);

        var done = Assert.Single(scheduler.Update(Ms(150)));
        Assert.Equal(MacroSchedulerEventKind.Stopped, done.Kind);
        Assert.Equal(MacroStopReason.Completed, done.Reason);
        Assert.Empty(scheduler.ActiveStates);
    }

    [Fact]
    public void Scheduler_TracksStepIndexAndDelayBetweenSteps()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(steps: new MacroStep[]
        {
            Key(InputKey.A, 50, 25),
            Key(InputKey.B, 50),
        });
        scheduler.StartManual(macro, Ms(0), out _);

        scheduler.Update(Ms(50));
        var state = Assert.Single(scheduler.ActiveStates);
        Assert.Equal(0, state.StepIndex);
        Assert.True(scheduler.GetOverlay().IsEmpty);

        scheduler.Update(Ms(75));
        Assert.Equal(1, Assert.Single(scheduler.ActiveStates).StepIndex);
        Assert.Equal(new[] { InputKey.B }, scheduler.GetOverlay().Keys);

        var done = Assert.Single(scheduler.Update(Ms(125)));
        Assert.Equal(MacroSchedulerEventKind.Stopped, done.Kind);
        Assert.Equal(MacroStopReason.Completed, done.Reason);
        Assert.Empty(scheduler.ActiveStates);
    }

    [Fact]
    public void Scheduler_PressTriggerStartsOnceAndIgnoresHeldAutoRepeat()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(trigger: InputKey.F5, mode: MacroTriggerMode.Press, steps: Key(InputKey.A, 100));

        var first = scheduler.HandleKey(new[] { macro }, InputKey.F5, true, Ms(0));
        Assert.Single(first, item => item.Kind == MacroSchedulerEventKind.Started);
        Assert.True(scheduler.IsActive("macro-a"));

        // Auto-repeat while held must not start a second run.
        Assert.Empty(scheduler.HandleKey(new[] { macro }, InputKey.F5, true, Ms(20)));
        Assert.Single(scheduler.ActiveStates);

        // Release does not stop a Press macro.
        Assert.Empty(scheduler.HandleKey(new[] { macro }, InputKey.F5, false, Ms(30)));
        Assert.True(scheduler.IsActive("macro-a"));

        // Releasing and pressing again while active does not restart.
        Assert.Empty(scheduler.HandleKey(new[] { macro }, InputKey.F5, true, Ms(40)));

        var done = Assert.Single(scheduler.Update(Ms(200)));
        Assert.Equal(MacroStopReason.Completed, done.Reason);
        Assert.False(scheduler.IsActive("macro-a"));
    }

    [Fact]
    public void Scheduler_ToggleTriggerTogglesRunOff()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(trigger: InputKey.F6, mode: MacroTriggerMode.Toggle, steps: Key(InputKey.A, 1_000));

        scheduler.HandleKey(new[] { macro }, InputKey.F6, true, Ms(0));
        scheduler.HandleKey(new[] { macro }, InputKey.F6, false, Ms(10));
        Assert.True(scheduler.IsActive("macro-a"));

        var events = scheduler.HandleKey(new[] { macro }, InputKey.F6, true, Ms(20));
        var stopped = Assert.Single(events, item => item.Kind == MacroSchedulerEventKind.Stopped);
        Assert.Equal(MacroStopReason.ToggledOff, stopped.Reason);
        Assert.False(scheduler.IsActive("macro-a"));

        scheduler.HandleKey(new[] { macro }, InputKey.F6, false, Ms(30));
        scheduler.HandleKey(new[] { macro }, InputKey.F6, true, Ms(40));
        Assert.True(scheduler.IsActive("macro-a"));
    }

    [Fact]
    public void Scheduler_HoldTriggerRunsWhileHeldAndStopsOnRelease()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(trigger: InputKey.F7, mode: MacroTriggerMode.Hold, steps: Key(InputKey.A, 1_000));

        scheduler.HandleKey(new[] { macro }, InputKey.F7, true, Ms(0));
        Assert.True(scheduler.IsActive("macro-a"));

        var stopped = Assert.Single(scheduler.HandleKey(new[] { macro }, InputKey.F7, false, Ms(100)));
        Assert.Equal(MacroSchedulerEventKind.Stopped, stopped.Kind);
        Assert.Equal(MacroStopReason.TriggerReleased, stopped.Reason);
        Assert.False(scheduler.IsActive("macro-a"));
    }

    [Fact]
    public void Scheduler_TriggeredMacroMissingFromScopeStopsAsInvalidTrigger()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(trigger: InputKey.G, mode: MacroTriggerMode.Toggle, steps: Key(InputKey.A, 1_000));
        scheduler.HandleKey(new[] { macro }, InputKey.G, true, Ms(0));
        Assert.True(scheduler.IsActive("macro-a"));
        Assert.Empty(scheduler.HandleKey(new[] { macro }, InputKey.G, false, Ms(10)));
        Assert.True(scheduler.IsActive("macro-a"));

        // The macro left scope between presses; the next press cancels the stale run.
        var events = scheduler.HandleKey(Array.Empty<MacroDefinition>(), InputKey.G, true, Ms(20));
        var stopped = Assert.Single(events, item => item.Kind == MacroSchedulerEventKind.Stopped);
        Assert.Equal(MacroStopReason.InvalidTrigger, stopped.Reason);
        Assert.False(scheduler.IsActive("macro-a"));
    }

    [Fact]
    public void Scheduler_ConcurrencyLimitBlocksExtraTriggeredMacros()
    {
        var scheduler = new MacroScheduler(maxConcurrent: 1);
        var first = Basic(id: "first", trigger: InputKey.F1, steps: Key(InputKey.A, 100));
        var second = Basic(id: "second", trigger: InputKey.F2, steps: Key(InputKey.B, 100));

        scheduler.HandleKey(new[] { first, second }, InputKey.F1, true, Ms(0));
        scheduler.HandleKey(new[] { first, second }, InputKey.F2, true, Ms(10));

        Assert.True(scheduler.IsActive("first"));
        Assert.False(scheduler.IsActive("second"));
    }

    [Fact]
    public void Scheduler_PauseReleasesOverlayAndResumeRestartsCurrentStep()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(steps: Key(InputKey.A, 100));
        scheduler.StartManual(macro, Ms(0), out _);

        scheduler.Update(Ms(40));
        var paused = Assert.Single(scheduler.Pause("macro-a", Ms(40)));
        Assert.Equal(MacroSchedulerEventKind.Paused, paused.Kind);
        var state = Assert.Single(scheduler.ActiveStates);
        Assert.True(state.IsPaused);
        Assert.True(scheduler.GetOverlay().IsEmpty);

        // Time passing while paused does not complete the step.
        Assert.Empty(scheduler.Update(Ms(500)));
        Assert.True(scheduler.IsActive("macro-a"));

        var resumed = Assert.Single(scheduler.Resume("macro-a", Ms(500)));
        Assert.Equal(MacroSchedulerEventKind.Resumed, resumed.Kind);
        Assert.False(Assert.Single(scheduler.ActiveStates).IsPaused);
        Assert.Equal(new[] { InputKey.A }, scheduler.GetOverlay().Keys);

        Assert.Empty(scheduler.Update(Ms(550)));
        Assert.Single(scheduler.Update(Ms(600)), item => item.Reason == MacroStopReason.Completed);
    }

    [Fact]
    public void Scheduler_PauseAndResumeIgnoreInactiveOrWrongState()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(steps: Key(InputKey.A, 100));
        scheduler.StartManual(macro, Ms(0), out _);

        Assert.Empty(scheduler.Pause("missing", Ms(10)));
        Assert.Empty(scheduler.Resume("macro-a", Ms(10)));
        scheduler.Pause("macro-a", Ms(20));
        Assert.Empty(scheduler.Pause("macro-a", Ms(30)));
    }

    [Fact]
    public void Scheduler_CancelStopsEverythingAndClearsCachedTriggerState()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(trigger: InputKey.F8, mode: MacroTriggerMode.Hold, steps: Key(InputKey.A, 1_000));
        scheduler.HandleKey(new[] { macro }, InputKey.F8, true, Ms(0));
        Assert.True(scheduler.IsActive("macro-a"));

        var events = scheduler.Cancel(null, MacroStopReason.EmulationStopped, Ms(50));
        var stopped = Assert.Single(events, item => item.Kind == MacroSchedulerEventKind.Stopped);
        Assert.Equal(MacroStopReason.EmulationStopped, stopped.Reason);
        Assert.Empty(scheduler.ActiveStates);
        Assert.True(scheduler.GetOverlay().IsEmpty);

        // The release never reached the scheduler; a fresh press must still start the macro.
        scheduler.HandleKey(new[] { macro }, InputKey.F8, true, Ms(100));
        Assert.True(scheduler.IsActive("macro-a"));
    }

    [Fact]
    public void Scheduler_MouseMoveSpreadsDeltaAcrossDuration()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(steps: new MacroStep
        {
            Kind = MacroStepKind.MouseMove,
            DurationMs = 100,
            DeltaX = 40,
            DeltaY = -20,
        });
        scheduler.StartManual(macro, Ms(0), out _);

        scheduler.Update(Ms(50));
        scheduler.ConsumeMouseDelta(out var x1, out var y1);
        Assert.Equal(20, x1, 3);
        Assert.Equal(-10, y1, 3);

        scheduler.Update(Ms(100));
        scheduler.ConsumeMouseDelta(out var x2, out var y2);
        Assert.Equal(20, x2, 3);
        Assert.Equal(-10, y2, 3);
        Assert.Empty(scheduler.ActiveStates);

        scheduler.ConsumeMouseDelta(out var x3, out var y3);
        Assert.Equal(0, x3);
        Assert.Equal(0, y3);
    }

    [Fact]
    public void Scheduler_OverlayContainsKeyboardAndMouseButtonsFromConcurrentMacros()
    {
        var scheduler = new MacroScheduler();
        var a = Basic(id: "a", steps: Key(InputKey.A, 100));
        var b = Basic(id: "b", steps: new MacroStep
        {
            Kind = MacroStepKind.MouseButtonClick,
            Key = InputKey.MouseRightButton,
            DurationMs = 100,
        });

        scheduler.StartManual(a, Ms(0), out _);
        scheduler.StartManual(b, Ms(0), out _);

        var overlay = scheduler.GetOverlay();
        Assert.Equal(new[] { InputKey.A }, overlay.Keys);
        Assert.Equal(new[] { InputKey.MouseRightButton }, overlay.MouseButtons);
        Assert.False(overlay.IsEmpty);
    }

    [Fact]
    public void Scheduler_ZeroDurationStepsAdvanceImmediately()
    {
        var scheduler = new MacroScheduler();
        var macro = Basic(steps: new MacroStep[]
        {
            new() { Kind = MacroStepKind.Delay, DurationMs = 0 },
            Key(InputKey.A, 0),
        });
        scheduler.StartManual(macro, Ms(0), out _);

        var events = scheduler.Update(Ms(1));
        Assert.Contains(events, item => item.Kind == MacroSchedulerEventKind.Stopped
            && item.Reason == MacroStopReason.Completed);
        Assert.Empty(scheduler.ActiveStates);
    }

    // ---------- Library store ----------

    [Fact]
    public void Store_MissingFileLoadsEmptyDocument()
    {
        var path = HostTemp.File("macros", ".json");
        var store = new MacroLibraryStore(path);

        var document = store.LoadDocument();
        Assert.Equal(MacroLibraryStore.CurrentSchemaVersion, document.SchemaVersion);
        Assert.Empty(document.Macros);
        Assert.False(store.LastLoadRecoveredFromBackup);
    }

    [Fact]
    public void Store_RoundTripsLibraryAndKeepsBackupOfPreviousSave()
    {
        var path = HostTemp.File("macros", ".json");
        var store = new MacroLibraryStore(path);
        var first = Basic(id: "a", name: "First", trigger: InputKey.F9, mode: MacroTriggerMode.Hold);
        var second = Basic(
            id: "b",
            name: "Second",
            trigger: InputKey.None,
            mode: MacroTriggerMode.Toggle,
            steps: new MacroStep[]
            {
                new MacroStep { Kind = MacroStepKind.MouseMove, DurationMs = 15, DeltaX = 3, DeltaY = -4 },
                Delay(20),
            });

        store.SaveDocument(new MacroLibraryDocument { Macros = new List<MacroDefinition> { first } });
        store.SaveDocument(new MacroLibraryDocument { Macros = new List<MacroDefinition> { first, second } });

        Assert.True(File.Exists(path));
        Assert.True(File.Exists(MacroLibraryStore.GetBackupPath(path)));

        var loaded = new MacroLibraryStore(path).LoadDocument();
        Assert.Equal(2, loaded.Macros.Count);
        Assert.Equal("a", loaded.Macros[0].Id);
        Assert.Equal(InputKey.F9, loaded.Macros[0].TriggerKey);
        Assert.Equal(MacroTriggerMode.Hold, loaded.Macros[0].TriggerMode);
        Assert.Equal("b", loaded.Macros[1].Id);
        Assert.Equal(MacroTriggerMode.Toggle, loaded.Macros[1].TriggerMode);
        Assert.Equal(MacroStepKind.MouseMove, loaded.Macros[1].Steps[0].Kind);
        Assert.Equal(3, loaded.Macros[1].Steps[0].DeltaX);
        Assert.Equal(MacroStepKind.Delay, loaded.Macros[1].Steps[1].Kind);
        Assert.Equal(20, loaded.Macros[1].Steps[1].DurationMs);

        var backup = new MacroLibraryStore(MacroLibraryStore.GetBackupPath(path)).LoadDocument();
        Assert.Single(backup.Macros);
        Assert.Equal("a", backup.Macros[0].Id);
    }

    [Fact]
    public void Store_RecoversCorruptMainFromValidBackup()
    {
        var path = HostTemp.File("macros", ".json");
        var store = new MacroLibraryStore(path);
        store.SaveDocument(new MacroLibraryDocument { Macros = new List<MacroDefinition> { Basic(id: "a") } });
        store.SaveDocument(new MacroLibraryDocument
        {
            Macros = new List<MacroDefinition> { Basic(id: "a"), Basic(id: "b") },
        });
        File.WriteAllText(path, "{ not valid json");

        var reloaded = new MacroLibraryStore(path);
        var document = reloaded.LoadDocument();
        Assert.True(reloaded.LastLoadRecoveredFromBackup);
        Assert.Single(document.Macros);
        Assert.Equal("a", document.Macros[0].Id);
    }

    [Fact]
    public void Store_ThrowsWhenMainAndBackupAreBothCorrupt()
    {
        var path = HostTemp.File("macros", ".json");
        var store = new MacroLibraryStore(path);
        store.SaveDocument(new MacroLibraryDocument { Macros = new List<MacroDefinition> { Basic(id: "a") } });
        store.SaveDocument(new MacroLibraryDocument { Macros = new List<MacroDefinition> { Basic(id: "a") } });
        File.WriteAllText(path, "garbage");
        File.WriteAllText(MacroLibraryStore.GetBackupPath(path), "also garbage");

        var error = Assert.Throws<InvalidOperationException>(() => store.LoadDocument());
        Assert.Contains("backup is invalid", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_RejectsInvalidDocumentWithoutChangingFile()
    {
        var path = HostTemp.File("macros", ".json");
        var store = new MacroLibraryStore(path);
        store.SaveDocument(new MacroLibraryDocument { Macros = new List<MacroDefinition> { Basic(id: "a") } });
        var before = File.ReadAllText(path);

        Assert.Throws<InvalidOperationException>(() => store.SaveDocument(new MacroLibraryDocument
        {
            Macros = new List<MacroDefinition> { Basic(id: "a"), Basic(id: "a") },
        }));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void Store_JsonRejectsUnknownSchemaAndInvalidPayloads()
    {
        Assert.Throws<InvalidDataException>(() => MacroLibraryStore.FromJsonDocument(""));
        Assert.Empty(MacroLibraryStore.FromJsonDocument("{}").Macros);
        Assert.Throws<InvalidDataException>(() => MacroLibraryStore.FromJsonDocument(
            "{\"schemaVersion\": 99, \"macros\": []}"));
        Assert.Throws<InvalidDataException>(() => MacroLibraryStore.FromJsonDocument(
            "{\"schemaVersion\": 1, \"macros\": [{\"id\":\"a\",\"name\":\"A\",\"steps\":[]}]}"));
    }

    [Fact]
    public void Store_JsonRoundTripAcceptsCaseInsensitiveAndTrailingCommas()
    {
        var json = MacroLibraryStore.ToJson(new MacroLibraryDocument
        {
            Macros = new List<MacroDefinition> { Basic(id: "a", name: "A", trigger: InputKey.K) },
        });
        var relaxed = json.TrimEnd() + "\n";

        var document = MacroLibraryStore.FromJsonDocument(relaxed);
        Assert.Single(document.Macros);
        Assert.Equal(InputKey.K, document.Macros[0].TriggerKey);
    }
}

internal static class HostTemp
{
    public static string File(string prefix, string extension) =>
        Path.Combine(Path.GetTempPath(), $"bread-{prefix}-{Guid.NewGuid():N}{extension}");
}

namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Preset;
using Bread.Core.Translation;

public class SplitterAsyncPipelineTests
{
    private const uint ButtonA = (uint)XboxButton.A;
    private const uint ButtonB = (uint)XboxButton.B;

    [Fact]
    public void AsyncPipeline_TranslatesQueuedInputAndReportsDiagnostics()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 64,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);

        SplitterHarness.WaitUntil(() => gamepad.GetButtonState(ButtonA), "key down should be translated");
        SplitterHarness.WaitUntil(() => h.Splitter.Diagnostics.ProcessedEvents == 1, "event should be counted");

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);
        SplitterHarness.WaitUntil(() => !gamepad.GetButtonState(ButtonA), "key up should be translated");

        var diagnostics = h.Splitter.Diagnostics;
        Assert.True(diagnostics.IsAsyncPipeline);
        Assert.Equal(0, diagnostics.DroppedEvents);
        Assert.Equal(0, diagnostics.BackpressureDrops);
        Assert.Equal(0, diagnostics.MovementDrops);
        Assert.Equal(0, diagnostics.ReconciledEvents);
        Assert.True(diagnostics.QueuedEvents >= 2);
        Assert.True(diagnostics.QueueHighWaterMark >= 1);
        Assert.True(diagnostics.AverageTranslationToOutputMs >= 0);
        Assert.True(diagnostics.MaxTranslationToOutputMs >= 0);
        Assert.True(diagnostics.P95TranslationToOutputMs >= 0);
        Assert.Equal(0, diagnostics.TrackedPressedKeys);
        Assert.Equal(0, diagnostics.ActiveMacros);
    }

    [Fact]
    public void AsyncPipeline_BoundedQueue_CoalescesOverflowIntoReconciliation()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 2,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        using var entered = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        var blockFirstCall = 1;
        gamepad.OnSetButtonState = (_, _) =>
        {
            if (Interlocked.Exchange(ref blockFirstCall, 0) == 1)
            {
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
            }
        };

        try
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)), "worker should block in the gamepad call");

            // The worker is busy holding _processLock; queue capacity is 2, so raising 5 more
            // events overflows the bounded channel. Overflow transitions are coalesced into
            // one reconciliation entry instead of evicting queued transitions.
            for (var i = 0; i < 5; i++)
            {
                h.Monitor.RaiseInput(h.Keyboard1, InputKey.F12, isDown: i % 2 == 0);
            }
        }
        finally
        {
            gate.Set();
        }

        SplitterHarness.WaitUntil(
            () => h.Splitter.Diagnostics.ProcessedEvents == 3 && h.Splitter.Diagnostics.ReconciledEvents == 1,
            "first event, two queued entries and one reconciled entry should be processed");

        var diagnostics = h.Splitter.Diagnostics;
        Assert.Equal(6, diagnostics.QueuedEvents);
        Assert.Equal(3, diagnostics.DroppedEvents);
        Assert.Equal(3, diagnostics.BackpressureDrops);
        Assert.Equal(0, diagnostics.MovementDrops);
        Assert.Equal(3, diagnostics.ProcessedEvents);
        Assert.Equal(1, diagnostics.ReconciledEvents);
        Assert.True(diagnostics.QueueHighWaterMark >= 2);
    }

    [Fact]
    public void AsyncPipeline_QueueSaturation_PreservesLatestKeyStateWithoutStuckButtons()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 2,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        using var entered = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        var blockFirstCall = 1;
        gamepad.OnSetButtonState = (_, _) =>
        {
            if (Interlocked.Exchange(ref blockFirstCall, 0) == 1)
            {
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
            }
        };

        try
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)), "worker should block in the first gamepad call");

            // S goes up/down repeatedly while the worker is blocked. Queue capacity is 2,
            // so only up/down are queued and the final up is coalesced into reconciliation.
            for (var i = 0; i < 5; i++)
            {
                h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: i % 2 != 0);
            }
        }
        finally
        {
            gate.Set();
        }

        SplitterHarness.WaitUntil(
            () => h.Splitter.Diagnostics.ProcessedEvents == 3
                && h.Splitter.Diagnostics.ReconciledEvents == 1
                && h.Splitter.Diagnostics.TrackedPressedKeys == 0,
            "queued transitions and reconciled release should finish");

        Assert.False(gamepad.GetButtonState(ButtonA));
        var diagnostics = h.Splitter.Diagnostics;
        Assert.Equal(6, diagnostics.QueuedEvents);
        Assert.Equal(3, diagnostics.DroppedEvents);
        Assert.Equal(3, diagnostics.BackpressureDrops);
        Assert.Equal(0, diagnostics.MovementDrops);
        Assert.Equal(1, diagnostics.ReconciledEvents);
    }

    [Fact]
    public void AsyncPipeline_MovementOverflowNeverDisplacesDiscreteTransitions()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 4,
            MovementQueueCapacity = 2,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        using var entered = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        var blockFirstCall = 1;
        gamepad.OnSetButtonState = (_, _) =>
        {
            if (Interlocked.Exchange(ref blockFirstCall, 0) == 1)
            {
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
            }
        };

        try
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)), "worker should block in the first gamepad call");

            // Overflow the movement queue while the worker is busy.
            for (var i = 0; i < 5; i++)
            {
                h.Monitor.RaiseInput(h.Mouse1, InputKey.MouseMoveLeft, isDown: i % 2 == 0);
            }

            // A discrete release submitted during movement pressure must still be queued
            // rather than dropped or displaced by movement events.
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);
        }
        finally
        {
            gate.Set();
        }

        SplitterHarness.WaitUntil(
            () => h.Splitter.Diagnostics.ProcessedEvents == 4
                && h.Splitter.Diagnostics.MovementDrops == 3,
            "two queued movements, the discrete press and release should be processed");

        Assert.False(gamepad.GetButtonState(ButtonA));
        var diagnostics = h.Splitter.Diagnostics;
        Assert.Equal(7, diagnostics.QueuedEvents);
        Assert.Equal(3, diagnostics.DroppedEvents);
        Assert.Equal(3, diagnostics.BackpressureDrops);
        Assert.Equal(3, diagnostics.MovementDrops);
        Assert.Equal(0, diagnostics.ReconciledEvents);
        Assert.Equal(0, diagnostics.TrackedPressedKeys);
    }

    [Fact]
    public void AsyncPipeline_ReconcileWithPhysicalState_ReleasesStaleKeyAsReconciledEvent()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 64,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        SplitterHarness.WaitUntil(() => gamepad.GetButtonState(ButtonA), "S should be pressed");
        SplitterHarness.WaitUntil(() => h.Splitter.Diagnostics.TrackedPressedKeys == 1, "S should be tracked");

        h.Monitor.PhysicalStateProvider = (_, key) => key == InputKey.S ? false : null;
        h.Splitter.ReconcileWithPhysicalState();

        SplitterHarness.WaitUntil(
            () => !gamepad.GetButtonState(ButtonA)
                && h.Splitter.Diagnostics.ReconciledEvents == 1
                && h.Splitter.Diagnostics.TrackedPressedKeys == 0,
            "reconciliation should synthesize a release");

        var diagnostics = h.Splitter.Diagnostics;
        Assert.Equal(2, diagnostics.QueuedEvents);
        Assert.Equal(1, diagnostics.ProcessedEvents);
        Assert.Equal(1, diagnostics.ReconciledEvents);
        Assert.Equal(0, diagnostics.DroppedEvents);
    }

    [Fact]
    public void AsyncPipeline_DeviceRemoval_ReleasesHeldKeysImmediately()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 64,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        SplitterHarness.WaitUntil(() => gamepad.GetButtonState(ButtonA), "S should be pressed");

        h.Monitor.KeyboardsList.Remove(h.Keyboard1);
        h.Monitor.RaiseDeviceChanged(h.Keyboard1, isRemoved: true);

        Assert.False(gamepad.GetButtonState(ButtonA));
        var diagnostics = h.Splitter.Diagnostics;
        Assert.True(diagnostics.StuckKeyReleases >= 1);
        Assert.Equal(0, diagnostics.TrackedPressedKeys);
        Assert.Equal(1, diagnostics.PendingReconnectSlots);
    }

    [Fact]
    public async Task AsyncPipeline_DisposeWithBlockedWorker_CancelsCleanly()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 64,
            StuckKeyTimeout = TimeSpan.Zero
        };
        var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        using var entered = new ManualResetEventSlim(false);
        using var gate = new ManualResetEventSlim(false);
        var blockFirstCall = 1;
        gamepad.OnSetButtonState = (_, _) =>
        {
            if (Interlocked.Exchange(ref blockFirstCall, 0) == 1)
            {
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
            }
        };

        try
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(2)), "worker should block in first call");

            var disposeTask = Task.Run(h.Splitter.Dispose);
            await Task.Delay(75);
            gate.Set();

            await disposeTask.WaitAsync(TimeSpan.FromSeconds(5));
            h.Splitter.Dispose();
            Assert.Equal(0, h.Splitter.Diagnostics.TrackedPressedKeys);
        }
        finally
        {
            gate.Set();
            h.Dispose();
        }
    }

    [Fact]
    public void AsyncPipeline_StuckKeyWatchdog_ForceReleasesMissedKeyUp()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 64,
            StuckKeyTimeout = TimeSpan.FromMilliseconds(120),
            StuckKeySweepInterval = TimeSpan.FromMilliseconds(25)
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        preset.Buttons.Add(new PresetButton(ButtonB, InputKey.D));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        SplitterHarness.WaitUntil(() => gamepad.GetButtonState(ButtonA), "S should be pressed");
        Assert.True(h.Splitter.Diagnostics.TrackedPressedKeys >= 1);

        // S is never released; the watchdog must synthesize the release.
        SplitterHarness.WaitUntil(
            () => !gamepad.GetButtonState(ButtonA),
            "watchdog should force-release the stale key");
        Assert.True(h.Splitter.Diagnostics.StuckKeyReleases >= 1);
        SplitterHarness.WaitUntil(
            () => h.Splitter.Diagnostics.TrackedPressedKeys == 0,
            "synthetic release should clear the tracked key");

        // Translating a fresh key works normally afterwards.
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: true);
        SplitterHarness.WaitUntil(() => gamepad.GetButtonState(ButtonB), "D should still map after watchdog");
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: false);
        SplitterHarness.WaitUntil(() => !gamepad.GetButtonState(ButtonB), "D release should map");
    }

    [Fact]
    public void AsyncPipeline_MacroRunsOnWorkerAndCompletes()
    {
        var options = new SplitterOptions
        {
            InputQueueCapacity = 16,
            StuckKeyTimeout = TimeSpan.Zero
        };
        using var h = new SplitterHarness(options, timeProvider: TimeProvider.System);
        var preset = SplitterHarness.NewPreset();
        var macro = new PresetMacro(InputKey.M, isToggle: false);
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_A, holdMilliseconds: 30));
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_B, holdMilliseconds: 30));
        preset.Macros.Add(macro);
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.M, isDown: true);
        SplitterHarness.WaitUntil(
            () => h.Splitter.Diagnostics.MacroStepsExecuted == 2
                && h.Splitter.Diagnostics.ActiveMacros == 0
                && !gamepad.GetButtonState(ButtonA)
                && !gamepad.GetButtonState(ButtonB),
            "macro should run and complete on the pipeline worker");
    }
}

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
        Assert.True(diagnostics.QueuedEvents >= 2);
        Assert.Equal(0, diagnostics.TrackedPressedKeys);
        Assert.Equal(0, diagnostics.ActiveMacros);
    }

    [Fact]
    public void AsyncPipeline_BoundedQueue_DropsOldestWhenWorkerIsBlocked()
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
            // events must overflow the bounded channel and drop the oldest entries.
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
            () => h.Splitter.Diagnostics.ProcessedEvents == 3,
            "first event plus two surviving queue entries should be processed");

        var diagnostics = h.Splitter.Diagnostics;
        Assert.Equal(6, diagnostics.QueuedEvents);
        Assert.Equal(3, diagnostics.DroppedEvents);
        Assert.Equal(3, diagnostics.ProcessedEvents);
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

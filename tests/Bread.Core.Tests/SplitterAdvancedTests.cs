namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Preset;
using Bread.Core.Translation;

public class SplitterAdvancedTests
{
    private const uint ButtonA = (uint)XboxButton.A;
    private const uint ButtonB = (uint)XboxButton.B;
    private const uint ButtonX = (uint)XboxButton.X;
    private const uint AxisX = (uint)XboxAxis.X;

    private static Preset CreateAxisPreset(SocdMode mode)
    {
        var preset = SplitterHarness.NewPreset("axis");
        preset.SocdMode = mode;
        preset.Axes.Add(new PresetAxis(AxisX, (short)XboxAxisPosition.Min, InputKey.Left));
        preset.Axes.Add(new PresetAxis(AxisX, (short)XboxAxisPosition.Max, InputKey.Right));
        return preset;
    }

    private static Preset CreateDpadPreset(SocdMode mode)
    {
        var preset = SplitterHarness.NewPreset("dpad");
        preset.SocdMode = mode;
        preset.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Up, InputKey.Up));
        preset.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Down, InputKey.Down));
        preset.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Left, InputKey.Left));
        preset.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Right, InputKey.Right));
        return preset;
    }

    [Fact]
    public void AxisSocd_Neutral_CancelsOpposingDirectionsAndRestoresOnRelease()
    {
        using var h = new SplitterHarness();
        var gamepad = h.AddSlotAndStart(CreateAxisPreset(SocdMode.Neutral));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void AxisSocd_LastInputWins_NewestDirectionWinsAndOlderResumes()
    {
        using var h = new SplitterHarness();
        var gamepad = h.AddSlotAndStart(CreateAxisPreset(SocdMode.LastInputWins));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void AxisSocd_FirstInputWins_FirstDirectionWinsUntilReleased()
    {
        using var h = new SplitterHarness();
        var gamepad = h.AddSlotAndStart(CreateAxisPreset(SocdMode.FirstInputWins));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void AxisSocd_AppliesToCustomAxisBindings()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset("custom-axis");
        preset.SocdMode = SocdMode.Neutral;
        preset.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Axis_X_Min, InputKey.Left));
        preset.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Axis_X_Max, InputKey.Right));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void DpadSocd_Neutral_CleansBothAxesAndSupportsDiagonals()
    {
        using var h = new SplitterHarness();
        var gamepad = h.AddSlotAndStart(CreateDpadPreset(SocdMode.Neutral));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((int)XboxDpadDirection.Right, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Up, isDown: true);
        Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal(
            (int)(XboxDpadDirection.Left | XboxDpadDirection.Up),
            gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Up, isDown: false);
        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());
    }

    [Fact]
    public void DpadSocd_LastInputWins_NewestCardinalWins()
    {
        using var h = new SplitterHarness();
        var gamepad = h.AddSlotAndStart(CreateDpadPreset(SocdMode.LastInputWins));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((int)XboxDpadDirection.Right, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((int)XboxDpadDirection.Right, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());
    }

    [Fact]
    public void StuckKeyWatchdog_SynchronousMode_ReleasesAfterTimeout()
    {
        var time = new FakeTimeProvider();
        using var h = new SplitterHarness(timeProvider: time);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));

        // Simulate the missed key-up: no event ever arrives for S.
        time.UtcNow = time.UtcNow.AddSeconds(11);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.F12, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.F12, isDown: false);

        Assert.False(gamepad.GetButtonState(ButtonA));
        Assert.Equal(1, h.Splitter.Diagnostics.StuckKeyReleases);
        Assert.Equal(0, h.Splitter.Diagnostics.TrackedPressedKeys);
    }

    [Fact]
    public void StuckKeyWatchdog_RespectsPhysicalKeyState()
    {
        var time = new FakeTimeProvider();
        using var h = new SplitterHarness(timeProvider: time);
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        preset.Buttons.Add(new PresetButton(ButtonB, InputKey.D));
        var gamepad = h.AddSlotAndStart(preset);

        bool? physicallyDown = true;
        h.Monitor.PhysicalStateProvider = (_, key) => key == InputKey.S ? physicallyDown : null;

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));

        // Long hold that is still physically down must never be force-released.
        time.UtcNow = time.UtcNow.AddSeconds(60);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));
        Assert.True(gamepad.GetButtonState(ButtonB));
        Assert.Equal(0, h.Splitter.Diagnostics.StuckKeyReleases);

        // Once the key is physically up the watchdog releases it on the next event,
        // even if the missed key-up never arrived.
        physicallyDown = false;
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: false);
        Assert.False(gamepad.GetButtonState(ButtonA));
        Assert.Equal(1, h.Splitter.Diagnostics.StuckKeyReleases);
    }

    [Fact]
    public void DeviceReplug_AutoReplugsGamepadAndResumesTranslation()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);
        Assert.Equal(1, gamepad.PlugInCallCount);

        h.Monitor.KeyboardsList.Remove(h.Keyboard1);
        h.Monitor.RaiseDeviceChanged(h.Keyboard1, isRemoved: true);

        Assert.Equal(SlotInvalidationReason.Keyboard_Unplugged, h.Slots[0].InvalidateReason);
        Assert.False(gamepad.IsOwned);
        Assert.Equal(1, h.Splitter.Diagnostics.PendingReconnectSlots);

        h.Monitor.KeyboardsList.Add(h.Keyboard1);
        h.Monitor.RaiseDeviceChanged(h.Keyboard1, isRemoved: false);

        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
        Assert.True(gamepad.IsOwned);
        Assert.Equal(2, gamepad.PlugInCallCount);
        Assert.Equal(0, h.Splitter.Diagnostics.PendingReconnectSlots);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));
    }

    [Fact]
    public void DeviceReplug_WaitsForAllAssignedDevicesBeforeReplugging()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.KeyboardsList.Remove(h.Keyboard1);
        h.Monitor.MiceList.Remove(h.Mouse1);
        h.Monitor.RaiseDeviceChanged(h.Keyboard1, isRemoved: true);
        h.Monitor.RaiseDeviceChanged(h.Mouse1, isRemoved: true);

        Assert.Equal(SlotInvalidationReason.Mouse_Unplugged, h.Slots[0].InvalidateReason);
        Assert.Equal(2, h.Splitter.Diagnostics.PendingReconnectSlots);

        h.Monitor.KeyboardsList.Add(h.Keyboard1);
        h.Monitor.RaiseDeviceChanged(h.Keyboard1, isRemoved: false);
        Assert.False(gamepad.IsOwned);
        Assert.Equal(1, gamepad.PlugInCallCount);
        Assert.Equal(1, h.Splitter.Diagnostics.PendingReconnectSlots);

        h.Monitor.MiceList.Add(h.Mouse1);
        h.Monitor.RaiseDeviceChanged(h.Mouse1, isRemoved: false);
        Assert.True(gamepad.IsOwned);
        Assert.Equal(2, gamepad.PlugInCallCount);
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
        Assert.Equal(0, h.Splitter.Diagnostics.PendingReconnectSlots);
    }

    [Fact]
    public void Toggle_FlipsButtonOnEachPressAndReservesKey()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonB, InputKey.S));
        preset.Toggles.Add(new PresetToggle(ButtonA, InputKey.S));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));
        Assert.False(gamepad.GetButtonState(ButtonB));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);
        Assert.True(gamepad.GetButtonState(ButtonA));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        Assert.False(gamepad.GetButtonState(ButtonA));
        Assert.False(gamepad.GetButtonState(ButtonB));
    }

    [Fact]
    public void Chord_ActivatesOnlyWhileAllKeysHeldAndReservesKeys()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonX, InputKey.Q));
        preset.Chords.Add(new PresetChord(ButtonB, InputKey.LeftControl, InputKey.Q));
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Q, isDown: true);
        Assert.False(gamepad.GetButtonState(ButtonB));
        Assert.False(gamepad.GetButtonState(ButtonX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Q, isDown: false);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: true);
        Assert.False(gamepad.GetButtonState(ButtonB));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Q, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonB));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: false);
        Assert.False(gamepad.GetButtonState(ButtonB));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Q, isDown: true);
        Assert.False(gamepad.GetButtonState(ButtonB));
        Assert.False(gamepad.GetButtonState(ButtonX));
    }

    [Fact]
    public void Macro_PlaysStepsInOrderAndReservesTriggerKey()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonX, InputKey.M));
        var macro = new PresetMacro(InputKey.M, isToggle: false);
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_A, holdMilliseconds: 80));
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_B, holdMilliseconds: 80, delayMilliseconds: 10));
        preset.Macros.Add(macro);
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.M, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));
        Assert.False(gamepad.GetButtonState(ButtonX));

        SplitterHarness.WaitUntil(() => gamepad.GetButtonState(ButtonB), "macro should reach its second step");
        Assert.False(gamepad.GetButtonState(ButtonA));

        SplitterHarness.WaitUntil(
            () => !gamepad.GetButtonState(ButtonB) && h.Splitter.Diagnostics.ActiveMacros == 0,
            "macro should finish and release its last step");

        Assert.Equal(2, h.Splitter.Diagnostics.MacroStepsExecuted);
        Assert.False(gamepad.GetButtonState(ButtonX));
    }

    [Fact]
    public void ToggleMacro_CancelsOnSecondKeyPress()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        var macro = new PresetMacro(InputKey.M, isToggle: true);
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_A, holdMilliseconds: 5000));
        preset.Macros.Add(macro);
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.M, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));
        Assert.Equal(1, h.Splitter.Diagnostics.ActiveMacros);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.M, isDown: false);
        Assert.True(gamepad.GetButtonState(ButtonA));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.M, isDown: true);
        SplitterHarness.WaitUntil(
            () => !gamepad.GetButtonState(ButtonA) && h.Splitter.Diagnostics.ActiveMacros == 0,
            "toggle macro should cancel and release its active step");
    }

    [Fact]
    public void Macro_IsCancelledWhenEmulationStops()
    {
        using var h = new SplitterHarness();
        var preset = SplitterHarness.NewPreset();
        var macro = new PresetMacro(InputKey.M, isToggle: false);
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_A, holdMilliseconds: 5000));
        preset.Macros.Add(macro);
        var gamepad = h.AddSlotAndStart(preset);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.M, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));

        h.Emulation.Stop();

        SplitterHarness.WaitUntil(
            () => h.Splitter.Diagnostics.ActiveMacros == 0,
            "macro should be cancelled when emulation stops");
        Assert.False(gamepad.GetButtonState(ButtonA));
    }
}

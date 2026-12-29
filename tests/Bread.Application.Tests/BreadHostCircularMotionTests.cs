namespace Bread.Application.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;
using Bread.Core.Profiles;
using Bread.Core.Translation;

public class BreadHostCircularMotionTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static BreadHostOptions SynchronousOptions(HostFixture fixture, int initialSlots = 1) => new()
    {
        PresetsFilePath = fixture.Temp.File("splitter_presets.xml"),
        GameProfilesFilePath = fixture.Temp.File("game_profiles.yaml"),
        MappingProfilesFilePath = fixture.Temp.File("mapping_profiles.json"),
        SplitterOptions = new SplitterOptions { Mode = ProcessingMode.Synchronous },
        EmulationManagerOptions = new EmulationManagerOptions
        {
            SuggestInputDevicesForNewSlots = true,
            MinimumStartStopInterval = TimeSpan.Zero
        },
        InitialSlotCount = initialSlots,
        DefaultPresetName = "default",
        GameProfilePollInterval = TimeSpan.FromSeconds(2)
    };

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static Preset AxisPreset(string name = "axis", bool circular = false)
    {
        var preset = new Preset { Name = name };
        preset.Axes.Add(new PresetAxis((uint)XboxAxis.X, (short)XboxAxisPosition.Max, InputKey.D));
        preset.Axes.Add(new PresetAxis((uint)XboxAxis.Y, (short)XboxAxisPosition.Max, InputKey.W));
        if (circular)
        {
            preset.CircularMotion.LeftStick.Enabled = true;
        }

        return preset;
    }

    private static void ZeroDeadzone(BreadHost host)
    {
        host.ActiveMappingProfile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
        };
    }

    private static ManualTimer AnalogTimer(HostFixture fixture) =>
        Assert.Single(fixture.Time.ActiveTimers, timer => timer.Period == TimeSpan.FromMilliseconds(8));

    [Fact]
    public void PresetAxis_WithCircularMotionOff_PublishesImmediatelyThroughAnalogRuntime()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset();
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);

        Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.False(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);
        Assert.Equal(AnalogSourceKind.Keyboard, host.AnalogRuntime.LastFrame.Motion.LeftStick.Owner);

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: false);

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
    }

    [Fact]
    public void PresetAxis_WithCircularMotionOn_StartsAtCenterAndCompletesOverTime()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var timer = AnalogTimer(fixture);

        // Warm the input path so JIT compilation does not consume the 60 ms radial window.
        fixture.Monitor.RaiseInput(keyboard, InputKey.F12, isDown: true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F12, isDown: false);
        fixture.Time.Timestamp = Stopwatch.GetTimestamp();

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);

        // A circular transition starts from center; the first frame does not jump to full.
        Assert.InRange(gamepad.GetAxisState((uint)XboxAxis.X), 0, 8000);
        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.True(state.Enabled);
        Assert.True(state.EffectiveEnabled);
        Assert.True(state.Transitioning);

        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();

        Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.False(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);

        // Releasing the only direction key radially returns to center over time as well.
        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: false);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);
        Assert.True(gamepad.GetAxisState((uint)XboxAxis.X) > 0);

        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
    }

    [Fact]
    public void PresetFullRotation_IsTriggeredByBindingWhileCircularMotionIsOff()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset();
        preset.FullRotations.Add(new PresetFullRotation(
            AnalogStickId.Left,
            FullRotationDirection.Clockwise,
            InputKey.Q));
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var timer = AnalogTimer(fixture);

        // Warm the input path so JIT compilation does not skew the measured angles.
        fixture.Monitor.RaiseInput(keyboard, InputKey.F12, isDown: true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F12, isDown: false);
        fixture.Time.Timestamp = Stopwatch.GetTimestamp();

        fixture.Monitor.RaiseInput(keyboard, InputKey.Q, isDown: true);

        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Enabled);
        Assert.True(state.Rotating);

        // Clockwise from a full-radius right start goes down at the quarter turn.
        fixture.Time.Advance(TimeSpan.FromMilliseconds(61));
        timer.Fire();
        Assert.InRange(gamepad.GetAxisState((uint)XboxAxis.X), -3000, 3000);
        Assert.True(gamepad.GetAxisState((uint)XboxAxis.Y) < -32000);

        // Half a turn at 120 ms reaches left; the full turn at 240 ms returns to the start.
        fixture.Time.Advance(TimeSpan.FromMilliseconds(61));
        timer.Fire();
        Assert.True(gamepad.GetAxisState((uint)XboxAxis.X) < -32000);
        Assert.InRange(gamepad.GetAxisState((uint)XboxAxis.Y), -3000, 3000);

        // Just before the turn completes the stick is back on the right side.
        fixture.Time.Advance(TimeSpan.FromMilliseconds(110));
        timer.Fire();
        Assert.True(gamepad.GetAxisState((uint)XboxAxis.X) > 30000);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Rotating);

        // With circular motion Off and no held direction, completion centres immediately.
        fixture.Time.Advance(TimeSpan.FromMilliseconds(20));
        timer.Fire();
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.False(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Rotating);
    }

    [Fact]
    public void MappingFullRotation_TargetIsRoutedToAnalogRuntime()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        ZeroDeadzone(host);
        host.ActiveMappingProfile.AddOrUpdate(new InputMapping(
            "rotate-left-cw",
            KeyId(InputKey.Q),
            new TargetAction(TargetActionType.VirtualGamepadFullRotation, 1, "Rotate")
            {
                SemanticId = "Pad.LeftStickRotateClockwise",
            },
            MappingDirection.KeyboardToGamepad));
        host.StartEmulation();

        host.InputStateStore.UpdateKeyboard(KeyId(InputKey.Q), true);

        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.True(state.Rotating);
        Assert.Equal(AnalogSourceKind.Keyboard, host.AnalogRuntime.LastFrame.Motion.LeftStick.Owner);
    }

    [Fact]
    public void StopEmulation_CancelsTransitionAndCentersStick()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var timer = Assert.Single(fixture.Time.ActiveTimers, t => t.Period == TimeSpan.FromMilliseconds(8));
        fixture.Time.Timestamp = Stopwatch.GetTimestamp();

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.X));
        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: false);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);

        host.StopEmulation();

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.False(state.Rotating);
        Assert.Equal(0, state.RequestedX);
        Assert.Equal(0, state.EmittedX);
        Assert.Equal(0, state.EmittedY);
    }

    [Fact]
    public void InputDeviceDisconnect_CancelsTransitionAndCentersStick()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];
        Assert.Same(keyboard, Assert.Single(host.EmulationManager.Slots).Keyboard);

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);

        fixture.Monitor.RaiseDeviceChanged(keyboard, isRemoved: true);

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.Equal(0, state.RequestedX);
        Assert.Equal(0, state.EmittedX);
    }

    [Fact]
    public void GameProfileChange_CancelsTransitionAndCentersStick()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);

        host.ApplyGameProfile(new GameProfile { Name = "Another Game" });

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.Equal(0, state.RequestedX);
        Assert.Equal(0, state.EmittedX);
    }

    [Fact]
    public void PresetChange_CancelsTransitionAndCentersStick()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var first = AxisPreset("first", circular: true);
        var second = AxisPreset("second", circular: false);
        host.PresetManager.AddPreset(first);
        host.PresetManager.AddPreset(second);
        host.SelectPresetForAllSlots(first);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);

        host.SelectPresetForSlot(1, second);

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.False(state.Enabled);
        Assert.Equal(0, state.RequestedX);
        Assert.Equal(0, state.EmittedX);
    }

    [Fact]
    public void Dispose_CancelsTransitionAndCentersStick()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        Assert.True(host.AnalogRuntime.GetCircularState(AnalogStickId.Left).Transitioning);

        host.Dispose();

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
        var state = host.AnalogRuntime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.False(state.Rotating);
        Assert.Equal(0, state.RequestedX);
        Assert.Equal(0, state.EmittedX);
    }

    [Fact]
    public void PresetAxis_WithEnableKeyHeld_GatesCircularMotionUntilPhysicalKeyIsPressed()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        preset.CircularMotion.LeftStick.EnableKey = InputKey.LeftAlt;
        preset.CircularMotion.LeftStick.EnableKeyMode = CircularEnableMode.Held;
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var timer = AnalogTimer(fixture);

        // Enable key released: gate is closed and the stick moves immediately (Off behavior).
        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        var closed = host.GetSlotCircularState(1, AnalogStickId.Left);
        Assert.True(closed.Enabled);
        Assert.False(closed.GateOpen);
        Assert.False(closed.EffectiveEnabled);
        Assert.False(closed.Transitioning);
        Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.X));

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: false);
        fixture.Monitor.RaiseInput(keyboard, InputKey.LeftAlt, isDown: true);
        var open = host.GetSlotCircularState(1, AnalogStickId.Left);
        Assert.True(open.GateOpen);
        Assert.True(open.EffectiveEnabled);

        // Now circular motion engages and the transition starts from center.
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, isDown: true);
        Assert.True(host.GetSlotCircularState(1, AnalogStickId.Left).Transitioning);
        Assert.InRange(gamepad.GetAxisState((uint)XboxAxis.Y), 0, 8000);

        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.False(host.GetSlotCircularState(1, AnalogStickId.Left).Transitioning);

        // Releasing the enable key closes the gate again.
        fixture.Monitor.RaiseInput(keyboard, InputKey.LeftAlt, isDown: false);
        Assert.False(host.GetSlotCircularState(1, AnalogStickId.Left).GateOpen);
    }

    [Fact]
    public void CircularDiagnostics_AreOnlyRecordedWhenOptedIn()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture));
        var preset = AxisPreset(circular: true);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        ZeroDeadzone(host);
        host.StartEmulation();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var timer = AnalogTimer(fixture);

        fixture.Monitor.RaiseInput(keyboard, InputKey.D, isDown: true);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        Assert.Empty(host.AnalogRuntime.GetCircularDiagnostics());

        host.SetCircularDiagnosticsEnabled(true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, isDown: true);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        var entries = host.AnalogRuntime.GetCircularDiagnostics();
        Assert.NotEmpty(entries);
        Assert.Contains(entries, entry =>
            entry.Stick == AnalogStickId.Left
            && entry.RequestedX > 0.7
            && entry.RequestedY > 0.7
            && entry.EmittedX > 0.7
            && entry.EmittedY > 0.7);

        host.SetCircularDiagnosticsEnabled(false);
        host.AnalogRuntime.ClearCircularDiagnostics();
        fixture.Monitor.RaiseInput(keyboard, InputKey.W, isDown: false);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        Assert.Empty(host.AnalogRuntime.GetCircularDiagnostics());
    }

    [Fact]
    public void GetSlotCircularState_ReflectsPresetSettingsForInactiveSlots()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(SynchronousOptions(fixture, initialSlots: 2));
        var enabledPreset = AxisPreset("enabled", circular: true);
        var offPreset = new Preset { Name = "off" };
        offPreset.CircularMotion.RightStick.Enabled = true;
        host.PresetManager.AddPreset(enabledPreset);
        host.PresetManager.AddPreset(offPreset);
        host.SelectPresetForSlot(2, offPreset);
        host.SelectPresetForSlot(1, enabledPreset);

        var firstLeft = host.GetSlotCircularState(1, AnalogStickId.Left);
        Assert.True(firstLeft.Enabled);
        Assert.True(firstLeft.GateOpen);
        var firstRight = host.GetSlotCircularState(1, AnalogStickId.Right);
        Assert.False(firstRight.Enabled);

        var secondLeft = host.GetSlotCircularState(2, AnalogStickId.Left);
        Assert.False(secondLeft.Enabled);
        Assert.False(secondLeft.Transitioning);
        var secondRight = host.GetSlotCircularState(2, AnalogStickId.Right);
        Assert.True(secondRight.Enabled);
        Assert.True(secondRight.GateOpen);
    }
}

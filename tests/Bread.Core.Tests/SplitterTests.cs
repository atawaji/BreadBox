namespace Bread.Core.Tests;

using System.Collections.ObjectModel;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;
using Bread.Core.Translation;

public class SplitterTests
{
    private const uint ButtonA = (uint)XboxButton.A;
    private const uint ButtonB = (uint)XboxButton.B;
    private const uint LeftTrigger = (uint)XboxTrigger.Left;
    private const uint AxisX = (uint)XboxAxis.X;

    private sealed class Harness : IDisposable
    {
        public Harness(bool withMouse = true)
        {
            Monitor.KeyboardsList.Add(Keyboard1);
            if (withMouse)
            {
                Monitor.MiceList.Add(Mouse1);
            }

            Input = new InputManager(Monitor);
            Emulation = new EmulationManager(
                Slots,
                userIndex =>
                {
                    var gamepad = new FakeVirtualGamepad(userIndex);
                    return gamepad;
                },
                Input,
                xinputBus: null,
                options: new EmulationManagerOptions { SuggestInputDevicesForNewSlots = true },
                timeProvider: Time);

            Splitter = new Splitter(
                Input,
                Emulation,
                options: new SplitterOptions { Mode = ProcessingMode.Synchronous },
                timeProvider: Time);
        }

        public FakeInputMonitor Monitor { get; } = new();

        public InputManager Input { get; }

        public FakeTimeProvider Time { get; } = new();

        public ObservableCollection<IEmulationSlot> Slots { get; } = new();

        public EmulationManager Emulation { get; }

        public Splitter Splitter { get; }

        public Keyboard Keyboard1 { get; } = TestDevices.CreateKeyboard(1);

        public Keyboard Keyboard2 { get; } = TestDevices.CreateKeyboard(2);

        public Mouse Mouse1 { get; } = TestDevices.CreateMouse(11);

        public Mouse Mouse2 { get; } = TestDevices.CreateMouse(12);

        public FakeVirtualGamepad Gamepad(int slotIndex) => Assert.IsType<FakeVirtualGamepad>(Slots[slotIndex].Gamepad);

        public void AddSlotAndStart(Preset preset)
        {
            Emulation.ChangeSlotsCountBy(1);
            Slots[^1].Preset = preset;
            Emulation.Start(forced: true);
        }

        public void Dispose()
        {
            Splitter.Dispose();
            Emulation.Dispose();
            Input.Dispose();
        }
    }

    private static Preset NewPreset(string name = "test") => new() { Name = name };

    [Fact]
    public void Button_KeyDownAndKeyUp_UpdateGamepad_AndInputIsSuppressed()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);
        Assert.True(h.Splitter.ShouldBlockKeyboards);
        Assert.False(h.Splitter.ShouldBlockMice);
        Assert.Contains(h.Slots[0].Keyboard, h.Splitter.AssignedInputDevices);
        Assert.Contains(h.Slots[0].Mouse, h.Splitter.AssignedInputDevices);

        var handledDown = h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);

        Assert.True(handledDown);
        Assert.True(gamepad.GetButtonState(ButtonA));

        var handledUp = h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);

        Assert.True(handledUp);
        Assert.False(gamepad.GetButtonState(ButtonA));
    }

    [Fact]
    public void UnmappedAssignedKey_IsStillSuppressed_WhenBlockingEnabled()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        var handled = h.Monitor.RaiseInput(h.Keyboard1, InputKey.F12, isDown: true);

        Assert.True(handled);
        Assert.Equal(new[] { "PlugIn" }, gamepad.Calls);
    }

    [Fact]
    public void BlockingFlags_ControlSuppressionAndCanBeToggledViaProperty()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);

        h.Splitter.ShouldBlockKeyboards = false;

        // Keyboard suppression off still translates input.
        Assert.False(h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true));
        Assert.True(h.Gamepad(0).GetButtonState(ButtonA));
        Assert.False(h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false));
        Assert.False(h.Gamepad(0).GetButtonState(ButtonA));

        // Mouse blocking is off by default.
        Assert.False(h.Monitor.RaiseInput(h.Mouse1, InputKey.MouseLeftButton, isDown: true));
        h.Splitter.ShouldBlockMice = true;
        Assert.True(h.Monitor.RaiseInput(h.Mouse1, InputKey.MouseLeftButton, isDown: false));

        // Turning keyboard blocking back on suppresses strokes again.
        h.Splitter.ShouldBlockKeyboards = true;
        Assert.True(h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true));
        Assert.True(h.Gamepad(0).GetButtonState(ButtonA));
    }

    [Fact]
    public void UnassignedDevice_IsNeitherSuppressedNorTranslated()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        // Slot 0 uses the first keyboard and first mouse; these are not assigned to any slot.
        var handledKeyboard = h.Monitor.RaiseInput(h.Keyboard2, InputKey.S, isDown: true);
        var handledMouse = h.Monitor.RaiseInput(h.Mouse2, InputKey.MouseLeftButton, isDown: true);

        Assert.False(handledKeyboard);
        Assert.False(handledMouse);
        Assert.Equal(new[] { "PlugIn" }, gamepad.Calls);
    }

    [Fact]
    public void Input_WhenEmulationNotStarted_IsNotHandledOrTranslated()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.Emulation.ChangeSlotsCountBy(1);
        h.Slots[0].Preset = preset;
        var gamepad = h.Gamepad(0);

        var handled = h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);

        Assert.False(handled);
        Assert.Empty(gamepad.Calls);
        Assert.Empty(h.Splitter.AssignedInputDevices);
    }

    [Fact]
    public void Stop_ClearsAssignedDevices_SoInputIsNoLongerSuppressed()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        Assert.NotEmpty(h.Splitter.AssignedInputDevices);

        h.Emulation.Stop();

        Assert.Empty(h.Splitter.AssignedInputDevices);
        Assert.False(h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true));
    }

    [Fact]
    public void MultipleKeysForSameButton_KeepButtonPressedUntilAllReleased_CustomBindingIncluded()
    {
        using var h = new Harness();
        var preset = NewPreset();
        // Direct binding S and custom function Button_A bound to D both target Xbox button A.
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        preset.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Button_A, InputKey.D));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: true);
        Assert.True(gamepad.GetButtonState(ButtonA));

        // Releasing S while D is still held must keep the button pressed.
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);
        Assert.True(gamepad.GetButtonState(ButtonA));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: false);
        Assert.False(gamepad.GetButtonState(ButtonA));

        // Only one press and one release should reach the gamepad.
        Assert.Equal(2, gamepad.Calls.Count(x => x.StartsWith($"Button({ButtonA})", StringComparison.Ordinal)));
    }

    [Fact]
    public void Trigger_MapsKeyPressToFullValueAndReleaseToZero_IncludingCustomTrigger()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Left_Trigger, InputKey.F));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.F, isDown: true);
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState(LeftTrigger));

        // Repeated key down does not issue a redundant call.
        var callsBefore = gamepad.Calls.Count;
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.F, isDown: true);
        Assert.Equal(callsBefore, gamepad.Calls.Count);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.F, isDown: false);
        Assert.Equal(byte.MinValue, gamepad.GetTriggerState(LeftTrigger));
    }

    [Fact]
    public void Axis_OpposingKeys_BehaveLikeLegacyStateMachine()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Axes.Add(new PresetAxis(AxisX, (short)XboxAxisPosition.Min, InputKey.Left));
        preset.Axes.Add(new PresetAxis(AxisX, (short)XboxAxisPosition.Max, InputKey.Right));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        // Single press and release centers the axis.
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));

        // Pressing Left then Right ends at Max; releasing Left keeps Max until Right is released.
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));

        var callsBefore = gamepad.Calls.Count;
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));
        Assert.Equal(callsBefore, gamepad.Calls.Count);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));

        // Pressing Right then Left makes Left win; releasing Right keeps Min while Left is held.
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));

        callsBefore = gamepad.Calls.Count;
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState(AxisX));
        Assert.Equal(callsBefore, gamepad.Calls.Count);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Left, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void Axis_CustomFunctionWithMultipleKeys_WaitsForAllKeysBeforeCentering()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Axes.Add(new PresetAxis(AxisX, (short)XboxAxisPosition.Max, InputKey.D));
        preset.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Axis_X_Max, InputKey.Right));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: true);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.D, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState(AxisX));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Right, isDown: false);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void Dpad_CombinesDirectionFlags_ForDirectAndCustomBindings()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Up, InputKey.I));
        preset.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Dpad_Down, InputKey.K));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.I, isDown: true);
        Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.K, isDown: true);
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Down), gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.I, isDown: false);
        Assert.Equal((int)XboxDpadDirection.Down, gamepad.GetDpadState());

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.K, isDown: false);
        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());
    }

    [Fact]
    public void TwoSlotsTranslateInputOnlyForMatchingDevice()
    {
        using var h = new Harness();
        h.Monitor.KeyboardsList.Add(h.Keyboard2);
        h.Monitor.RaiseDeviceChanged(h.Keyboard2, isRemoved: false);

        var slot1Preset = NewPreset("one");
        slot1Preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        var slot2Preset = NewPreset("two");
        slot2Preset.Buttons.Add(new PresetButton(ButtonB, InputKey.S));

        h.Emulation.ChangeSlotsCountBy(2);
        Assert.Equal(2, h.Slots.Count);
        h.Slots[0].Preset = slot1Preset;
        h.Slots[1].Preset = slot2Preset;
        Assert.Same(h.Keyboard1, h.Slots[0].Keyboard);
        Assert.Same(h.Keyboard2, h.Slots[1].Keyboard);
        h.Emulation.Start(forced: true);

        var gamepad1 = h.Gamepad(0);
        var gamepad2 = h.Gamepad(1);

        Assert.True(h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true));
        Assert.True(gamepad1.GetButtonState(ButtonA));
        Assert.False(gamepad2.GetButtonState(ButtonB));

        Assert.True(h.Monitor.RaiseInput(h.Keyboard2, InputKey.S, isDown: true));
        Assert.True(gamepad2.GetButtonState(ButtonB));
        Assert.True(gamepad1.GetButtonState(ButtonA));

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);
        Assert.False(gamepad1.GetButtonState(ButtonA));
        Assert.True(gamepad2.GetButtonState(ButtonB));
    }

    [Fact]
    public void UnpluggedGamepad_IsNotTranslated_ButMappedKeyIsStillSuppressed()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        // A disconnected controller clears IsOwned without stopping emulation.
        gamepad.IsOwned = false;

        var handled = h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true);

        Assert.True(handled);
        Assert.Equal(new[] { "PlugIn" }, gamepad.Calls);
    }

    [Fact]
    public void DeviceRemoval_InvalidatesSlotAndUnplugsGamepadNonForcibly()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);

        h.Monitor.KeyboardsList.Remove(h.Keyboard1);
        h.Monitor.RaiseDeviceChanged(h.Keyboard1, isRemoved: true);

        Assert.Equal(SlotInvalidationReason.Keyboard_Unplugged, h.Slots[0].InvalidateReason);
        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.False(gamepad.LastUnplugWasForced);
        Assert.False(gamepad.IsOwned);
        Assert.True(h.Emulation.IsEmulationStarted);
    }

    [Fact]
    public void MouseRemoval_InvalidatesSlotWithMouseUnplugged()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.MiceList.Remove(h.Mouse1);
        h.Monitor.RaiseDeviceChanged(h.Mouse1, isRemoved: true);

        Assert.Equal(SlotInvalidationReason.Mouse_Unplugged, h.Slots[0].InvalidateReason);
        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.False(gamepad.LastUnplugWasForced);
    }

    [Fact]
    public void DeviceAttached_DoesNotInvalidateOrUnplugSlots()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.RaiseDeviceChanged(h.Keyboard2, isRemoved: false);

        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
        Assert.Equal(0, gamepad.UnplugCallCount);
        // Newly attached devices are not assigned automatically while running.
        Assert.DoesNotContain(h.Keyboard2, h.Splitter.AssignedInputDevices);
    }

    [Fact]
    public void EmergencyStop_StopsEmulationAndClearsAssignedDevices()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftAlt, isDown: true);
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.Delete, isDown: true);

        Assert.False(h.Emulation.IsEmulationStarted);
        Assert.Empty(h.Splitter.AssignedInputDevices);
        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.True(gamepad.LastUnplugWasForced);
    }

    [Fact]
    public void EmergencyLeftAndRight_ToggleBlockingFlags()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);

        for (var i = 0; i < 5; i++)
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: true);
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: false);
        }

        Assert.False(h.Splitter.ShouldBlockKeyboards);
        Assert.False(h.Splitter.ShouldBlockMice);

        for (var i = 0; i < 5; i++)
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.RightControl, isDown: true);
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.RightControl, isDown: false);
        }

        Assert.False(h.Splitter.ShouldBlockKeyboards);
        Assert.True(h.Splitter.ShouldBlockMice);

        for (var i = 0; i < 5; i++)
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: true);
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: false);
        }

        Assert.True(h.Splitter.ShouldBlockKeyboards);
    }

    [Fact]
    public void Dispose_DetachesFromInputAndEmulationEvents_AndIsIdempotent()
    {
        using var h = new Harness();
        var preset = NewPreset();
        preset.Buttons.Add(new PresetButton(ButtonA, InputKey.S));
        h.AddSlotAndStart(preset);
        var gamepad = h.Gamepad(0);

        h.Splitter.Dispose();
        h.Splitter.Dispose();

        Assert.False(h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: true));
        h.Monitor.RaiseInput(h.Keyboard1, InputKey.S, isDown: false);
        Assert.Equal(new[] { "PlugIn" }, gamepad.Calls);

        for (var i = 0; i < 5; i++)
        {
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: true);
            h.Monitor.RaiseInput(h.Keyboard1, InputKey.LeftControl, isDown: false);
        }

        Assert.True(h.Splitter.ShouldBlockKeyboards);

        var assignedBeforeDispose = h.Splitter.AssignedInputDevices.Count;
        Assert.Equal(2, assignedBeforeDispose);
        h.Emulation.Stop();
        h.Emulation.Start(forced: true);
        Assert.Equal(assignedBeforeDispose, h.Splitter.AssignedInputDevices.Count);
    }
}

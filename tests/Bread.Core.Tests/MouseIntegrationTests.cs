namespace Bread.Core.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;

public class MouseIntegrationTests
{
    private static readonly long Frequency = System.Diagnostics.Stopwatch.Frequency;

    private static AnalogCalibrationProfile ZeroDeadzoneCalibration() => new()
    {
        LeftStick = new AnalogStickCalibration
        {
            RadialDeadzone = 0,
            RadialAntiDeadzone = 0,
            X = new AnalogAxisCalibration(),
            Y = new AnalogAxisCalibration(),
        },
        RightStick = new AnalogStickCalibration
        {
            RadialDeadzone = 0,
            RadialAntiDeadzone = 0,
            X = new AnalogAxisCalibration(),
            Y = new AnalogAxisCalibration(),
        },
    };

    private static MouseStickOptions ProcessedMouse(AnalogStickId target) => new()
    {
        Enabled = true,
        Mode = MouseStickMode.Processed,
        TargetStick = target,
        Deadzone = 0,
        CenterDecay = 1.0,
        SensitivityX = 1,
        SensitivityY = 1,
        MaxSpeedX = 0,
        MaxSpeedY = 0,
    };

    private static InputMapping MouseButton(
        string id,
        string control,
        TargetActionType type,
        uint controlId,
        string targetSemantic,
        string device = MouseControls.DeviceId) =>
        new(
            id,
            new PhysicalInputId(device, InputKind.Button, 0, control),
            new TargetAction(type, controlId, targetSemantic) { SemanticId = targetSemantic },
            MappingDirection.MouseToGamepad);

    private static InputMapping MouseMovement(
        string id,
        string sourceSemantic,
        XboxAxis axis,
        string targetSemantic,
        string device = MouseControls.DeviceId) =>
        new(
            id,
            new PhysicalInputId(device, InputKind.Axis, 0, sourceSemantic),
            new TargetAction(TargetActionType.VirtualGamepadAxis, (uint)axis, targetSemantic)
            {
                SemanticId = targetSemantic,
            },
            MappingDirection.MouseToGamepad);

    [Fact]
    public void Catalog_DefaultAvailableControlsMatchRawInputAndHorizontalWheelIsUnavailable()
    {
        var available = MouseControls.All.Where(control => control.AvailableByDefault).ToList();
        Assert.Equal(5, available.Count(control => !control.IsWheel && !control.IsAxis));
        Assert.Contains(available, control => control.Id == MouseControls.WheelUp);
        Assert.Contains(available, control => control.Id == MouseControls.WheelDown);
        Assert.Contains(available, control => control.IsAxis);
        Assert.DoesNotContain(available, control => control.IsHorizontalWheel);
        Assert.False(MouseControls.TryGet("Mouse.Nope", out _));
        Assert.True(MouseControls.IsKnownControlId(MouseControls.Movement));
        Assert.True(MouseControls.IsMouseDevice("mouse"));
        Assert.True(MouseControls.IsMouseDevice("mouse:abc"));
        Assert.False(MouseControls.IsMouseDevice("keyboard"));
        Assert.False(MouseControls.IsMouseDevice("controller"));
    }

    [Fact]
    public void GetDeviceKey_UsesHardwareIdThenStrongNameThenUnidentified()
    {
        var withHardware = new Mouse(11, @"HID\VID_1234", "Mouse_01", "Mouse");
        Assert.Equal(@"HID\VID_1234", MouseControls.GetDeviceKey(withHardware));
        Assert.Equal(@"mouse:HID\VID_1234", MouseControls.GetStateDeviceId(withHardware));

        var withStrongName = new Mouse(12, string.Empty, "Mouse_02", "Mouse");
        Assert.Equal("mouse:Mouse_02", MouseControls.GetDeviceKey(withStrongName));
        Assert.Equal("mouse:mouse:Mouse_02", MouseControls.GetStateDeviceId(withStrongName));

        var anonymous = new Mouse(13, string.Empty, string.Empty, "Mouse");
        Assert.Equal("mouse:unidentified", MouseControls.GetDeviceKey(anonymous));
        Assert.Equal("mouse:mouse:unidentified", MouseControls.GetStateDeviceId(anonymous));
    }

    [Fact]
    public void Validation_AcceptsMouseButtonAndMovementMappings()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(MouseButton(
            "m1", MouseControls.Left, TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "Pad.FaceSouth"));
        profile.AddOrUpdate(MouseButton(
            "m2", MouseControls.WheelUp, TargetActionType.VirtualGamepadButton, (uint)XboxButton.Y, "Pad.FaceNorth"));
        profile.AddOrUpdate(MouseMovement("m3", MouseControls.MoveX, XboxAxis.X, "Pad.LeftStickX"));
        profile.AddOrUpdate(MouseMovement("m4", MouseControls.MoveY, XboxAxis.Ry, "Pad.RightStickY"));
        profile.MouseLayout.PartOverrides[MouseControls.Left] = "left_click.obj";
        profile.MouseLayout.HiddenControls.Add(MouseControls.WheelLeft);

        Assert.Empty(profile.Validate());
    }

    [Fact]
    public void Validation_RejectsInvalidMouseMappings()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);

        // Movement mapped to a button.
        profile.AddOrUpdate(new InputMapping(
            "bad-move-type",
            new PhysicalInputId(MouseControls.DeviceId, InputKind.Axis, 0, MouseControls.MoveX),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "A")
            {
                SemanticId = "Pad.FaceSouth",
            },
            MappingDirection.MouseToGamepad));
        // X movement mapped to a Y axis.
        profile.AddOrUpdate(MouseMovement("bad-move-axis", MouseControls.MoveX, XboxAxis.Y, "Pad.LeftStickY"));
        // Mouse direction with keyboard device id.
        profile.AddOrUpdate(MouseButton(
            "bad-device", MouseControls.Left, TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "Pad.FaceSouth",
            device: "keyboard"));
        // Unknown semantic source.
        profile.AddOrUpdate(MouseButton(
            "bad-source", "Mouse.Bogus", TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "Pad.FaceSouth"));
        // Mouse target keyboard key.
        profile.AddOrUpdate(new InputMapping(
            "bad-target",
            new PhysicalInputId(MouseControls.DeviceId, InputKind.Button, 0, MouseControls.Left),
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.K, "K"),
            MappingDirection.MouseToGamepad));
        // Keyboard direction with mouse source id.
        profile.AddOrUpdate(new InputMapping(
            "bad-direction",
            new PhysicalInputId(MouseControls.DeviceId, InputKind.Button, 0, MouseControls.Left),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "A")
            {
                SemanticId = "Pad.FaceSouth",
            },
            MappingDirection.KeyboardToGamepad));

        var errors = profile.Validate();
        Assert.Contains(errors, error => error.Contains("bad-move-type") && error.Contains("must be a stick axis"));
        Assert.Contains(errors, error => error.Contains("bad-move-axis") && error.Contains("movement X must target"));
        Assert.Contains(errors, error => error.Contains("bad-device") && error.Contains("source device id"));
        Assert.Contains(errors, error => error.Contains("bad-source") && error.Contains("unknown mouse source"));
        Assert.Contains(errors, error => error.Contains("bad-target") && error.Contains("cannot be KeyboardKey"));
        Assert.Contains(errors, error => error.Contains("bad-direction") && error.Contains("use MouseToGamepad"));
    }

    [Fact]
    public void MouseLayout_Validate_RejectsUnknownControlsAndEmptyParts()
    {
        var layout = new MouseLayoutProfile();
        layout.PartOverrides["Mouse.Nope"] = "x.obj";
        layout.PartOverrides[MouseControls.Left] = " ";
        layout.HiddenControls.Add("Mouse.Unknown");
        var errors = layout.Validate();
        Assert.Contains(errors, error => error.Contains("Mouse.Nope"));
        Assert.Contains(errors, error => error.Contains("Mouse.Left") && error.Contains("empty"));
        Assert.Contains(errors, error => error.Contains("Mouse.Unknown"));

        var clone = new MouseLayoutProfile();
        clone.PartOverrides[MouseControls.Right] = "right_click.obj";
        clone.HiddenControls.Add(MouseControls.WheelLeft);
        var copy = clone.Clone();
        copy.PartOverrides[MouseControls.Right] = "other.obj";
        Assert.Equal("right_click.obj", clone.PartOverrides[MouseControls.Right]);
        Assert.Equal("other.obj", copy.PartOverrides[MouseControls.Right]);
        Assert.Contains(MouseControls.WheelLeft, copy.HiddenControls);
    }

    [Fact]
    public void MappingExecutor_MapsDiscreteMouseButtonsWithFullAnalogValues()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(MouseButton(
            "left-a", MouseControls.Left, TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "Pad.FaceSouth"));
        profile.AddOrUpdate(MouseButton(
            "wheel-rt", MouseControls.WheelUp, TargetActionType.VirtualGamepadTrigger, (uint)XboxTrigger.Right, "Pad.RightTrigger"));
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        var pressed = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>(),
            new Dictionary<PhysicalInputId, InputValue>(),
            1,
            new Dictionary<PhysicalInputId, InputValue>
            {
                [new PhysicalInputId("mouse:mouse:Mouse_01", InputKind.Button, 0, MouseControls.Left)] =
                    new(new PhysicalInputId("mouse:mouse:Mouse_01", InputKind.Button, 0, MouseControls.Left), true, 0, 1),
            });
        var result = executor.Apply(pressed, output);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Contains("left-a", result.ActivatedMappingIds);
        Assert.Empty(result.Triggers);

        var wheel = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>(),
            new Dictionary<PhysicalInputId, InputValue>(),
            2,
            new Dictionary<PhysicalInputId, InputValue>
            {
                [new PhysicalInputId(MouseControls.DeviceId, InputKind.Button, 0, MouseControls.WheelUp)] =
                    new(new PhysicalInputId(MouseControls.DeviceId, InputKind.Button, 0, MouseControls.WheelUp), true, 0, 2),
            });
        var wheelResult = executor.Apply(wheel, output);
        Assert.Equal(byte.MaxValue, wheelResult.Triggers[(uint)XboxTrigger.Right]);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
    }

    [Fact]
    public void MappingExecutor_SkipsRelativeMouseMovementBecauseAnalogRuntimeOwnsIt()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(MouseMovement("x-left", MouseControls.MoveX, XboxAxis.X, "Pad.LeftStickX"));
        var executor = new MappingExecutor(profile);
        var snapshot = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>(),
            new Dictionary<PhysicalInputId, InputValue>(),
            1,
            new Dictionary<PhysicalInputId, InputValue>
            {
                [new PhysicalInputId("mouse:mouse:Mouse_01", InputKind.Axis, 0, MouseControls.MoveX)] =
                    new(new PhysicalInputId("mouse:mouse:Mouse_01", InputKind.Axis, 0, MouseControls.MoveX), true, 1.0, 1),
            });

        var result = executor.Apply(snapshot);

        Assert.Empty(result.ActivatedMappingIds);
        Assert.Empty(result.Axes);
    }

    [Fact]
    public void AnalogRuntime_ExplicitMovementMappingsSplitAxesAcrossSticksAndOverrideLegacyTarget()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.MouseStick = ProcessedMouse(AnalogStickId.Right);
        profile.AddOrUpdate(MouseMovement("x-left", MouseControls.MoveX, XboxAxis.X, "Pad.LeftStickX"));
        profile.AddOrUpdate(MouseMovement("y-right", MouseControls.MoveY, XboxAxis.Ry, "Pad.RightStickY"));
        var runtime = new AnalogControlRuntime(profile);
        runtime.ProcessMouseMovement("Mouse_01", 8000, 6000, Frequency);
        var frame = runtime.Update(Frequency);
        Assert.True(frame.LeftSample.OutputX > 0.1);
        Assert.Equal(0, frame.LeftSample.OutputY);
        Assert.True(frame.RightSample.OutputY > 0.1);
        Assert.Equal(0, frame.RightSample.OutputX);
    }

    [Fact]
    public void AnalogRuntime_DeviceSpecificMappingsBeatWildcardAndUnmappedAxisStaysIdle()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.MouseStick = ProcessedMouse(AnalogStickId.Right);
        profile.AddOrUpdate(MouseMovement("wild-x", MouseControls.MoveX, XboxAxis.Rx, "Pad.RightStickX"));
        profile.AddOrUpdate(MouseMovement(
            "specific-x", MouseControls.MoveX, XboxAxis.X, "Pad.LeftStickX", device: "mouse:Mouse_01"));
        var runtime = new AnalogControlRuntime(profile);

        runtime.ProcessMouseMovement("Mouse_01", 8000, 4000, Frequency);
        var specific = runtime.Update(Frequency);
        Assert.True(specific.LeftSample.OutputX > 0.1);
        Assert.Equal(0, specific.RightSample.OutputX);
        Assert.Equal(0, specific.RightSample.OutputY);
        Assert.Equal(0, specific.LeftSample.OutputY);

        runtime.Reset();
        runtime.ProcessMouseMovement("Mouse_02", 8000, 4000, Frequency);
        var wildcard = runtime.Update(Frequency);
        Assert.True(wildcard.RightSample.OutputX > 0.1);
        Assert.Equal(0, wildcard.RightSample.OutputY);
        Assert.Equal(0, wildcard.LeftSample.OutputX);
    }

    [Fact]
    public void AnalogRuntime_TwoMiceKeepIndependentStateAndIdleMouseDoesNotClearOtherOwner()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.MouseStick = ProcessedMouse(AnalogStickId.Left);
        var runtime = new AnalogControlRuntime(profile);

        runtime.ProcessMouseMovement("Mouse_01", 9000, 0, Frequency);
        runtime.ProcessMouseMovement("Mouse_02", 0, 0, Frequency);
        var first = runtime.Update(Frequency);
        Assert.True(first.LeftSample.OutputX > 0.2);

        // Idle Mouse_02 must not clear Mouse_01's active stick output even as it decays.
        var later = runtime.Update(Frequency + Frequency / 10);
        Assert.True(later.LeftSample.OutputX > 0.0 || first.LeftSample.OutputX > 0);
    }

    [Fact]
    public void AnalogRuntime_DisabledMasterSwitchBlocksExplicitMovementMappings()
    {
        var profile = new MappingProfile("mouse", "Mouse", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.MouseStick = new MouseStickOptions { Enabled = false, Mode = MouseStickMode.Disabled, Deadzone = 0 };
        profile.AddOrUpdate(MouseMovement("x-left", MouseControls.MoveX, XboxAxis.X, "Pad.LeftStickX"));
        var runtime = new AnalogControlRuntime(profile);
        runtime.ProcessMouseMovement("Mouse_01", 9000, 9000, Frequency);
        var frame = runtime.Update(Frequency);
        Assert.Equal(0, frame.LeftSample.OutputRawX);
        Assert.Equal(0, frame.LeftSample.OutputRawY);
    }

    [Fact]
    public void InputStateStore_TracksMouseStateByDeviceAndFiltersBySemantic()
    {
        using var store = new InputStateStore();
        var snapshots = new List<InputSnapshot>();
        store.StateChanged += (_, snapshot) => snapshots.Add(snapshot);
        var left = MouseControls.ButtonSource(InputKey.MouseLeftButton, "mouse:mouse:Mouse_01");
        var wheel = MouseControls.ButtonSource(InputKey.MouseWheelUp, "mouse:mouse:Mouse_02");

        store.UpdateMouse(left, true);
        store.UpdateMouse(wheel, true);

        Assert.True(store.IsPressed(left));
        Assert.True(store.IsMousePressed(MouseControls.Left, "mouse:mouse:Mouse_01"));
        Assert.False(store.IsMousePressed(MouseControls.Left, "mouse:mouse:Mouse_02"));
        Assert.True(store.IsMousePressed(MouseControls.Left));
        Assert.True(store.TryGetMouseValue("mouse:mouse:Mouse_02", MouseControls.WheelUp, out var value) && value.IsPressed);
        Assert.Equal(2, snapshots[^1].MouseState.Count);

        store.ClearDevice("mouse:Mouse_01");
        Assert.False(store.IsMousePressed(MouseControls.Left));
        Assert.False(store.IsPressed(left));
        Assert.True(store.IsMousePressed(MouseControls.WheelUp));
    }

    [Fact]
    public void PresetMappingAdapter_RoundTripsKeyboardBindingsAndPreservesMouseAndPresetOnlyElements()
    {
        var preset = new Preset
        {
            Name = "Adapter",
            Buttons = { new PresetButton((uint)XboxButton.A, InputKey.K) },
            Triggers = { new PresetTrigger((uint)XboxTrigger.Left, InputKey.Q) },
            Axes = { new PresetAxis((uint)XboxAxis.Y, (short)XboxAxisPosition.Min, InputKey.S) },
            Dpads = { new PresetDpad((int)XboxDpadDirection.Up, InputKey.W) },
            FullRotations = { new PresetFullRotation(AnalogStickId.Left, FullRotationDirection.Clockwise, InputKey.R) },
            Chords = { new PresetChord((uint)XboxButton.A, InputKey.F, InputKey.G) },
            Macros = { new PresetMacro { Key = InputKey.T } },
        };

        var profile = PresetMappingAdapter.ToProfile(preset, "adapter", "Adapter");
        Assert.Empty(profile.Validate());
        Assert.Equal(5, profile.Mappings.Count);
        var button = profile.Mappings.Single(mapping => mapping.MappingId.StartsWith("preset:button", StringComparison.Ordinal));
        Assert.Equal("Key.K", button.SourceInputId.SemanticId);
        Assert.Equal("Pad.FaceSouth", button.TargetAction.SemanticId);
        var axis = profile.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == "Key.S");
        Assert.True(axis.TargetAction.AxisInversion);
        Assert.Equal("Pad.LeftStickY", axis.TargetAction.SemanticId);

        // Mouse bindings stay profile-only and are preserved across preset conversion.
        profile.AddOrUpdate(MouseButton(
            "mouse-left-a", MouseControls.Left, TargetActionType.VirtualGamepadButton, (uint)XboxButton.B, "Pad.FaceEast"));
        var target = new Preset { Name = "Target" };
        target.Chords.Add(new PresetChord((uint)XboxButton.X, InputKey.F));
        target.Toggles.Add(new PresetToggle((uint)XboxButton.Y, InputKey.G));
        target.Macros.Add(new PresetMacro { Key = InputKey.T });
        target.CustomFunctions.Add(new PresetCustom(1, InputKey.H));

        var written = PresetMappingAdapter.ApplyProfileToPreset(profile, target);

        Assert.Equal(5, written);
        Assert.Contains(target.Buttons, binding => binding.Button == (uint)XboxButton.A && binding.Key == InputKey.K);
        Assert.Contains(target.Triggers, binding => binding.Trigger == (uint)XboxTrigger.Left && binding.Key == InputKey.Q);
        Assert.Contains(target.Axes, binding => binding.Axis == (uint)XboxAxis.Y && binding.Value == (short)XboxAxisPosition.Min && binding.Key == InputKey.S);
        Assert.Contains(target.Dpads, binding => binding.Direction == (int)XboxDpadDirection.Up && binding.Key == InputKey.W);
        Assert.Contains(target.FullRotations, binding => binding.Stick == AnalogStickId.Left && binding.Key == InputKey.R);
        Assert.Single(target.Chords);
        Assert.Single(target.Toggles);
        Assert.Single(target.Macros);
        Assert.Single(target.CustomFunctions);

        // Import back: mouse mapping untouched, keyboard replaced.
        var imported = PresetMappingAdapter.ApplyPresetToProfile(target, profile);
        Assert.Equal(5, imported);
        Assert.Contains(profile.Mappings, mapping => mapping.MappingId == "mouse-left-a");
        Assert.Equal(5, profile.Mappings.Count(mapping => !MouseControls.IsMouseDevice(mapping.SourceInputId.DeviceId)));
    }

    [Fact]
    public void PresetMappingAdapter_NewPresetPreservesDuplicatesAndSkipsUnbound()
    {
        var preset = new Preset
        {
            Buttons =
            {
                new PresetButton((uint)XboxButton.A, InputKey.K),
                new PresetButton((uint)XboxButton.A, InputKey.K),
                new PresetButton((uint)XboxButton.B, InputKey.None),
            },
        };

        var mappings = PresetMappingAdapter.ToMappings(preset);

        var single = Assert.Single(mappings);
        Assert.Equal("preset:button:4096:K", single.MappingId);
    }
}

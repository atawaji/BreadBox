namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;

public class MappingExecutorTests
{
    private sealed class FakeKeyboardOutput : IKeyboardOutput
    {
        private readonly Dictionary<InputKey, bool> _states = new();

        public List<(InputKey Key, bool Pressed)> Calls { get; } = new();

        public bool IsPressed(InputKey key) => _states.GetValueOrDefault(key);

        public void SetKeyState(InputKey key, bool isPressed)
        {
            _states[key] = isPressed;
            Calls.Add((key, isPressed));
        }
    }

    private static int StableCode(string text)
    {
        var hash = 2166136261u;
        foreach (var character in text)
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return unchecked((int)(hash == 0 ? 1u : hash));
    }

    private static PhysicalInputId ControllerSource(string semanticId, InputKind kind = InputKind.Button, int? nativeCode = null) =>
        new("controller", kind, nativeCode ?? StableCode("layout-" + semanticId), semanticId);

    private static InputValue KeyboardValue(InputKey key, bool pressed = true) =>
        new(
            new PhysicalInputId("keyboard", InputKind.Key, (int)key, $"Key.{key}"),
            pressed,
            0,
            timestampTicks: 1);

    private static InputValue GamepadValue(string semanticId, bool pressed = true, double analog = 0, InputKind kind = InputKind.Button) =>
        new(
            ControllerSource(semanticId, kind, nativeCode: StableCode(semanticId)),
            pressed,
            analog,
            timestampTicks: 1);

    private static InputSnapshot Snapshot(params InputValue[] values)
    {
        var keyboard = new Dictionary<PhysicalInputId, InputValue>();
        var gamepad = new Dictionary<PhysicalInputId, InputValue>();
        foreach (var value in values)
        {
            if (value.InputId.DeviceId == "keyboard")
            {
                keyboard[value.InputId] = value;
            }
            else
            {
                gamepad[value.InputId] = value;
            }
        }

        return new InputSnapshot(keyboard, gamepad, timestampTicks: 1);
    }

    private static MappingProfile CreateProfile()
    {
        var profile = new MappingProfile("test", "Test", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);

        profile.AddOrUpdate(new InputMapping(
            "key-to-face",
            new PhysicalInputId("keyboard", InputKind.Key, 0x25, "Key.K"),
            new TargetAction(TargetActionType.VirtualGamepadButton, 111u, "A")
            {
                SemanticId = "Pad.FaceSouth",
            },
            MappingDirection.KeyboardToGamepad));

        profile.AddOrUpdate(new InputMapping(
            "key-to-dpad",
            new PhysicalInputId("keyboard", InputKind.Key, 0x10, "Key.Q"),
            new TargetAction(TargetActionType.VirtualGamepadDpad, 222u, "D-pad Up")
            {
                SemanticId = "Pad.DPadUp",
            },
            MappingDirection.KeyboardToGamepad));

        profile.AddOrUpdate(new InputMapping(
            "key-to-trigger",
            new PhysicalInputId("keyboard", InputKind.Key, 0x12, "Key.E"),
            new TargetAction(TargetActionType.VirtualGamepadTrigger, 333u, "LT")
            {
                SemanticId = "Pad.LeftTrigger",
            },
            MappingDirection.KeyboardToGamepad));

        profile.AddOrUpdate(new InputMapping(
            "face-to-key",
            ControllerSource("Pad.FaceEast", nativeCode: 5555),
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.G, "G"),
            MappingDirection.GamepadToKeyboard));

        return profile;
    }

    [Fact]
    public void Apply_PressesAndReleasesVirtualGamepadAndKeyboardOutputs()
    {
        using var temp = new TempDirectory();
        var profile = CreateProfile();
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var keyboard = new FakeKeyboardOutput();

        var result = executor.Apply(
            Snapshot(KeyboardValue(InputKey.K), KeyboardValue(InputKey.Q), KeyboardValue(InputKey.E)),
            gamepad,
            keyboard);

        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((uint)XboxButton.A, Assert.Single(result.Buttons));
        Assert.Equal((int)XboxDpadDirection.Up, result.Dpad);
        Assert.Equal(byte.MaxValue, result.Triggers[(uint)XboxTrigger.Left]);
        Assert.Equal(new[] { "key-to-dpad", "key-to-face", "key-to-trigger" }, result.ActivatedMappingIds.OrderBy(id => id));
        Assert.Empty(keyboard.Calls);

        // A semantic gamepad source activates a keyboard key even though the stored native
        // code differs from the hardware reading's native code.
        var keyResult = executor.Apply(Snapshot(GamepadValue("Pad.FaceEast")), gamepad, keyboard);
        Assert.True(keyboard.IsPressed(InputKey.G));
        Assert.Equal(new[] { InputKey.G }, keyResult.KeyboardKeys);
        Assert.Equal(new[] { "face-to-key" }, keyResult.ActivatedMappingIds);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Equal(0, gamepad.GetDpadState());
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));

        // Releasing physical gamepad input releases the synthetic keyboard key.
        var releaseResult = executor.Apply(Snapshot(GamepadValue("Pad.FaceEast", pressed: false)), gamepad, keyboard);
        Assert.False(keyboard.IsPressed(InputKey.G));
        Assert.Empty(releaseResult.KeyboardKeys);
        Assert.Equal(new[] { (InputKey.G, true), (InputKey.G, false) }, keyboard.Calls);
    }

    [Fact]
    public void Apply_DisabledMappingsAreIgnored()
    {
        var profile = CreateProfile();
        var mapping = profile.Find("key-to-face")!;
        mapping.Enabled = false;

        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);

        var result = executor.Apply(Snapshot(KeyboardValue(InputKey.K)), gamepad);

        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Empty(result.Buttons);
        Assert.Empty(result.ActivatedMappingIds);
    }

    [Fact]
    public void Reset_ReleasesAllOutputsPreviouslyProduced()
    {
        var profile = CreateProfile();
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var keyboard = new FakeKeyboardOutput();

        executor.Apply(
            Snapshot(KeyboardValue(InputKey.K), KeyboardValue(InputKey.Q), KeyboardValue(InputKey.E), GamepadValue("Pad.FaceEast")),
            gamepad,
            keyboard);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(keyboard.IsPressed(InputKey.G));

        executor.Reset(gamepad, keyboard);

        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Equal(0, gamepad.GetDpadState());
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.False(keyboard.IsPressed(InputKey.G));
    }

    [Fact]
    public void Apply_AnalogTriggerSource_PassesAnalogValueThroughToKeyboardPress()
    {
        var profile = new MappingProfile("test", "Test", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "trigger-to-key",
            ControllerSource("Pad.LeftTrigger", InputKind.Trigger, nativeCode: 123),
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.T, "T"),
            MappingDirection.GamepadToKeyboard));

        var executor = new MappingExecutor(profile);
        var keyboard = new FakeKeyboardOutput();

        var result = executor.Apply(
            Snapshot(GamepadValue("Pad.LeftTrigger", pressed: true, analog: 0.43, kind: InputKind.Trigger)),
            gamepad: null,
            keyboard);

        Assert.True(keyboard.IsPressed(InputKey.T));
        Assert.Equal(new[] { "trigger-to-key" }, result.ActivatedMappingIds);
    }

    [Fact]
    public void Apply_ReplacesMappingForSameSourceWithoutDuplicates()
    {
        var profile = CreateProfile();
        profile.AddOrUpdate(new InputMapping(
            "key-to-face",
            new PhysicalInputId("keyboard", InputKind.Key, 0x25, "Key.K"),
            new TargetAction(TargetActionType.VirtualGamepadButton, 444u, "B")
            {
                SemanticId = "Pad.FaceEast",
            },
            MappingDirection.KeyboardToGamepad));

        Assert.Equal(4, profile.Mappings.Count);
        var replaced = Assert.Single(profile.Mappings, mapping => mapping.MappingId == "key-to-face");
        Assert.Equal(444u, replaced.TargetAction.ControlId);
        Assert.Equal("Pad.FaceEast", replaced.TargetAction.SemanticId);
    }

    [Fact]
    public void Apply_AnalogSourceToStickAxis_ResolvesByPriorityThenMagnitudeThenMappingId()
    {
        const uint AxisX = (uint)XboxAxis.X;
        var profile = new MappingProfile("axes", "Axes", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "left-to-x",
            ControllerSource("Pad.LeftStickX", InputKind.Axis),
            new TargetAction(TargetActionType.VirtualGamepadAxis, AxisX, "Left Stick X")
            {
                SemanticId = "Pad.LeftStickX",
            },
            MappingDirection.KeyboardToGamepad,
            priority: 10));
        profile.AddOrUpdate(new InputMapping(
            "right-to-x",
            ControllerSource("Pad.RightStickX", InputKind.Axis),
            new TargetAction(TargetActionType.VirtualGamepadAxis, AxisX, "Left Stick X")
            {
                SemanticId = "Pad.LeftStickX",
            },
            MappingDirection.KeyboardToGamepad,
            priority: 10));

        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var left = GamepadValue("Pad.LeftStickX", pressed: true, analog: 0.5, kind: InputKind.Axis);
        var right = GamepadValue("Pad.RightStickX", pressed: true, analog: 0.25, kind: InputKind.Axis);

        // Equal priority: the larger absolute value wins.
        var result = executor.Apply(Snapshot(left, right), gamepad);
        Assert.Equal((short)16384, result.Axes[AxisX]);
        Assert.Equal((short)16384, gamepad.GetAxisState(AxisX));
        Assert.Contains("left-to-x", result.ActivatedMappingIds);
        Assert.Contains("right-to-x", result.ActivatedMappingIds);

        // Higher priority wins even with a smaller value.
        profile.Find("right-to-x")!.Priority = 20;
        gamepad = new FakeVirtualGamepad(0);
        result = executor.Apply(Snapshot(left, right), gamepad);
        Assert.Equal((short)8192, result.Axes[AxisX]);
        Assert.Equal((short)8192, gamepad.GetAxisState(AxisX));

        // Equal priority and magnitude: ordinal mapping id breaks the tie.
        profile.Find("left-to-x")!.Priority = 20;
        var opposite = GamepadValue("Pad.RightStickX", pressed: true, analog: -0.5, kind: InputKind.Axis);
        gamepad = new FakeVirtualGamepad(0);
        result = executor.Apply(Snapshot(left, opposite), gamepad);
        Assert.Equal((short)16384, result.Axes[AxisX]);
        Assert.Equal((short)16384, gamepad.GetAxisState(AxisX));

        // Releasing both analog sources recentres the axis.
        result = executor.Apply(
            Snapshot(
                GamepadValue("Pad.LeftStickX", pressed: false, analog: 0, kind: InputKind.Axis),
                GamepadValue("Pad.RightStickX", pressed: false, analog: 0, kind: InputKind.Axis)),
            gamepad);
        Assert.DoesNotContain(AxisX, result.Axes.Keys);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void Apply_TriggerConflictsUsePriorityBeforeMagnitude()
    {
        const uint TriggerLeft = (uint)XboxTrigger.Left;
        var profile = new MappingProfile("triggers", "Triggers", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "key-trigger",
            new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.E, "Key.E"),
            new TargetAction(TargetActionType.VirtualGamepadTrigger, TriggerLeft, "LT")
            {
                SemanticId = "Pad.LeftTrigger",
            },
            MappingDirection.KeyboardToGamepad,
            priority: 10));
        profile.AddOrUpdate(new InputMapping(
            "analog-trigger",
            ControllerSource("Pad.LeftTrigger", InputKind.Trigger),
            new TargetAction(TargetActionType.VirtualGamepadTrigger, TriggerLeft, "LT")
            {
                SemanticId = "Pad.LeftTrigger",
            },
            MappingDirection.KeyboardToGamepad,
            priority: 20));

        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);

        var result = executor.Apply(
            Snapshot(
                KeyboardValue(InputKey.E),
                GamepadValue("Pad.LeftTrigger", pressed: true, analog: 0.2, kind: InputKind.Trigger)),
            gamepad);
        Assert.Equal((byte)51, result.Triggers[TriggerLeft]);
        Assert.Equal((byte)51, gamepad.GetTriggerState(TriggerLeft));

        profile.Find("analog-trigger")!.Priority = 5;
        gamepad = new FakeVirtualGamepad(0);
        result = executor.Apply(
            Snapshot(
                KeyboardValue(InputKey.E),
                GamepadValue("Pad.LeftTrigger", pressed: true, analog: 0.2, kind: InputKind.Trigger)),
            gamepad);
        Assert.Equal(byte.MaxValue, result.Triggers[TriggerLeft]);
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState(TriggerLeft));
    }

    [Fact]
    public void Apply_RecordsMonotonicActivationTimestampAndResetClearsAxes()
    {
        const uint AxisX = (uint)XboxAxis.X;
        var profile = new MappingProfile("timestamps", "Timestamps", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "stick",
            ControllerSource("Pad.LeftStickX", InputKind.Axis),
            new TargetAction(TargetActionType.VirtualGamepadAxis, AxisX, "Left Stick X")
            {
                SemanticId = "Pad.LeftStickX",
            },
            MappingDirection.KeyboardToGamepad));
        profile.AddOrUpdate(NewMapping(
            "idle",
            31,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096u, "A") { SemanticId = "Pad.FaceSouth" }));

        var snapshot = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>(),
            new Dictionary<PhysicalInputId, InputValue>
            {
                [ControllerSource("Pad.LeftStickX", InputKind.Axis)] =
                    GamepadValue("Pad.LeftStickX", pressed: true, analog: 0.5, kind: InputKind.Axis),
            },
            timestampTicks: 4242);
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);

        executor.Apply(snapshot, gamepad);

        Assert.Equal(4242, profile.Find("stick")!.LastActivatedAt);
        Assert.Equal(0, profile.Find("idle")!.LastActivatedAt);
        Assert.Equal((short)16384, gamepad.GetAxisState(AxisX));

        executor.Reset(gamepad);
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
    }

    private static InputMapping NewMapping(
        string id,
        int sourceCode,
        TargetAction target,
        MappingDirection direction = MappingDirection.KeyboardToGamepad,
        int priority = 0)
    {
        PhysicalInputId source = direction == MappingDirection.KeyboardToGamepad
            ? new PhysicalInputId("keyboard", InputKind.Key, sourceCode, $"Key.{(InputKey)sourceCode}")
            : ControllerSource("Pad.FaceEast");
        return new InputMapping(id, source, target, direction, enabled: true, priority: priority);
    }
}

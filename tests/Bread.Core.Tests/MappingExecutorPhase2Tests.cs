namespace Bread.Core.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public class MappingExecutorPhase2Tests
{
    private static InputSnapshot Snapshot(PhysicalInputId id, bool pressed = true, double analog = 0)
    {
        var value = new InputValue(id, pressed, analog, 1234);
        if (id.InputKind == InputKind.Key)
        {
            return new InputSnapshot(
                new Dictionary<PhysicalInputId, InputValue> { [id] = value },
                new Dictionary<PhysicalInputId, InputValue>(),
                1234);
        }

        return new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>(),
            new Dictionary<PhysicalInputId, InputValue> { [id] = value },
            1234);
    }

    private static PhysicalInputId Key(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static InputMapping AxisMapping(string id, PhysicalInputId source, string semantic, bool inverted = false) =>
        new(
            id,
            source,
            new TargetAction(TargetActionType.VirtualGamepadAxis, 1, "Left Stick Y")
            {
                SemanticId = semantic,
                AxisInversion = inverted,
            },
            MappingDirection.KeyboardToGamepad);

    [Fact]
    public void Apply_AxisInversion_NegatesKeyboardAndAnalogAxes()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(AxisMapping("up", Key(InputKey.W), "Pad.LeftStickY", inverted: true));
        profile.AddOrUpdate(AxisMapping("stick", new PhysicalInputId("controller", InputKind.Axis, 5, "Pad.LeftStickX"), "Pad.LeftStickX", inverted: false));
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);

        var result = executor.Apply(
            new InputSnapshot(
                new Dictionary<PhysicalInputId, InputValue> { [Key(InputKey.W)] = new(Key(InputKey.W), true, 0, 10) },
                new Dictionary<PhysicalInputId, InputValue>
                {
                    [new PhysicalInputId("controller", InputKind.Axis, 5, "Pad.LeftStickX")] =
                        new(new PhysicalInputId("controller", InputKind.Axis, 5, "Pad.LeftStickX"), true, 0.5, 10),
                },
                10),
            gamepad);

        Assert.Equal(-short.MaxValue, result.Axes[(uint)XboxAxis.Y]);
        Assert.Equal((short)Math.Round(0.5 * short.MaxValue), result.Axes[(uint)XboxAxis.X]);
        Assert.Equal(-short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.Y));
    }

    [Fact]
    public void Apply_WithAnalogSink_SubmitsResolvedAxisVectorAndSkipsDirectAxisWrite()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(AxisMapping("left-x", Key(InputKey.D), "Pad.LeftStickX"));
        profile.AddOrUpdate(AxisMapping("right-y", Key(InputKey.K), "Pad.RightStickY"));
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);
        var sink = new RecordingSink();

        var snapshot = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>
            {
                [Key(InputKey.D)] = new(Key(InputKey.D), true, 0, 50),
                [Key(InputKey.K)] = new(Key(InputKey.K), true, 0, 50),
            },
            new Dictionary<PhysicalInputId, InputValue>(),
            50);

        var result = executor.Apply(snapshot, output, analogSink: sink);

        Assert.Equal(short.MaxValue, result.Axes[(uint)XboxAxis.X]);
        Assert.Equal(short.MaxValue, result.Axes[(uint)XboxAxis.Ry]);
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
        var left = Assert.Single(sink.Submissions, s => s.Stick == AnalogStickId.Left);
        Assert.Equal(AnalogSourceKind.Keyboard, left.Source);
        Assert.Equal(1.0, left.X, 6);
        Assert.Equal(0, left.Y, 6);
        Assert.True(left.Active);
        var right = Assert.Single(sink.Submissions, s => s.Stick == AnalogStickId.Right);
        Assert.Equal(0, right.X, 6);
        Assert.Equal(1.0, right.Y, 6);
        Assert.Equal(50, left.Timestamp);

        // Releasing the keys submits inactive zero vectors.
        sink.Submissions.Clear();
        executor.Apply(
            new InputSnapshot(
                new Dictionary<PhysicalInputId, InputValue>
                {
                    [Key(InputKey.D)] = new(Key(InputKey.D), false, 0, 60),
                    [Key(InputKey.K)] = new(Key(InputKey.K), false, 0, 60),
                },
                new Dictionary<PhysicalInputId, InputValue>(),
                60),
            output,
            analogSink: sink);
        Assert.All(sink.Submissions, submission => Assert.False(submission.Active));
    }

    [Fact]
    public void Apply_WithAnalogSinkAndRuntime_PublishesCalibratedAxesThroughOutput()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(AxisMapping("left-x", Key(InputKey.D), "Pad.LeftStickX"));
        profile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                RadialDeadzone = 0,
                X = new AnalogAxisCalibration { Invert = true },
            },
        };
        var executor = new MappingExecutor(profile);
        var runtime = new AnalogControlRuntime(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        executor.Apply(Snapshot(Key(InputKey.D)), output, analogSink: runtime);
        var frame = runtime.Update(1234);
        runtime.Publish(output, frame);

        Assert.Equal(short.MinValue, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(short.MinValue, frame.LeftSample.OutputRawX);
    }

    [Fact]
    public void Apply_AppliesTriggerCalibrationBeforeOutput()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "trigger",
            new PhysicalInputId("controller", InputKind.Trigger, 8, "Pad.RightTrigger"),
            new TargetAction(TargetActionType.VirtualGamepadTrigger, (uint)XboxTrigger.Right, "RT")
            {
                SemanticId = "Pad.RightTrigger",
            },
            MappingDirection.KeyboardToGamepad));
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);

        executor.Apply(
            Snapshot(new PhysicalInputId("controller", InputKind.Trigger, 8, "Pad.RightTrigger"), true, 0.8),
            gamepad,
            triggerCalibration: (right, raw) => right ? (byte)(raw / 2) : raw);

        Assert.Equal((byte)((byte)Math.Round(0.8 * 255) / 2), gamepad.GetTriggerState((uint)XboxTrigger.Right));
    }

    private sealed class RecordingSink : IAnalogOutputSink
    {
        public List<(AnalogStickId Stick, AnalogSourceKind Source, double X, double Y, bool Active, long Timestamp)> Submissions { get; } = new();

        public void SubmitSource(
            AnalogStickId stick,
            AnalogSourceKind source,
            double x,
            double y,
            bool active,
            long timestampTicks)
        {
            Submissions.Add((stick, source, x, y, active, timestampTicks));
        }

        public void Reset()
        {
        }
    }
}

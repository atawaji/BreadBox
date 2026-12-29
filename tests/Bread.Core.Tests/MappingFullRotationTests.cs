namespace Bread.Core.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;

public class MappingFullRotationTests
{
    private static PhysicalInputId Key(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static InputSnapshot Snapshot(bool pressed, InputKey key = InputKey.Q, long timestamp = 100) =>
        new(
            new Dictionary<PhysicalInputId, InputValue>
            {
                [Key(key)] = new(Key(key), pressed, 0, timestamp),
            },
            new Dictionary<PhysicalInputId, InputValue>(),
            timestamp);

    private sealed class RotationSink : IFullRotationSink
    {
        public List<(AnalogStickId Stick, FullRotationDirection Direction, long Timestamp)> Calls { get; } = new();

        public void TriggerFullRotation(AnalogStickId stick, FullRotationDirection direction, long timestampTicks) =>
            Calls.Add((stick, direction, timestampTicks));
    }

    [Theory]
    [InlineData("Pad.LeftStickRotateClockwise", AnalogStickId.Left, FullRotationDirection.Clockwise)]
    [InlineData("Pad.LeftStickRotateCounterClockwise", AnalogStickId.Left, FullRotationDirection.CounterClockwise)]
    [InlineData("Pad.RightStickRotateClockwise", AnalogStickId.Right, FullRotationDirection.Clockwise)]
    [InlineData("Pad.RightStickRotateCounterClockwise", AnalogStickId.Right, FullRotationDirection.CounterClockwise)]
    public void Semantics_ResolveEveryFullRotationSemanticId(
        string semantic,
        AnalogStickId stick,
        FullRotationDirection direction)
    {
        var action = new TargetAction(
            TargetActionType.VirtualGamepadFullRotation,
            1,
            "Rotation") { SemanticId = semantic };

        Assert.True(MappingTargetSemantics.TryResolve(action, out var resolved));
        Assert.Equal(ResolvedTargetKind.Rotation, resolved.Kind);
        Assert.Equal(TargetActionType.VirtualGamepadFullRotation, MappingTargetSemantics.ToActionType(resolved.Kind));
        Assert.True(MappingTargetSemantics.TryDecodeRotation(resolved.ControlId, out var decodedStick, out var decodedDirection));
        Assert.Equal(stick, decodedStick);
        Assert.Equal(direction, decodedDirection);
        Assert.Equal(resolved.ControlId, MappingTargetSemantics.GetRotationControlId(stick, direction));
    }

    [Fact]
    public void Validation_AcceptsRotationTargetAndRejectsWrongTargetType()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "rotate",
            Key(InputKey.Q),
            new TargetAction(TargetActionType.VirtualGamepadFullRotation, 1, "Rotate")
            {
                SemanticId = "Pad.LeftStickRotateClockwise",
            },
            MappingDirection.KeyboardToGamepad));
        Assert.Empty(profile.Validate());

        profile.AddOrUpdate(new InputMapping(
            "wrong-type",
            Key(InputKey.E),
            new TargetAction(TargetActionType.VirtualGamepadButton, 1, "Rotate")
            {
                SemanticId = "Pad.LeftStickRotateClockwise",
            },
            MappingDirection.KeyboardToGamepad));
        Assert.Contains(profile.Validate(), e => e.Contains("wrong-type", StringComparison.Ordinal));
    }

    [Fact]
    public void Executor_RotationIsEdgeTriggeredPerPress()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "rotate",
            Key(InputKey.Q),
            new TargetAction(TargetActionType.VirtualGamepadFullRotation, 1, "Rotate")
            {
                SemanticId = "Pad.RightStickRotateCounterClockwise",
            },
            MappingDirection.KeyboardToGamepad));
        var executor = new MappingExecutor(profile);
        var sink = new RotationSink();

        executor.Apply(Snapshot(true), fullRotationSink: sink);
        executor.Apply(Snapshot(true, timestamp: 200), fullRotationSink: sink);
        var call = Assert.Single(sink.Calls);
        Assert.Equal(AnalogStickId.Right, call.Stick);
        Assert.Equal(FullRotationDirection.CounterClockwise, call.Direction);
        Assert.Equal(100, call.Timestamp);

        executor.Apply(Snapshot(false, timestamp: 300), fullRotationSink: sink);
        executor.Apply(Snapshot(true, timestamp: 400), fullRotationSink: sink);
        Assert.Equal(2, sink.Calls.Count);
        Assert.Equal(400, sink.Calls[1].Timestamp);

        executor.Reset(keyboardOutput: null);
        executor.Apply(Snapshot(true, timestamp: 500), fullRotationSink: sink);
        Assert.Equal(3, sink.Calls.Count);
    }

    [Fact]
    public void Executor_DeduplicatesSameRotationControlInOneSnapshot()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        foreach (var (id, key) in new[] { ("a", InputKey.Q), ("b", InputKey.E) })
        {
            profile.AddOrUpdate(new InputMapping(
                id,
                Key(key),
                new TargetAction(TargetActionType.VirtualGamepadFullRotation, 1, "Rotate")
                {
                    SemanticId = "Pad.LeftStickRotateClockwise",
                },
                MappingDirection.KeyboardToGamepad));
        }

        var executor = new MappingExecutor(profile);
        var sink = new RotationSink();
        var snapshot = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>
            {
                [Key(InputKey.Q)] = new(Key(InputKey.Q), true, 0, 100),
                [Key(InputKey.E)] = new(Key(InputKey.E), true, 0, 100),
            },
            new Dictionary<PhysicalInputId, InputValue>(),
            100);

        executor.Apply(snapshot, fullRotationSink: sink);
        var call = Assert.Single(sink.Calls);
        Assert.Equal(AnalogStickId.Left, call.Stick);
        Assert.Equal(FullRotationDirection.Clockwise, call.Direction);
    }
}

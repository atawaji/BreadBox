namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;

public class InputStateStoreTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static PhysicalInputId PadId(string semanticId, InputKind kind = InputKind.Button) =>
        new("controller", kind, StableCode(semanticId), semanticId);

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

    [Fact]
    public void ApplyGamepadSnapshot_ReplacesStateForDeviceAndNotifiesOnce()
    {
        using var store = new InputStateStore();
        var snapshots = new List<InputSnapshot>();
        store.StateChanged += (_, snapshot) => snapshots.Add(snapshot);

        var faceSouth = PadId("Pad.FaceSouth");
        var leftTrigger = PadId("Pad.LeftTrigger", InputKind.Trigger);
        store.ApplyGamepadSnapshot(
            "controller",
            new[]
            {
                new GamepadInputReading(faceSouth, true, 0),
                new GamepadInputReading(leftTrigger, true, 0.5),
            });

        Assert.Single(snapshots);
        Assert.True(store.IsGamepadPressed("Pad.FaceSouth"));
        Assert.True(store.IsGamepadPressed("pad.facesouth"));
        Assert.True(store.GetAnalogValue(faceSouth) == 0);
        Assert.Equal(0.5, store.GetGamepadAnalog("Pad.LeftTrigger"), 3);
        Assert.True(store.TryGetGamepadValue("Pad.LeftTrigger", out var value));
        Assert.True(value.IsPressed);
        Assert.False(store.TryGetGamepadValue("Pad.FaceEast", out _));

        var snapshot = snapshots[0];
        Assert.True(snapshot.IsPressed(faceSouth));
        Assert.True(snapshot.TryGetGamepadValue("Pad.FaceSouth", out var faceValue));
        Assert.True(faceValue.IsPressed);
        Assert.Equal(0.5, snapshot.GetAnalogValue(leftTrigger), 3);

        // A second snapshot replaces the whole device state: controls absent from it clear.
        store.ApplyGamepadSnapshot(
            "controller",
            new[]
            {
                new GamepadInputReading(faceSouth, false, 0),
            });

        Assert.Equal(2, snapshots.Count);
        Assert.False(store.IsGamepadPressed("Pad.FaceSouth"));
        Assert.False(store.TryGetGamepadValue("Pad.LeftTrigger", out _));
        Assert.False(snapshots[1].IsGamepadPressed("Pad.FaceSouth"));
        Assert.False(snapshots[1].TryGetGamepadValue("Pad.LeftTrigger", out _));
    }

    [Fact]
    public void KeyboardAndGamepadStates_AreIndependentAndClearablePerDevice()
    {
        using var store = new InputStateStore();
        var notifications = 0;
        store.StateChanged += (_, _) => notifications++;

        var key = KeyId(InputKey.K);
        var pad = PadId("Pad.FaceEast");
        store.UpdateKeyboard(key, true);
        store.UpdateGamepad(pad, true);
        store.UpdateGamepad(pad, true);
        Assert.Equal(3, notifications);

        Assert.True(store.IsKeyboardPressed("Key.K"));
        Assert.True(store.IsPressed(key));
        Assert.False(store.IsKeyboardPressed("Key.S"));
        Assert.True(store.IsGamepadPressed("Pad.FaceEast"));

        var snapshot = store.CreateSnapshot();
        Assert.True(snapshot.TryGetKeyboardValue("Key.K", out var keyboardValue));
        Assert.True(keyboardValue.IsPressed);
        Assert.False(snapshot.TryGetKeyboardValue("Key.S", out _));

        store.ClearDevice("keyboard");
        Assert.False(store.IsKeyboardPressed("Key.K"));
        Assert.True(store.IsGamepadPressed("Pad.FaceEast"));
        Assert.Equal(4, notifications);

        store.ClearDevice("controller");
        Assert.False(store.IsGamepadPressed("Pad.FaceEast"));
        Assert.Equal(5, notifications);

        // Clearing an unknown device is a no-op.
        store.ClearDevice("missing");
        Assert.Equal(5, notifications);
    }

    [Fact]
    public void DiscreteUpdates_UseProvidedEventTimestampForDeterministicTimelines()
    {
        using var store = new InputStateStore();
        InputSnapshot? observed = null;
        store.StateChanged += (_, snapshot) => observed = snapshot;

        var key = KeyId(InputKey.K);
        var mouse = MouseControls.ButtonSource(InputKey.MouseLeftButton, "mouse:test");
        const long keyTimestamp = 123_456_789L;
        const long mouseTimestamp = 123_456_999L;

        store.UpdateKeyboard(key, true, timestampTicks: keyTimestamp);
        Assert.NotNull(observed);
        Assert.Equal(keyTimestamp, observed!.Value.TimestampTicks);

        store.UpdateMouse(mouse, true, timestampTicks: mouseTimestamp);
        Assert.NotNull(observed);
        Assert.Equal(mouseTimestamp, observed!.Value.TimestampTicks);
        Assert.True(observed.Value.IsPressed(mouse));

        // Omitting the timestamp keeps the standalone-store behaviour of reading the system clock.
        var before = System.Diagnostics.Stopwatch.GetTimestamp();
        store.UpdateKeyboard(key, false);
        var after = System.Diagnostics.Stopwatch.GetTimestamp();
        Assert.InRange(observed!.Value.TimestampTicks, before, after);
    }

    [Fact]
    public void DisposedStore_IgnoresUpdatesAndRaisesNoEvents()
    {
        var store = new InputStateStore();
        var notifications = 0;
        store.StateChanged += (_, _) => notifications++;
        store.Dispose();

        store.UpdateKeyboard(KeyId(InputKey.S), true);
        store.ApplyGamepadSnapshot("controller", new[] { new GamepadInputReading(PadId("Pad.FaceSouth"), true, 0) });

        Assert.Equal(0, notifications);
        Assert.False(store.IsKeyboardPressed("Key.S"));
        Assert.False(store.IsGamepadPressed("Pad.FaceSouth"));
    }
}

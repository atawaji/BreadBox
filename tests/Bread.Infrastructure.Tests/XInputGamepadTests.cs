namespace Bread.Infrastructure.Tests;

using Bread.Core.Input;
using Bread.Infrastructure.XInput;

public class XInputGamepadMapperTests
{
    private static GamepadInputReading Find(IReadOnlyList<GamepadInputReading> readings, string semanticId) =>
        Assert.Single(readings, reading =>
            string.Equals(reading.InputId.SemanticId, semanticId, StringComparison.Ordinal));

    [Fact]
    public void Map_AllButtons_EmitSemanticReadings()
    {
        ushort buttons = XInputButtonFlags.A
            | XInputButtonFlags.B
            | XInputButtonFlags.X
            | XInputButtonFlags.Y
            | XInputButtonFlags.LeftShoulder
            | XInputButtonFlags.RightShoulder
            | XInputButtonFlags.Back
            | XInputButtonFlags.Start
            | XInputButtonFlags.LeftThumb
            | XInputButtonFlags.RightThumb
            | XInputButtonFlags.DPadUp
            | XInputButtonFlags.DPadDown
            | XInputButtonFlags.DPadLeft
            | XInputButtonFlags.DPadRight;
        var state = new XInputState
        {
            Gamepad = new XInputGamepad { Buttons = buttons },
        };

        var readings = XInputGamepadMapper.Map(state);

        Assert.Equal(22, readings.Count);
        var expected = new (ushort Flag, string Semantic)[]
        {
            (XInputButtonFlags.A, "Pad.FaceSouth"),
            (XInputButtonFlags.B, "Pad.FaceEast"),
            (XInputButtonFlags.X, "Pad.FaceWest"),
            (XInputButtonFlags.Y, "Pad.FaceNorth"),
            (XInputButtonFlags.LeftShoulder, "Pad.LeftShoulder"),
            (XInputButtonFlags.RightShoulder, "Pad.RightShoulder"),
            (XInputButtonFlags.Back, "Pad.MenuBack"),
            (XInputButtonFlags.Start, "Pad.MenuStart"),
            (XInputButtonFlags.LeftThumb, "Pad.LeftStickClick"),
            (XInputButtonFlags.RightThumb, "Pad.RightStickClick"),
            (XInputButtonFlags.DPadUp, "Pad.DPadUp"),
            (XInputButtonFlags.DPadDown, "Pad.DPadDown"),
            (XInputButtonFlags.DPadLeft, "Pad.DPadLeft"),
            (XInputButtonFlags.DPadRight, "Pad.DPadRight"),
        };

        foreach (var (_, semantic) in expected)
        {
            var reading = Find(readings, semantic);
            Assert.True(reading.IsPressed, semantic);
            Assert.Equal(0, reading.AnalogValue);
            Assert.Equal("controller", reading.InputId.DeviceId);
            Assert.Equal(InputKind.Button, reading.InputId.InputKind);
            Assert.NotEqual(0, reading.InputId.NativeCode);
            Assert.Equal(
                unchecked((int)XInputGamepadMapper.ComputeStableCode(semantic)),
                reading.InputId.NativeCode);
        }

        // A released controller reports every button as not pressed.
        var released = XInputGamepadMapper.Map(new XInputState());
        Assert.All(
            released.Where(reading => reading.InputId.InputKind == InputKind.Button),
            reading => Assert.False(reading.IsPressed));
        Assert.All(
            released.Where(reading => reading.InputId.InputKind != InputKind.Button),
            reading => Assert.False(reading.IsPressed));
    }

    [Fact]
    public void Map_Triggers_UseThresholdAndAnalogFraction()
    {
        var state = new XInputState
        {
            Gamepad = new XInputGamepad { LeftTrigger = 255, RightTrigger = 29 },
        };

        var readings = XInputGamepadMapper.Map(state);
        var left = Find(readings, "Pad.LeftTrigger");
        var right = Find(readings, "Pad.RightTrigger");

        Assert.Equal(InputKind.Trigger, left.InputId.InputKind);
        Assert.True(left.IsPressed);
        Assert.Equal(1.0, left.AnalogValue, 6);

        Assert.Equal(InputKind.Trigger, right.InputId.InputKind);
        Assert.False(right.IsPressed);
        Assert.Equal(29 / 255.0, right.AnalogValue, 6);
    }

    [Fact]
    public void Map_Sticks_ApplyDeadzonesAndNormalizeMagnitudeAndAxes()
    {
        var state = new XInputState
        {
            Gamepad = new XInputGamepad
            {
                ThumbLX = 32767,
                ThumbLY = 0,
                ThumbRX = 0,
                ThumbRY = -32767,
            },
        };

        var readings = XInputGamepadMapper.Map(state);
        var leftStick = Find(readings, "Pad.LeftStick");
        var leftX = Find(readings, "Pad.LeftStickX");
        var leftY = Find(readings, "Pad.LeftStickY");
        var rightStick = Find(readings, "Pad.RightStick");
        var rightX = Find(readings, "Pad.RightStickX");
        var rightY = Find(readings, "Pad.RightStickY");

        Assert.Equal(InputKind.Axis, leftStick.InputId.InputKind);
        Assert.True(leftStick.IsPressed);
        Assert.Equal(1.0, leftStick.AnalogValue, 6);
        Assert.True(leftX.IsPressed);
        Assert.Equal(1.0, leftX.AnalogValue, 6);
        Assert.False(leftY.IsPressed);
        Assert.Equal(0.0, leftY.AnalogValue, 6);

        Assert.True(rightStick.IsPressed);
        Assert.Equal(1.0, rightStick.AnalogValue, 6);
        Assert.False(rightX.IsPressed);
        Assert.Equal(0.0, rightX.AnalogValue, 6);
        Assert.True(rightY.IsPressed);
        Assert.Equal(-1.0, rightY.AnalogValue, 6);

        // Values inside each stick's radial deadzone produce neutral readings.
        var neutral = new XInputState
        {
            Gamepad = new XInputGamepad
            {
                ThumbLX = XInputGamepadMapper.LeftStickDeadzone,
                ThumbLY = 0,
                ThumbRX = 0,
                ThumbRY = XInputGamepadMapper.RightStickDeadzone - 1,
            },
        };

        var neutralReadings = XInputGamepadMapper.Map(neutral);
        Assert.False(Find(neutralReadings, "Pad.LeftStick").IsPressed);
        Assert.Equal(0.0, Find(neutralReadings, "Pad.LeftStickX").AnalogValue, 6);
        Assert.False(Find(neutralReadings, "Pad.RightStick").IsPressed);
        Assert.Equal(0.0, Find(neutralReadings, "Pad.RightStickY").AnalogValue, 6);
    }
}

public class XInputGamepadSourceTests
{
    private static XInputState State(ushort buttons = 0, byte leftTrigger = 0, short leftX = 0)
    {
        return new XInputState
        {
            Gamepad = new XInputGamepad
            {
                Buttons = buttons,
                LeftTrigger = leftTrigger,
                ThumbLX = leftX,
            },
        };
    }

    private static XInputGamepadSource CreateSource(params XInputState?[] slots)
    {
        return new XInputGamepadSource(
            stateReader: index => index < slots.Length ? slots[index] : null,
            pollInterval: TimeSpan.FromMilliseconds(20));
    }

    [Fact]
    public void Poll_WithNoController_DoesNotRaiseSnapshots()
    {
        using var source = CreateSource();
        var snapshots = new List<GamepadInputSnapshot>();
        source.SnapshotAvailable += (_, e) => snapshots.Add(e.Snapshot);

        Assert.False(source.Poll());
        Assert.False(source.Poll());

        Assert.Empty(snapshots);
        Assert.Null(source.ActiveDeviceId);
    }

    [Fact]
    public void Poll_RaisesOnlyWhenStateChanges()
    {
        using var source = CreateSource(State(XInputButtonFlags.A));
        var snapshots = new List<GamepadInputSnapshot>();
        source.SnapshotAvailable += (_, e) => snapshots.Add(e.Snapshot);

        Assert.True(source.Poll());
        Assert.False(source.Poll());

        var snapshot = Assert.Single(snapshots);
        Assert.True(snapshot.IsConnected);
        Assert.Equal(0, snapshot.DeviceIndex);
        Assert.Equal("controller", snapshot.DeviceId);
        Assert.Equal("controller", source.ActiveDeviceId);
        Assert.Contains(snapshot.Readings, reading =>
            reading.InputId.SemanticId == "Pad.FaceSouth" && reading.IsPressed);

        // A semantic change produces a new snapshot.
        var reader = new MutableReader(State(XInputButtonFlags.A));
        using var changing = new XInputGamepadSource(stateReader: reader.Read);
        var changingSnapshots = new List<GamepadInputSnapshot>();
        changing.SnapshotAvailable += (_, e) => changingSnapshots.Add(e.Snapshot);
        Assert.True(changing.Poll());
        reader.State = State(XInputButtonFlags.B);
        Assert.True(changing.Poll());
        Assert.Equal(2, changingSnapshots.Count);
        Assert.Contains(changingSnapshots[1].Readings, reading =>
            reading.InputId.SemanticId == "Pad.FaceEast" && reading.IsPressed);

        // An analog-only change also produces a new snapshot.
        reader.State = State(XInputButtonFlags.B, leftTrigger: 200);
        Assert.True(changing.Poll());
        Assert.Equal(3, changingSnapshots.Count);
        Assert.Contains(changingSnapshots[2].Readings, reading =>
            reading.InputId.SemanticId == "Pad.LeftTrigger" && reading.IsPressed);
    }

    [Fact]
    public void Poll_SelectsFirstConnectedSlotAndUsesItsDeviceIndex()
    {
        var reader = new MutableReader(null, State(XInputButtonFlags.X));
        using var source = new XInputGamepadSource(stateReader: reader.Read);
        var snapshots = new List<GamepadInputSnapshot>();
        source.SnapshotAvailable += (_, e) => snapshots.Add(e.Snapshot);

        Assert.True(source.Poll());
        Assert.Equal(1, snapshots[^1].DeviceIndex);
        Assert.Contains(snapshots[^1].Readings, reading =>
            reading.InputId.SemanticId == "Pad.FaceWest" && reading.IsPressed);

        // Slot 0 appears: the source follows the first connected controller.
        reader.Slot0 = State(XInputButtonFlags.Y);
        Assert.True(source.Poll());
        Assert.Equal(0, snapshots[^1].DeviceIndex);
        Assert.Contains(snapshots[^1].Readings, reading =>
            reading.InputId.SemanticId == "Pad.FaceNorth" && reading.IsPressed);
    }

    [Fact]
    public void Poll_DisconnectRaisesSingleDisconnectedSnapshot()
    {
        var reader = new MutableReader(State(XInputButtonFlags.A));
        using var source = new XInputGamepadSource(stateReader: reader.Read);
        var snapshots = new List<GamepadInputSnapshot>();
        source.SnapshotAvailable += (_, e) => snapshots.Add(e.Snapshot);

        Assert.True(source.Poll());
        reader.Slot0 = null;
        Assert.True(source.Poll());
        Assert.False(source.Poll());

        Assert.Equal(2, snapshots.Count);
        Assert.False(snapshots[1].IsConnected);
        Assert.Equal(0, snapshots[1].DeviceIndex);
        Assert.Empty(snapshots[1].Readings);
        Assert.Null(source.ActiveDeviceId);
    }

    [Fact]
    public void Poll_ReaderExceptionIsTreatedAsDisconnected()
    {
        using var source = new XInputGamepadSource(stateReader: index =>
            index == 0 ? throw new InvalidOperationException("boom") : State(XInputButtonFlags.A));
        var snapshots = new List<GamepadInputSnapshot>();
        source.SnapshotAvailable += (_, e) => snapshots.Add(e.Snapshot);

        Assert.True(source.Poll());
        Assert.Equal(1, Assert.Single(snapshots).DeviceIndex);
    }

    [Fact]
    public async Task StartAndStop_PollInBackgroundAndRaiseDisconnect()
    {
        var connected = new TaskCompletionSource<GamepadInputSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource<GamepadInputSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = new XInputGamepadSource(
            stateReader: _ => State(XInputButtonFlags.A),
            pollInterval: TimeSpan.FromHours(1));
        source.SnapshotAvailable += (_, e) =>
        {
            if (e.Snapshot.IsConnected)
            {
                connected.TrySetResult(e.Snapshot);
            }
            else
            {
                disconnected.TrySetResult(e.Snapshot);
            }
        };

        Assert.False(source.IsRunning);
        source.Start();
        source.Start();
        Assert.True(source.IsRunning);

        var snapshot = await connected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(snapshot.IsConnected);
        Assert.Equal("controller", source.ActiveDeviceId);

        source.Stop();
        Assert.False(source.IsRunning);
        Assert.Null(source.ActiveDeviceId);

        var disconnectSnapshot = await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(disconnectSnapshot.IsConnected);
        Assert.Equal(0, disconnectSnapshot.DeviceIndex);

        // Stopping an already stopped source is a no-op.
        source.Stop();
        Assert.False(source.IsRunning);
    }

    [Fact]
    public void Dispose_PreventsFurtherPolling()
    {
        var source = CreateSource(State(XInputButtonFlags.A));
        Assert.True(source.Poll());

        source.Dispose();
        source.Dispose();

        Assert.False(source.IsRunning);
        Assert.Null(source.ActiveDeviceId);
        Assert.False(source.Poll());
    }

    private sealed class MutableReader
    {
        public MutableReader(params XInputState?[] slots)
        {
            Slots = slots.Length == 0 ? new XInputState?[4] : slots;
        }

        private XInputState?[] Slots { get; }

        public XInputState? Slot0
        {
            get => Slots[0];
            set => Slots[0] = value;
        }

        public XInputState? State
        {
            get => Slots.Length > 0 ? Slots[0] : null;
            set => Slots[0] = value;
        }

        public XInputState? Read(int index) => index < Slots.Length ? Slots[index] : null;
    }
}

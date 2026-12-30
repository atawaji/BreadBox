namespace Bread.Application.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public class GamepadPassthroughHostTests
{
    private const string Contributor = ControllerOutputService.GamepadPassthroughContributor;

    private static GamepadInputReading PadReading(string semanticId, bool pressed = true, double analogValue = 0.0) =>
        new(new PhysicalInputId("controller", InputKind.Button, 1, semanticId), pressed, analogValue);

    private static GamepadInputSnapshot Snapshot(params GamepadInputReading[] readings) =>
        new(0, "controller", isConnected: true, readings);

    private static BreadHostOptions TwoSlotOptions(HostFixture fixture) => new()
    {
        PresetsFilePath = fixture.Options.PresetsFilePath,
        GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
        MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
        TrajectoriesFilePath = fixture.Options.TrajectoriesFilePath,
        MacrosFilePath = fixture.Options.MacrosFilePath,
        GameProfilePollInterval = fixture.Options.GameProfilePollInterval,
        InitialSlotCount = 2,
        EmulationManagerOptions = new EmulationManagerOptions
        {
            SuggestInputDevicesForNewSlots = true,
            MinimumStartStopInterval = TimeSpan.Zero,
        },
    };

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static void AddTwoSlotDevices(HostFixture fixture, out Keyboard keyboard1, out Keyboard keyboard2)
    {
        keyboard1 = TestDevices.CreateKeyboard(1);
        keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(12));
    }

    [Fact]
    public void DisabledPassthrough_DoesNotDriveVirtualGamepad()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var source = new FakeGamepadInputSource();
        using var host = fixture.CreateHost(gamepadSource: source);
        try
        {
            Assert.False(host.IsGamepadPassthroughEnabled);
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            source.RaiseSnapshot(Snapshot(
                PadReading("Pad.FaceSouth"),
                PadReading("Pad.DPadLeft"),
                PadReading("Pad.LeftTrigger", analogValue: 1.0),
                PadReading("Pad.LeftStickX", analogValue: 1.0)));

            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, gamepad.GetDpadState());
            Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
            Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.False(slot.Output.GetButtonState(Contributor, (uint)XboxButton.A));
            Assert.Equal(0, slot.Output.ActiveContributorCount);
        }
        finally
        {
            host.StopEmulation();
        }
    }

    [Fact]
    public void EnabledPassthrough_AppliesSnapshotToSelectedSlotAndDisablingReleases()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var source = new FakeGamepadInputSource();
        using var host = fixture.CreateHost(gamepadSource: source);
        try
        {
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.SetGamepadPassthrough(true);
            Assert.True(host.IsGamepadPassthroughEnabled);

            source.RaiseSnapshot(Snapshot(
                PadReading("Pad.FaceSouth"),
                PadReading("Pad.DPadUp"),
                PadReading("Pad.LeftTrigger", analogValue: 1.0),
                PadReading("Pad.LeftStickY", analogValue: -1.0)));

            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());
            Assert.Equal(255, gamepad.GetTriggerState((uint)XboxTrigger.Left));
            Assert.Equal((short)-32767, gamepad.GetAxisState((uint)XboxAxis.Y));

            host.SetGamepadPassthrough(false);
            Assert.False(host.IsGamepadPassthroughEnabled);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, gamepad.GetDpadState());
            Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
            Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.Y));
            Assert.False(slot.Output.GetButtonState(Contributor, (uint)XboxButton.A));

            // Snapshots after disabling must not re-apply.
            source.RaiseSnapshot(Snapshot(PadReading("Pad.FaceSouth")));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            host.StopEmulation();
        }
    }

    [Fact]
    public void DisconnectedSnapshot_ReleasesPassthrough()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var source = new FakeGamepadInputSource();
        using var host = fixture.CreateHost(gamepadSource: source);
        try
        {
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.SetGamepadPassthrough(true);
            source.RaiseSnapshot(Snapshot(PadReading("Pad.FaceNorth")));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.Y));

            source.RaiseSnapshot(GamepadInputSnapshot.Disconnected(0, "controller"));

            Assert.False(gamepad.GetButtonState((uint)XboxButton.Y));
            Assert.Equal(0, slot.Output.ActiveContributorCount);
        }
        finally
        {
            host.StopEmulation();
        }
    }

    [Fact]
    public void StoppingEmulation_ReleasesPassthroughAndIgnoresSnapshotsUntilRestart()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var source = new FakeGamepadInputSource();
        using var host = fixture.CreateHost(gamepadSource: source);
        try
        {
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.SetGamepadPassthrough(true);
            source.RaiseSnapshot(Snapshot(
                PadReading("Pad.FaceEast"),
                PadReading("Pad.LeftStickX", analogValue: 0.5)));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
            Assert.Equal((short)16384, gamepad.GetAxisState((uint)XboxAxis.X));

            host.StopEmulation();

            Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
            Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.Equal(0, slot.Output.ActiveContributorCount);

            // While stopped a snapshot is not applied and does not persist a held state.
            source.RaiseSnapshot(Snapshot(PadReading("Pad.FaceSouth")));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot.Output.ActiveContributorCount);

            // The latest connected snapshot is applied when emulation restarts.
            host.StartEmulation();
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public void SwitchingSelectedSlot_MovesPassthroughAndReleasesPreviousSlot()
    {
        using var fixture = new HostFixture();
        AddTwoSlotDevices(fixture, out var keyboard1, out var keyboard2);
        var source = new FakeGamepadInputSource();
        using var host = fixture.CreateHost(TwoSlotOptions(fixture), gamepadSource: source);
        try
        {
            Assert.True(host.SelectDevicesForSlot(1, keyboard1, Mouse.None));
            Assert.True(host.SelectDevicesForSlot(2, keyboard2, Mouse.None));
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();

            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var slot2 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 2);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);
            var gamepad2 = Assert.IsType<FakeVirtualGamepad>(slot2.Gamepad);

            host.SetGamepadPassthrough(true);
            source.RaiseSnapshot(Snapshot(
                PadReading("Pad.FaceSouth"),
                PadReading("Pad.LeftTrigger", analogValue: 1.0)));

            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.Equal(255, gamepad1.GetTriggerState((uint)XboxTrigger.Left));
            Assert.False(slot1.Output.GetButtonState(Contributor, (uint)XboxButton.B));
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot2.Output.ActiveContributorCount);

            Assert.True(host.SetSelectedSlot(2));

            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, gamepad1.GetTriggerState((uint)XboxTrigger.Left));
            Assert.Equal(0, slot1.Output.ActiveContributorCount);
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.A));
            Assert.Equal(255, gamepad2.GetTriggerState((uint)XboxTrigger.Left));

            source.RaiseSnapshot(Snapshot(PadReading("Pad.FaceEast")));

            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.B));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.B));
        }
        finally
        {
            host.StopEmulation();
        }
    }

    [Fact]
    public void SnapshotDuringSlotReplacement_DoesNotThrowAndReappliesToNewSlot()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var source = new FakeGamepadInputSource();
        var replaced = false;
        BreadHost? host = null;
        IEmulationSlot? replacedSlot = null;
        HookedVirtualGamepad? replacedGamepad = null;
        var firstGamepad = true;

        IVirtualGamepad Factory(uint userIndex)
        {
            var hooked = new HookedVirtualGamepad(fixture.CreateGamepad(userIndex));
            if (firstGamepad)
            {
                firstGamepad = false;
                hooked.OnSetButtonState = (_, _) =>
                {
                    if (replaced || host is null)
                    {
                        return;
                    }

                    replaced = true;
                    var slots = host.EmulationManager.Slots;
                    const int index = 0;
                    var oldSlot = slots[index];
                    oldSlot.Output.ResetAll();
                    replacedGamepad = new HookedVirtualGamepad(fixture.CreateGamepad(oldSlot.SlotNumber));
                    replacedSlot = new EmulationSlot(
                        oldSlot.SlotNumber,
                        replacedGamepad,
                        oldSlot.Keyboard,
                        oldSlot.Mouse,
                        oldSlot.Preset);
                    slots[index] = replacedSlot;
                };
            }

            return hooked;
        }

        host = new BreadHost(
            fixture.Options,
            fixture.Monitor,
            fixture.Bus,
            Factory,
            fixture.Masking,
            fixture.Processes,
            fixture.Time,
            loggerFactory: null,
            gamepadSource: source);
        try
        {
            host.StartEmulation();
            var originalSlot = Assert.Single(host.EmulationManager.Slots);
            host.SetGamepadPassthrough(true);

            // The slot replacement happens inside the gamepad write caused by this snapshot,
            // simulating a slot reset racing an XInput frame.
            var exception = Record.Exception(() => source.RaiseSnapshot(Snapshot(
                PadReading("Pad.FaceSouth"),
                PadReading("Pad.DPadRight"))));

            Assert.Null(exception);
            Assert.True(replaced);
            Assert.NotNull(replacedSlot);
            Assert.NotNull(replacedGamepad);
            var currentSlot = Assert.Single(host.EmulationManager.Slots);
            Assert.Same(replacedSlot, currentSlot);
            Assert.NotSame(originalSlot, currentSlot);
            Assert.False(originalSlot.Output.GetButtonState(Contributor, (uint)XboxButton.A));
            Assert.False(originalSlot.Output.GetAxisState((uint)XboxAxis.X) != 0);
            Assert.Equal(0, originalSlot.Output.ActiveContributorCount);

            // The frame is reapplied to the replacement slot, and later frames follow it.
            Assert.True(currentSlot.Output.GetButtonState(Contributor, (uint)XboxButton.A));
            Assert.Equal((int)XboxDpadDirection.Right, currentSlot.Gamepad.GetDpadState());

            source.RaiseSnapshot(Snapshot(PadReading("Pad.FaceEast")));
            Assert.False(currentSlot.Gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(currentSlot.Gamepad.GetButtonState((uint)XboxButton.B));
            Assert.Equal(0, currentSlot.Gamepad.GetDpadState());
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public void EnablingBeforeEmulation_AppliesLastConnectedSnapshotOnStart()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var source = new FakeGamepadInputSource();
        using var host = fixture.CreateHost(gamepadSource: source);
        try
        {
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            source.RaiseSnapshot(Snapshot(PadReading("Pad.FaceSouth")));
            host.SetGamepadPassthrough(true);

            // Emulation has not started: nothing may be applied yet.
            Assert.False(host.IsEmulationStarted);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot.Output.ActiveContributorCount);

            host.StartEmulation();

            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.B));

            host.StopEmulation();

            // A disconnected snapshot before start leaves the controller neutral.
            source.RaiseSnapshot(GamepadInputSnapshot.Disconnected(0, "controller"));
            host.StartEmulation();
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot.Output.ActiveContributorCount);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    private sealed class HookedVirtualGamepad : IVirtualGamepad
    {
        private readonly FakeVirtualGamepad _inner;

        public HookedVirtualGamepad(FakeVirtualGamepad inner) => _inner = inner;

        public Action<uint, bool>? OnSetButtonState { get; set; }

        public event EventHandler? Disconnected
        {
            add => _inner.Disconnected += value;
            remove => _inner.Disconnected -= value;
        }

        public uint UserIndex => _inner.UserIndex;

        public string FriendlyName => _inner.FriendlyName;

        public bool Exists => _inner.Exists;

        public bool IsOwned => _inner.IsOwned;

        public uint LedNumber
        {
            get => _inner.LedNumber;
            set => _inner.LedNumber = value;
        }

        public bool PlugIn() => _inner.PlugIn();

        public bool Unplug(bool isForced) => _inner.Unplug(isForced);

        public bool SetButtonState(uint button, bool value)
        {
            var result = _inner.SetButtonState(button, value);
            OnSetButtonState?.Invoke(button, value);
            return result;
        }

        public bool SetTriggerState(uint trigger, byte value) => _inner.SetTriggerState(trigger, value);

        public bool SetDpadState(int value) => _inner.SetDpadState(value);

        public bool SetAxisState(uint axis, short value) => _inner.SetAxisState(axis, value);

        public bool SetCustomFunctionState(uint function, bool value) =>
            _inner.SetCustomFunctionState(function, value);

        public bool GetButtonState(uint button) => _inner.GetButtonState(button);

        public byte GetTriggerState(uint trigger) => _inner.GetTriggerState(trigger);

        public int GetDpadState() => _inner.GetDpadState();

        public short GetAxisState(uint axis) => _inner.GetAxisState(axis);

        public bool GetCustomFunctionState(uint function) => _inner.GetCustomFunctionState(function);
    }
}

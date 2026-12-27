namespace Bread.Core.Tests;

using System.Collections.ObjectModel;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;

public class EmulationManagerTests
{
    private static void RequestReset(IEmulationSlot slot) => ((EmulationSlot)slot).RequestReset();

    private sealed class Harness : IDisposable
    {
        public Harness(
            EmulationManagerOptions? options = null,
            bool withInputManager = true,
            bool withXInputBus = true)
        {
            Input = withInputManager ? new InputManager(Monitor) : null;
            Manager = new EmulationManager(
                Slots,
                userIndex =>
                {
                    var gamepad = new FakeVirtualGamepad(userIndex);
                    CreatedGamepads.Add(gamepad);
                    return gamepad;
                },
                Input,
                withXInputBus ? XInputBus : null,
                options,
                logger: null,
                timeProvider: Time);
        }

        public FakeInputMonitor Monitor { get; } = new();

        public InputManager? Input { get; }

        public FakeXInputBus XInputBus { get; } = new();

        public FakeTimeProvider Time { get; } = new();

        public ObservableCollection<IEmulationSlot> Slots { get; } = new();

        public List<FakeVirtualGamepad> CreatedGamepads { get; } = new();

        public EmulationManager Manager { get; }

        public FakeVirtualGamepad AddSlot(
            uint slotNumber = 1,
            Keyboard? keyboard = null,
            Mouse? mouse = null,
            IPreset? preset = null,
            Action<FakeVirtualGamepad>? configure = null)
        {
            var gamepad = new FakeVirtualGamepad(slotNumber);
            configure?.Invoke(gamepad);
            Slots.Add(new EmulationSlot(
                slotNumber,
                gamepad,
                keyboard ?? TestDevices.CreateKeyboard(slotNumber),
                mouse ?? Mouse.None,
                preset ?? Preset.Default));
            return gamepad;
        }

        public void Dispose()
        {
            Manager.Dispose();
            Input?.Dispose();
        }
    }

    [Fact]
    public void Constructor_RejectsNullArguments_AndStartsStopped()
    {
        var slots = new ObservableCollection<IEmulationSlot>();

        Assert.Throws<ArgumentNullException>(() => new EmulationManager(null!, _ => new FakeVirtualGamepad(1)));
        Assert.Throws<ArgumentNullException>(() => new EmulationManager(slots, null!));

        using var harness = new Harness();
        Assert.False(harness.Manager.IsEmulationStarted);
        Assert.False(harness.Manager.IsStarted);
        Assert.Same(harness.Slots, harness.Manager.Slots);
    }

    [Fact]
    public void Start_PlugsInAllSlotsLocksThemAndRaisesEmulationStarted()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        var gamepad2 = h.AddSlot(2);
        var startedCount = 0;
        var changedProperties = new List<string?>();
        h.Manager.EmulationStarted += (_, _) => startedCount++;
        h.Manager.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        h.Manager.Start();

        Assert.True(h.Manager.IsStarted);
        Assert.True(h.Manager.IsEmulationStarted);
        Assert.Equal(1, startedCount);
        Assert.Equal(1, gamepad1.PlugInCallCount);
        Assert.Equal(1, gamepad2.PlugInCallCount);
        Assert.True(gamepad1.IsOwned);
        Assert.True(gamepad2.IsOwned);
        Assert.All(h.Slots, slot => Assert.True(slot.IsLocked));
        Assert.Equal(1, h.XInputBus.ClearAllTagsCount);
        Assert.Equal(2, changedProperties.Count);
        Assert.Contains("IsEmulationStarted", changedProperties);
        Assert.Contains("IsStarted", changedProperties);
    }

    [Fact]
    public void Start_WhenAlreadyStarted_ThrowsEmulationException()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();
        h.Manager.Start();

        Assert.Throws<EmulationException>(() => h.Manager.Start());
        Assert.Equal(1, gamepad.PlugInCallCount);
    }

    [Fact]
    public void Start_WithMouseOnlySlot_IsAllowed()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot(keyboard: Keyboard.None, mouse: TestDevices.CreateMouse());

        h.Manager.Start();

        Assert.True(h.Manager.IsEmulationStarted);
        Assert.Equal(1, gamepad.PlugInCallCount);
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
    }

    [Fact]
    public void Start_WithEmptySlots_StartsAndStopRaisesEvent()
    {
        using var h = new Harness();
        var stoppedCount = 0;
        h.Manager.EmulationStopped += (_, _) => stoppedCount++;

        h.Manager.Start();
        Assert.True(h.Manager.IsEmulationStarted);

        h.Manager.Stop();
        Assert.False(h.Manager.IsEmulationStarted);
        Assert.Equal(1, stoppedCount);
    }

    [Fact]
    public void Stop_UnplugsOwnedGamepadsClearsLedsAndTagsAndUnlocksSlots()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1, configure: g => g.OnPlugIn = plugged => plugged.LedNumber = 2);
        var gamepad2 = h.AddSlot(2);
        var stoppedCount = 0;
        h.Manager.EmulationStopped += (_, _) => stoppedCount++;

        h.Manager.Start();
        // Simulate a controller which somehow is no longer owned by this process.
        gamepad2.IsOwned = false;
        Assert.Equal(2u, gamepad1.LedNumber);

        h.Manager.Stop();

        Assert.False(h.Manager.IsStarted);
        Assert.Equal(1, stoppedCount);
        Assert.Equal(1, gamepad1.UnplugCallCount);
        Assert.True(gamepad1.LastUnplugWasForced);
        Assert.False(gamepad1.IsOwned);
        Assert.Equal(0u, gamepad1.LedNumber);
        Assert.Equal(0, gamepad2.UnplugCallCount);
        Assert.Equal(0u, gamepad2.LedNumber);
        Assert.Equal(new uint[] { 2 }, h.XInputBus.ClearedLeds);
        Assert.Equal(2, h.XInputBus.ClearAllTagsCount);
        Assert.All(h.Slots, slot => Assert.False(slot.IsLocked));
    }

    [Fact]
    public void Stop_WhenNotStarted_DoesNothing()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();
        var stoppedCount = 0;
        h.Manager.EmulationStopped += (_, _) => stoppedCount++;

        h.Manager.Stop();

        Assert.Equal(0, stoppedCount);
        Assert.Equal(0, gamepad.UnplugCallCount);
    }

    [Fact]
    public void StartStopThrottle_RequiresMinimumInterval_UnlessForced()
    {
        using var h = new Harness();
        h.AddSlot();
        h.Manager.Start();
        h.Manager.Stop();

        Assert.Throws<EmulationException>(() => h.Manager.Start());

        h.Time.UtcNow = h.Time.UtcNow.AddSeconds(4);
        Assert.Throws<EmulationException>(() => h.Manager.Start());

        h.Time.UtcNow = h.Time.UtcNow.AddSeconds(1);
        h.Manager.Start();
        h.Manager.Stop();

        // Forced start ignores the throttle interval.
        h.Time.UtcNow = h.Time.UtcNow.AddMilliseconds(1);
        h.Manager.Start(forced: true);
        Assert.True(h.Manager.IsEmulationStarted);
    }

    [Fact]
    public void Start_WithInvalidatedSlot_ThrowsSlotInvalidatedExceptionWithoutPluggingIn()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        var gamepad2 = h.AddSlot(2);
        h.Slots[0].InvalidateReason = SlotInvalidationReason.Keyboard_Unplugged;
        h.Slots[1].InvalidateReason = SlotInvalidationReason.Mouse_Unplugged;
        var startedCount = 0;
        h.Manager.EmulationStarted += (_, _) => startedCount++;

        var exception = Assert.Throws<SlotInvalidatedException>(() => h.Manager.Start());

        Assert.Contains("Slot #1 [Keyboard_Unplugged]", exception.Message);
        Assert.Contains("Slot #2 [Mouse_Unplugged]", exception.Message);
        Assert.Equal(0, gamepad1.PlugInCallCount);
        Assert.Equal(0, gamepad2.PlugInCallCount);
        Assert.False(h.Manager.IsStarted);
        Assert.Equal(0, startedCount);
    }

    [Fact]
    public void Start_WithMissingInputDevice_InvalidatesSlotAndRollsBackPluggedGamepads()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1, configure: g => g.OnPlugIn = plugged => plugged.LedNumber = 3);
        var gamepad2 = h.AddSlot(2, keyboard: Keyboard.None, mouse: Mouse.None);

        var exception = Assert.Throws<SlotInvalidatedException>(() => h.Manager.Start());

        Assert.Contains("Slot #2", exception.Message);
        Assert.Equal(SlotInvalidationReason.No_Input_Device_Selected, h.Slots[1].InvalidateReason);
        Assert.Equal(0, gamepad2.PlugInCallCount);

        // Slot 1 was plugged in and must be rolled back completely.
        Assert.Equal(1, gamepad1.PlugInCallCount);
        Assert.Equal(1, gamepad1.UnplugCallCount);
        Assert.True(gamepad1.LastUnplugWasForced);
        Assert.False(gamepad1.IsOwned);
        Assert.Equal(0u, gamepad1.LedNumber);
        Assert.False(h.Slots[0].IsLocked);
        Assert.Equal(new uint[] { 3 }, h.XInputBus.ClearedLeds);
        Assert.Equal(2, h.XInputBus.ClearAllTagsCount);
        Assert.False(h.Manager.IsStarted);

        // Disconnected handlers were detached during rollback.
        gamepad1.RaiseDisconnected();
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
    }

    [Fact]
    public void Start_WhenPlugInReturnsFalse_SetsReasonAndRollsBack()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        var gamepad2 = h.AddSlot(2, configure: g => g.PlugInResult = false);
        var startedCount = 0;
        h.Manager.EmulationStarted += (_, _) => startedCount++;

        h.Manager.Start();

        Assert.False(h.Manager.IsStarted);
        Assert.Equal(0, startedCount);
        Assert.Equal(SlotInvalidationReason.Controller_Plug_In_Failed, h.Slots[1].InvalidateReason);
        Assert.False(h.Slots[1].IsLocked);
        Assert.Equal(0, gamepad2.UnplugCallCount);

        Assert.Equal(1, gamepad1.UnplugCallCount);
        Assert.True(gamepad1.LastUnplugWasForced);
        Assert.False(h.Slots[0].IsLocked);
        Assert.Equal(2, h.XInputBus.ClearAllTagsCount);
    }

    public static TheoryData<GamepadException, SlotInvalidationReason> GamepadExceptionMappings => new()
    {
        { new VirtualBusNotInstalledException("x"), SlotInvalidationReason.VirtualBus_Not_Installed },
        { new XboxAccessoriesNotInstalledException("x"), SlotInvalidationReason.Additional_Drivers_Not_Installed },
        { new VirtualBusFullException("x"), SlotInvalidationReason.VirtualBus_Full },
        { new GamepadIsInUseException("x"), SlotInvalidationReason.Controller_Already_Plugged_In },
        { new GamepadOwnedException("x"), SlotInvalidationReason.Controller_In_Use },
        { new XinputSlotsFullException("x"), SlotInvalidationReason.XinputBus_Full },
        { new GamepadException("x"), SlotInvalidationReason.Controller_Plug_In_Failed }
    };

    [Theory]
    [MemberData(nameof(GamepadExceptionMappings))]
    public void Start_WhenPlugInThrowsGamepadException_MapsReasonAndRollsBack(
        GamepadException exception,
        SlotInvalidationReason expectedReason)
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        var gamepad2 = h.AddSlot(2, configure: g => g.PlugInException = exception);

        var thrown = Assert.ThrowsAny<GamepadException>(() => h.Manager.Start());

        Assert.Same(exception, thrown);
        Assert.Equal(expectedReason, h.Slots[1].InvalidateReason);
        Assert.Equal(1, gamepad1.UnplugCallCount);
        Assert.True(gamepad1.LastUnplugWasForced);
        Assert.False(h.Manager.IsStarted);
    }

    [Fact]
    public void Start_WhenPlugInThrowsUnexpectedException_MapsToPlugInFailedAndRethrows()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        var unexpected = new InvalidOperationException("boom");
        h.AddSlot(2, configure: g => g.PlugInException = unexpected);

        var thrown = Assert.Throws<InvalidOperationException>(() => h.Manager.Start());

        Assert.Same(unexpected, thrown);
        Assert.Equal(SlotInvalidationReason.Controller_Plug_In_Failed, h.Slots[1].InvalidateReason);
        Assert.Equal(1, gamepad1.UnplugCallCount);
        Assert.False(h.Manager.IsStarted);
    }

    [Fact]
    public void Start_WhenXInputBusHasTooFewEmptySlots_ThrowsXinputSlotsFullException()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        h.AddSlot(2);
        h.AddSlot(3);
        h.XInputBus.EmptySlotsCount = 2;
        h.XInputBus.MaxControllers = 4;

        var exception = Assert.Throws<XinputSlotsFullException>(() => h.Manager.Start());

        Assert.Contains("4 xinput controllers", exception.Message);
        Assert.Contains("2 xinput controller(s) connected", exception.Message);
        Assert.Contains("3 more controller(s)", exception.Message);
        Assert.Equal(0, gamepad1.PlugInCallCount);
        Assert.False(h.Manager.IsStarted);

        // Fits exactly when there are enough free XInput slots.
        h.XInputBus.EmptySlotsCount = 3;
        h.Manager.Start(forced: true);
        Assert.True(h.Manager.IsStarted);
    }

    [Fact]
    public void Start_WithoutXInputBus_SkipsXInputCapacityCheck()
    {
        using var h = new Harness(withXInputBus: false);
        h.AddSlot(1);
        h.AddSlot(2);
        h.AddSlot(3);
        h.AddSlot(4);

        h.Manager.Start();

        Assert.True(h.Manager.IsStarted);
    }

    [Fact]
    public void ChangeSlotsCountBy_AddsSequentialSlotNumbersAndCalculatesWrappedUserIndexes()
    {
        using var h = new Harness(new EmulationManagerOptions
        {
            StartingVirtualControllerUserIndex = 3,
            SuggestInputDevicesForNewSlots = false
        });

        h.Manager.ChangeSlotsCountBy(2);

        Assert.Equal(2, h.Slots.Count);
        Assert.Equal(new uint[] { 1, 2 }, h.Slots.Select(s => s.SlotNumber));
        Assert.Equal(new uint[] { 3, 4 }, h.CreatedGamepads.Select(g => g.UserIndex));
        Assert.All(h.Slots, slot =>
        {
            Assert.Same(Keyboard.None, slot.Keyboard);
            Assert.Same(Mouse.None, slot.Mouse);
            Assert.Same(Preset.Default, slot.Preset);
            Assert.Equal(SlotInvalidationReason.None, slot.InvalidateReason);
        });

        h.Manager.ChangeSlotsCountBy(2);

        Assert.Equal(new uint[] { 1, 2, 3, 4 }, h.Slots.Select(s => s.SlotNumber));
        Assert.Equal(new uint[] { 3, 4, 1, 2 }, h.CreatedGamepads.Select(g => g.UserIndex));
    }

    [Theory]
    [InlineData(1, new uint[] { 1, 2, 3, 4 })]
    [InlineData(0, new uint[] { 1, 2, 3, 4 })]
    [InlineData(4, new uint[] { 4, 1, 2, 3 })]
    public void ChangeSlotsCountBy_MapsUserIndexesForStartingOffset(int startingUserIndex, uint[] expectedUserIndexes)
    {
        using var h = new Harness(new EmulationManagerOptions
        {
            StartingVirtualControllerUserIndex = startingUserIndex,
            SuggestInputDevicesForNewSlots = false
        });

        h.Manager.ChangeSlotsCountBy(4);

        Assert.Equal(expectedUserIndexes, h.CreatedGamepads.Select(g => g.UserIndex));
    }

    [Fact]
    public void ChangeSlotsCountBy_CannotExceedMaximumSlots()
    {
        using var h = new Harness(new EmulationManagerOptions { SuggestInputDevicesForNewSlots = false });
        h.Manager.ChangeSlotsCountBy(3);

        var exception = Assert.Throws<NotSupportedException>(() => h.Manager.ChangeSlotsCountBy(2));

        Assert.Contains("4 emulation slots", exception.Message);
        Assert.Equal(3, h.Slots.Count);

        h.Manager.ChangeSlotsCountBy(1);
        Assert.Equal(4, h.Slots.Count);
        Assert.Throws<NotSupportedException>(() => h.Manager.ChangeSlotsCountBy(1));
    }

    [Fact]
    public void ChangeSlotsCountBy_ZeroIsNoOp_AndNegativeRemovesFromTheEnd()
    {
        using var h = new Harness(new EmulationManagerOptions { SuggestInputDevicesForNewSlots = false });
        h.Manager.ChangeSlotsCountBy(3);
        var original = h.Slots.ToList();

        h.Manager.ChangeSlotsCountBy(0);
        Assert.Equal(original, h.Slots);

        h.Manager.ChangeSlotsCountBy(-1);
        Assert.Equal(2, h.Slots.Count);
        Assert.Same(original[0], h.Slots[0]);
        Assert.Same(original[1], h.Slots[1]);

        var exception = Assert.Throws<NotSupportedException>(() => h.Manager.ChangeSlotsCountBy(-5));
        Assert.Contains("at least one", exception.Message);
        Assert.Equal(2, h.Slots.Count);

        h.Manager.ChangeSlotsCountBy(-1);
        Assert.Single(h.Slots);
        Assert.Throws<NotSupportedException>(() => h.Manager.ChangeSlotsCountBy(-1));
        Assert.Single(h.Slots);
    }

    [Fact]
    public void ChangeSlotsCountBy_WithSuggestion_AssignsEachFreeDeviceOnlyOnce()
    {
        using var h = new Harness();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        var mouse1 = TestDevices.CreateMouse(11);
        var mouse2 = TestDevices.CreateMouse(12);
        h.Monitor.KeyboardsList.Add(keyboard1);
        h.Monitor.KeyboardsList.Add(keyboard2);
        h.Monitor.MiceList.Add(mouse1);
        h.Monitor.MiceList.Add(mouse2);
        h.Monitor.RaiseDeviceChanged(keyboard2, isRemoved: false);

        h.Manager.ChangeSlotsCountBy(3);

        Assert.Equal(3, h.Slots.Count);
        Assert.Same(keyboard1, h.Slots[0].Keyboard);
        Assert.Same(mouse1, h.Slots[0].Mouse);
        Assert.Same(keyboard2, h.Slots[1].Keyboard);
        Assert.Same(mouse2, h.Slots[1].Mouse);
        Assert.Same(Keyboard.None, h.Slots[2].Keyboard);
        Assert.Same(Mouse.None, h.Slots[2].Mouse);
    }

    [Fact]
    public void ChangeSlotsCountBy_WithSuggestionDisabled_LeavesDevicesUnset()
    {
        using var h = new Harness(new EmulationManagerOptions { SuggestInputDevicesForNewSlots = false });
        h.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        h.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        h.Monitor.RaiseDeviceChanged(TestDevices.CreateKeyboard(1), isRemoved: false);

        h.Manager.ChangeSlotsCountBy(1);

        Assert.Same(Keyboard.None, h.Slots[0].Keyboard);
        Assert.Same(Mouse.None, h.Slots[0].Mouse);
    }

    [Fact]
    public void ChangeSlotsCountBy_WithoutInputManager_LeavesDevicesUnset()
    {
        using var h = new Harness(withInputManager: false);
        h.Manager.ChangeSlotsCountBy(1);

        Assert.Same(Keyboard.None, h.Slots[0].Keyboard);
        Assert.Same(Mouse.None, h.Slots[0].Mouse);
    }

    [Fact]
    public void SlotResetRequest_ReplacesInvalidatedSlotAndPreservesConfiguration()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot(1, keyboard: TestDevices.CreateKeyboard(1), mouse: TestDevices.CreateMouse(11), preset: new Preset { Name = "mine" });
        var oldSlot = h.Slots[0];
        oldSlot.InvalidateReason = SlotInvalidationReason.Controller_Unplugged;
        var resetCount = 0;
        h.Slots.CollectionChanged += (_, _) => resetCount++;

        RequestReset(oldSlot);

        Assert.Equal(1, resetCount);
        Assert.Single(h.Slots);
        var newSlot = h.Slots[0];
        Assert.NotSame(oldSlot, newSlot);
        Assert.Equal(oldSlot.SlotNumber, newSlot.SlotNumber);
        Assert.Same(gamepad, newSlot.Gamepad);
        Assert.Same(oldSlot.Keyboard, newSlot.Keyboard);
        Assert.Same(oldSlot.Mouse, newSlot.Mouse);
        Assert.Same(oldSlot.Preset, newSlot.Preset);
        Assert.Equal(SlotInvalidationReason.None, newSlot.InvalidateReason);
        Assert.False(newSlot.IsLocked);

        // The replaced slot must no longer be tracked by the manager.
        RequestReset(oldSlot);
        Assert.Single(h.Slots);
        Assert.Same(newSlot, h.Slots[0]);
        Assert.Equal(1, resetCount);
    }

    [Theory]
    [InlineData(SlotInvalidationReason.Controller_Unplugged)]
    [InlineData(SlotInvalidationReason.Controller_Already_Plugged_In)]
    [InlineData(SlotInvalidationReason.Controller_In_Use)]
    [InlineData(SlotInvalidationReason.Controller_Plug_In_Failed)]
    public void SlotResetRequest_ForControllerProblems_UnplugsExistingGamepadFirst(SlotInvalidationReason reason)
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();
        var oldSlot = h.Slots[0];
        gamepad.Exists = true;
        oldSlot.InvalidateReason = reason;

        RequestReset(oldSlot);

        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.True(gamepad.LastUnplugWasForced);
        Assert.Single(h.Slots);
        Assert.NotSame(oldSlot, h.Slots[0]);
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
        Assert.Same(gamepad, h.Slots[0].Gamepad);
    }

    [Fact]
    public void SlotResetRequest_WhenForcedUnplugFails_KeepsSlotUntouched()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();
        var oldSlot = h.Slots[0];
        gamepad.Exists = true;
        gamepad.UnplugResult = false;
        oldSlot.InvalidateReason = SlotInvalidationReason.Controller_Unplugged;

        RequestReset(oldSlot);

        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.Single(h.Slots);
        Assert.Same(oldSlot, h.Slots[0]);
        Assert.Equal(SlotInvalidationReason.Controller_Unplugged, oldSlot.InvalidateReason);
    }

    [Fact]
    public void SlotResetRequest_ClearsUnpluggedDevicesAndKeepsTheOther()
    {
        using var h = new Harness();
        var keyboard = TestDevices.CreateKeyboard(1);
        var mouse = TestDevices.CreateMouse(11);

        h.AddSlot(1, keyboard: keyboard, mouse: mouse);
        h.Slots[0].InvalidateReason = SlotInvalidationReason.Keyboard_Unplugged;
        RequestReset(h.Slots[0]);

        Assert.Same(Keyboard.None, h.Slots[0].Keyboard);
        Assert.Same(mouse, h.Slots[0].Mouse);
        Assert.Same(Preset.Default, h.Slots[0].Preset);
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
    }

    [Fact]
    public void SlotResetRequest_ClearsMouseWhenMouseWasUnplugged_AndClearsBothForNoDeviceSelected()
    {
        using var h = new Harness();
        var keyboard = TestDevices.CreateKeyboard(1);
        var mouse = TestDevices.CreateMouse(11);
        h.AddSlot(1, keyboard: keyboard, mouse: mouse);

        h.Slots[0].InvalidateReason = SlotInvalidationReason.Mouse_Unplugged;
        RequestReset(h.Slots[0]);

        Assert.Same(keyboard, h.Slots[0].Keyboard);
        Assert.Same(Mouse.None, h.Slots[0].Mouse);

        h.Slots[0].Mouse = mouse;
        h.Slots[0].InvalidateReason = SlotInvalidationReason.No_Input_Device_Selected;
        RequestReset(h.Slots[0]);

        Assert.Same(Keyboard.None, h.Slots[0].Keyboard);
        Assert.Same(Mouse.None, h.Slots[0].Mouse);
    }

    [Fact]
    public void SlotResetRequest_WhileEmulationStarted_IsIgnored()
    {
        using var h = new Harness();
        h.AddSlot();
        var oldSlot = h.Slots[0];
        h.Manager.Start();

        RequestReset(oldSlot);

        Assert.Single(h.Slots);
        Assert.Same(oldSlot, h.Slots[0]);
    }

    [Fact]
    public void SlotResetRequest_ForAddedSlot_IsTrackedAfterCollectionChange()
    {
        using var h = new Harness(new EmulationManagerOptions { SuggestInputDevicesForNewSlots = false });
        h.Manager.ChangeSlotsCountBy(1);
        var oldSlot = h.Slots[0];
        oldSlot.InvalidateReason = SlotInvalidationReason.Controller_Unplugged;

        RequestReset(oldSlot);

        Assert.Single(h.Slots);
        Assert.NotSame(oldSlot, h.Slots[0]);
    }

    [Fact]
    public void GamepadDisconnected_InvalidatesSlotOnlyWhileRunningAndKeepsExistingReason()
    {
        using var h = new Harness();
        var gamepad1 = h.AddSlot(1);
        var gamepad2 = h.AddSlot(2);

        // Not subscribed before emulation starts.
        gamepad1.RaiseDisconnected();
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);

        h.Manager.Start();

        gamepad1.RaiseDisconnected();
        Assert.Equal(SlotInvalidationReason.Controller_Unplugged, h.Slots[0].InvalidateReason);

        // A more specific existing reason is not overwritten.
        h.Slots[1].InvalidateReason = SlotInvalidationReason.Keyboard_Unplugged;
        gamepad2.RaiseDisconnected();
        Assert.Equal(SlotInvalidationReason.Keyboard_Unplugged, h.Slots[1].InvalidateReason);

        h.Manager.Stop();

        // Handlers are detached after Stop.
        h.Slots[0].InvalidateReason = SlotInvalidationReason.None;
        gamepad1.RaiseDisconnected();
        Assert.Equal(SlotInvalidationReason.None, h.Slots[0].InvalidateReason);
    }

    [Fact]
    public void Destroy_StopsEmulationClearsSlotsAndPreventsFurtherUse()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();
        var oldSlot = h.Slots[0];
        var stoppedCount = 0;
        h.Manager.EmulationStopped += (_, _) => stoppedCount++;
        h.Manager.Start();

        h.Manager.Destroy();

        Assert.False(h.Manager.IsStarted);
        Assert.Equal(1, stoppedCount);
        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.True(gamepad.LastUnplugWasForced);
        Assert.Empty(h.Slots);

        // Idempotent and prevents any further operations.
        h.Manager.Destroy();
        h.Manager.Dispose();
        Assert.Equal(1, stoppedCount);
        Assert.Throws<ObjectDisposedException>(() => h.Manager.Start());
        Assert.Throws<ObjectDisposedException>(() => h.Manager.Stop());
        Assert.Throws<ObjectDisposedException>(() => h.Manager.ChangeSlotsCountBy(1));

        // Events from slots removed during Destroy are no longer handled.
        RequestReset(oldSlot);
        Assert.Empty(h.Slots);
    }

    [Fact]
    public void Destroy_WhenStopped_ClearsSlotsWithoutUnplugging()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();

        h.Manager.Destroy();

        Assert.Empty(h.Slots);
        Assert.Equal(0, gamepad.UnplugCallCount);
    }

    [Fact]
    public void Dispose_CallsDestroy()
    {
        using var h = new Harness();
        var gamepad = h.AddSlot();
        h.Manager.Start();

        h.Manager.Dispose();

        Assert.Empty(h.Slots);
        Assert.False(h.Manager.IsStarted);
        Assert.Equal(1, gamepad.UnplugCallCount);
        Assert.Throws<ObjectDisposedException>(() => h.Manager.Start());
    }
}

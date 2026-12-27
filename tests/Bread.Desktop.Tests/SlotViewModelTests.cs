namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Bread.Core.Profiles;
using Bread.Infrastructure.HidMaestro;
using Bread.Desktop.ViewModels;

public class SlotViewModelTests
{
    private static SlotViewModel CreateViewModel(
        BreadHost host,
        IEmulationSlot slot,
        StatusRecorder status) => new(host, slot, action => action(), status.Report);

    [Fact]
    public void Constructor_ExposesSlotDevicesPresetsAndPatterns()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();

        using var vm = CreateViewModel(host, host.EmulationManager.Slots[0], status);

        Assert.Same(host.EmulationManager.Slots[0], vm.Slot);
        Assert.Equal(1u, vm.SlotNumber);
        Assert.Equal("Slot #1", vm.SlotTitle);
        Assert.Same(fixture.Monitor.KeyboardsList[0], vm.SelectedKeyboard);
        Assert.Same(fixture.Monitor.MiceList[0], vm.SelectedMouse);
        Assert.Equal(new uint[] { 0, 1 }, vm.AvailableKeyboards.Select(device => device.DeviceID).ToArray());
        Assert.Equal(new uint[] { 0, 11 }, vm.AvailableMice.Select(device => device.DeviceID).ToArray());
        Assert.Contains(vm.AvailablePresets, preset => preset.Name == "default");
        Assert.Equal("default", vm.SelectedPreset?.Name);
        Assert.Equal("Test Keyboard 1  \u00b7  Test Mouse 1", vm.DeviceSummary);
        Assert.Equal("Ready", vm.StatusText);
        Assert.Equal("Ready", vm.InvalidationText);
        Assert.False(vm.IsInvalidated);
        Assert.Equal(SlotInvalidationReason.None, vm.InvalidateReason);
        Assert.True(vm.CanEditDevices);
        Assert.False(vm.CanTestOutput);
        Assert.Equal(HidMaestroOutputTester.PatternCount, vm.TestPatternDescriptions.Count);
        Assert.Equal(0, vm.SelectedTestPatternIndex);
        Assert.Equal("Neutral", vm.SelectedTestPatternDescription);
        Assert.True(vm.ResetSlotCommand.CanExecute(null));
        Assert.False(vm.ApplyOutputPatternCommand.CanExecute(null));
        Assert.False(vm.ResetOutputTestCommand.CanExecute(null));
        Assert.Empty(status.Entries);

        var properties = ViewModelTestHelpers.RecordPropertyChanged(vm);
        vm.SelectedTestPatternIndex = -1;
        vm.SelectedTestPatternIndex = vm.TestPatternDescriptions.Count;
        vm.SelectedTestPatternIndex = 0;
        Assert.Empty(properties);

        vm.SelectedTestPatternIndex = 2;

        Assert.Equal(2, vm.SelectedTestPatternIndex);
        Assert.Equal("Right side (B, RB, RT, right stick down/right, D-pad down/right)", vm.SelectedTestPatternDescription);
        Assert.Contains(nameof(SlotViewModel.SelectedTestPatternIndex), properties);
        Assert.Contains(nameof(SlotViewModel.SelectedTestPatternDescription), properties);
    }

    [Fact]
    public void InvalidatedSlot_ShowsFriendlyReasonText()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var cases = new (SlotInvalidationReason Reason, string Text)[]
        {
            (SlotInvalidationReason.None, "Ready"),
            (SlotInvalidationReason.No_Input_Device_Selected, "Select a keyboard or mouse"),
            (SlotInvalidationReason.Keyboard_Unplugged, "Keyboard unplugged"),
            (SlotInvalidationReason.Mouse_Unplugged, "Mouse unplugged"),
            (SlotInvalidationReason.Presets_Parse_Failed, "Presets file could not be read"),
            (SlotInvalidationReason.Controller_Already_Plugged_In, "Virtual controller already plugged in"),
            (SlotInvalidationReason.VirtualBus_Not_Installed, "Virtual controller driver is not installed"),
            (SlotInvalidationReason.VirtualBus_Full, "Virtual controller slots are full")
        };

        foreach (var (reason, text) in cases)
        {
            var slot = new EmulationSlot(
                1,
                new FakeVirtualGamepad(1),
                Keyboard.None,
                Mouse.None,
                Preset.Default)
            {
                InvalidateReason = reason
            };
            using var vm = CreateViewModel(host, slot, status);

            Assert.Equal(reason, vm.InvalidateReason);
            Assert.Equal(reason != SlotInvalidationReason.None, vm.IsInvalidated);
            Assert.Equal(text, vm.InvalidationText);
            Assert.Equal(text, vm.StatusText);
            if (reason != SlotInvalidationReason.None)
            {
                Assert.Equal("No input devices selected", vm.DeviceSummary);
            }
        }
    }

    [Fact]
    public void DeviceSelection_UpdatesHostSlotAndSummary()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        var mouse2 = TestDevices.CreateMouse(12);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        fixture.Monitor.MiceList.Add(mouse2);
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, host.EmulationManager.Slots[0], status);

        vm.SelectedKeyboard = keyboard2;

        Assert.Same(keyboard2, host.EmulationManager.Slots[0].Keyboard);
        Assert.Same(keyboard2, vm.SelectedKeyboard);
        Assert.Equal("Test Keyboard 2  \u00b7  Test Mouse 1", vm.DeviceSummary);
        Assert.Empty(status.Entries);

        vm.SelectedMouse = mouse2;

        Assert.Same(mouse2, host.EmulationManager.Slots[0].Mouse);
        Assert.Same(mouse2, vm.SelectedMouse);
        Assert.Equal("Test Keyboard 2  \u00b7  Test Mouse 2", vm.DeviceSummary);
        Assert.Empty(status.Entries);

        vm.SelectedKeyboard = null!;
        vm.SelectedMouse = null!;

        Assert.Same(keyboard2, host.EmulationManager.Slots[0].Keyboard);
        Assert.Same(mouse2, host.EmulationManager.Slots[0].Mouse);
        Assert.Empty(status.Entries);
    }

    [Fact]
    public void DeviceSelection_IsBlockedWhileEmulatingButPresetsCanStillChange()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        var mouse2 = TestDevices.CreateMouse(12);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        fixture.Monitor.MiceList.Add(mouse2);
        using var host = fixture.CreateHost();
        var other = ViewModelTestHelpers.CreatePreset("other");
        host.PresetManager.AddPreset(other);
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, host.EmulationManager.Slots[0], status);

        host.StartEmulation();
        vm.RefreshFromHost();

        Assert.True(host.IsEmulationStarted);
        Assert.False(vm.CanEditDevices);
        Assert.True(vm.CanTestOutput);
        Assert.False(vm.ResetSlotCommand.CanExecute(null));
        Assert.True(vm.ApplyOutputPatternCommand.CanExecute(null));
        Assert.True(vm.ResetOutputTestCommand.CanExecute(null));

        var properties = ViewModelTestHelpers.RecordPropertyChanged(vm);
        var count = status.Entries.Count;
        vm.SelectedKeyboard = keyboard2;

        Assert.Equal("Stop emulation before changing devices in Slot #1.", status.Last.Message);
        Assert.True(status.Last.IsError);
        Assert.Equal(count + 1, status.Entries.Count);
        Assert.Same(fixture.Monitor.KeyboardsList[0], host.EmulationManager.Slots[0].Keyboard);
        Assert.Same(fixture.Monitor.KeyboardsList[0], vm.SelectedKeyboard);
        Assert.Contains(nameof(SlotViewModel.SelectedKeyboard), properties);

        properties.Clear();
        vm.SelectedMouse = mouse2;

        Assert.Equal("Stop emulation before changing devices in Slot #1.", status.Last.Message);
        Assert.True(status.Last.IsError);
        Assert.Same(fixture.Monitor.MiceList[0], host.EmulationManager.Slots[0].Mouse);
        Assert.Same(fixture.Monitor.MiceList[0], vm.SelectedMouse);
        Assert.Contains(nameof(SlotViewModel.SelectedMouse), properties);

        // ResetSlotCommand is disabled while emulating, so executing it is a no-op.
        properties.Clear();
        var countBeforeReset = status.Entries.Count;
        vm.ResetSlotCommand.Execute(null);
        Assert.Equal(countBeforeReset, status.Entries.Count);
        Assert.Same(vm.Slot, host.EmulationManager.Slots[0]);

        properties.Clear();
        vm.SelectedPreset = other;

        Assert.Same(other, vm.SelectedPreset);
        Assert.Same(other, host.EmulationManager.Slots[0].Preset);
        Assert.Equal("Preset 'other' selected for Slot #1.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.Contains(nameof(SlotViewModel.SelectedPreset), properties);
    }

    [Fact]
    public void OutputTestCommands_ApplyAndResetPatternsWhileEmulating()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, host.EmulationManager.Slots[0], status);

        host.StartEmulation();
        vm.RefreshFromHost();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
        vm.SelectedTestPatternIndex = 1;

        vm.ApplyOutputPatternCommand.Execute(null);

        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftThumb));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Left), gamepad.GetDpadState());
        Assert.Equal(
            "Slot #1: applied output test 'Left side (A, LB, LT, left stick up/left, D-pad up/left)'.",
            status.Last.Message);
        Assert.False(status.Last.IsError);

        vm.ResetOutputTestCommand.Execute(null);

        foreach (var button in new[]
                 {
                     XboxButton.A, XboxButton.B, XboxButton.X, XboxButton.Y,
                     XboxButton.LeftBumper, XboxButton.RightBumper, XboxButton.Back,
                     XboxButton.Start, XboxButton.LeftThumb, XboxButton.RightThumb, XboxButton.Guide
                 })
        {
            Assert.False(gamepad.GetButtonState((uint)button));
        }

        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.Ry));
        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());
        Assert.Equal("Slot #1: output test reset.", status.Last.Message);
        Assert.False(status.Last.IsError);
    }

    [Fact]
    public void ResetSlot_WhenStopped_RequestsNewSlotAndReports()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var original = host.EmulationManager.Slots[0];
        using var vm = CreateViewModel(host, original, status);

        Assert.Throws<SlotInvalidatedException>(() => host.StartEmulation());
        vm.RefreshFromHost();

        Assert.True(vm.IsInvalidated);
        Assert.Equal("Select a keyboard or mouse", vm.InvalidationText);
        Assert.Equal("Select a keyboard or mouse", vm.StatusText);

        vm.ResetSlotCommand.Execute(null);

        Assert.NotSame(original, host.EmulationManager.Slots[0]);
        Assert.Equal(1u, host.EmulationManager.Slots[0].SlotNumber);
        Assert.Same(original, vm.Slot);
        Assert.Equal("Slot #1 reset.", status.Last.Message);
        Assert.False(status.Last.IsError);
    }

    [Fact]
    public void SelectedPresetDuringGameProfileOverride_BecomesBasePreset()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var profilePreset = ViewModelTestHelpers.CreatePreset("profile-preset");
        var basePreset = ViewModelTestHelpers.CreatePreset("base-preset");
        host.PresetManager.AddPreset(profilePreset);
        host.PresetManager.AddPreset(basePreset);
        host.ApplyGameProfile(new GameProfile { Name = "Profile", PresetName = "profile-preset" });
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, host.EmulationManager.Slots[0], status);
        Assert.Same(profilePreset, vm.SelectedPreset);

        vm.SelectedPreset = basePreset;

        Assert.Same(basePreset, vm.SelectedPreset);
        Assert.Same(profilePreset, host.EmulationManager.Slots[0].Preset);
        Assert.Contains(vm.AvailablePresets, preset => ReferenceEquals(preset, basePreset));
        Assert.Equal("Preset 'base-preset' selected for Slot #1.", status.Last.Message);
        Assert.False(status.Last.IsError);

        host.ApplyGameProfile(null);

        Assert.Same(basePreset, vm.SelectedPreset);
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
    }

    [Fact]
    public void Dispose_UnsubscribesFromSlotPropertyChanges()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var other = ViewModelTestHelpers.CreatePreset("other");
        host.PresetManager.AddPreset(other);
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, host.EmulationManager.Slots[0], status);
        var properties = ViewModelTestHelpers.RecordPropertyChanged(vm);

        vm.Dispose();
        vm.Dispose();
        host.SelectPresetForSlot(1, other);
        vm.RefreshFromHost();

        Assert.Empty(properties);
        Assert.Equal("default", vm.SelectedPreset?.Name);
    }
}

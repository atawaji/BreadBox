namespace Bread.Application.Tests;

using System.ComponentModel;
using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;

public class BreadHostPhase4Tests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static InputMapping KeyButton(string id, InputKey key, string semanticId, XboxButton button) =>
        new(
            id,
            KeyId(key),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = semanticId,
            },
            MappingDirection.KeyboardToGamepad);

    private static InputMapping MouseButton(string id, string mouseControl, string semanticId, XboxButton button) =>
        new(
            id,
            new PhysicalInputId(MouseControls.DeviceId, InputKind.Button, 0, mouseControl),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = semanticId,
            },
            MappingDirection.MouseToGamepad);

    private static MappingProfile ProfileWith(string id, params InputMapping[] mappings)
    {
        var profile = new MappingProfile(
            id,
            id,
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        foreach (var mapping in mappings)
        {
            profile.AddOrUpdate(mapping);
        }

        return profile;
    }

    private static BreadHostOptions TwoSlotOptions(HostFixture fixture) => new()
    {
        PresetsFilePath = fixture.Options.PresetsFilePath,
        GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
        MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
        GameProfilePollInterval = fixture.Options.GameProfilePollInterval,
        InitialSlotCount = 2,
        EmulationManagerOptions = new EmulationManagerOptions
        {
            SuggestInputDevicesForNewSlots = true,
            MinimumStartStopInterval = TimeSpan.Zero,
        },
    };

    [Fact]
    public void Host_PersistsSelectedSlotAndSlotProfileAssignments_AcrossReload()
    {
        using var fixture = new HostFixture();
        var options = TwoSlotOptions(fixture);
        using (var host = fixture.CreateHost(options))
        {
            var secondary = ProfileWith("secondary", KeyButton("b-x", InputKey.B, "Pad.FaceWest", XboxButton.X));
            host.SaveMappingProfile(secondary);
            host.AssignMappingProfileToSlot(1, host.ActiveMappingProfile.ProfileId);
            host.AssignMappingProfileToSlot(2, "secondary");
            Assert.True(host.SetSelectedSlot(2));
            Assert.Equal(2u, host.SelectedSlot);
            Assert.Equal("secondary", host.ActiveMappingProfile.ProfileId);
            Assert.Equal("secondary", host.GetAssignedMappingProfileId(2));
        }

        var json = File.ReadAllText(options.MappingProfilesFilePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"selectedSlot\": 2", json);
        Assert.Contains("\"secondary\"", json);

        using var secondFixture = new HostFixture();
        using var reloaded = secondFixture.CreateHost(options);
        Assert.Equal(2u, reloaded.SelectedSlot);
        Assert.Equal("secondary", reloaded.ActiveMappingProfile.ProfileId);
        Assert.Equal("secondary", reloaded.GetAssignedMappingProfileId(2));
        Assert.Equal(reloaded.MappingProfiles[0].ProfileId, reloaded.GetAssignedMappingProfileId(1));
        Assert.Same(reloaded.ActiveMappingProfile, reloaded.MappingExecutor.Profile);
    }

    [Fact]
    public void Host_SetSelectedSlot_RoutesMappingsAndReleasesPreviousSlot()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(2));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(13));
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            var alpha = ProfileWith("alpha", KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A));
            var beta = ProfileWith("beta", KeyButton("b-east", InputKey.B, "Pad.FaceEast", XboxButton.B));
            host.SaveMappingProfile(alpha);
            host.SaveMappingProfile(beta);
            host.AssignMappingProfileToSlot(1, "alpha");
            host.AssignMappingProfileToSlot(2, "beta");
            Assert.True(host.SetSelectedSlot(1));

            host.StartEmulation();
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var slot2 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 2);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);
            var gamepad2 = Assert.IsType<FakeVirtualGamepad>(slot2.Gamepad);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.A), true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.A));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.B), true);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.B));
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.B));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.A), false);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.B), true);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.B), false);

            // Switch the active target while emulation is running: slot 1 is released, the
            // selected slot's profile is re-applied immediately.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.A), true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.True(host.SetSelectedSlot(2));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.B));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.B), true);
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.B));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.A), false);
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.B));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_AssignMappingProfileToSelectedSlot_SwapsRuntimeProfileAndPersists()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        using var host = fixture.CreateHost();
        try
        {
            var replacement = ProfileWith(
                "replacement",
                KeyButton("x-west", InputKey.X, "Pad.FaceWest", XboxButton.X));
            host.SaveMappingProfile(replacement);
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            Assert.True(host.AssignMappingProfileToSlot(slot.SlotNumber, "replacement"));
            Assert.Same(replacement, host.ActiveMappingProfile);
            Assert.Same(replacement, host.MappingExecutor.Profile);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.X), true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.X));
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.X), false);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.X));

            var assignments = host.MappingProfileStore.LoadDocument().SlotProfiles;
            Assert.Equal("replacement", assignments[slot.SlotNumber]);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_MouseButtonsAndMovement_AreRoutedAndFilteredBySelectedSlotMouse()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        var mouse = TestDevices.CreateMouse(11);
        var foreignMouse = TestDevices.CreateMouse(12);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        fixture.Monitor.MiceList.Add(mouse);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            var profile = ProfileWith(
                "mouse-slot",
                MouseButton("left-south", MouseControls.Left, "Pad.FaceSouth", XboxButton.A),
                MouseButton("wheel-east", MouseControls.WheelUp, "Pad.FaceEast", XboxButton.B));
            profile.MouseStick = new MouseStickOptions
            {
                Mode = MouseStickMode.Processed,
                TargetStick = AnalogStickId.Left,
                Deadzone = 0,
                CenterDecay = 0,
                MaxSpeedX = 0,
                MaxSpeedY = 0,
            };
            profile.AnalogCalibration = new AnalogCalibrationProfile
            {
                LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
                RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            };
            host.SaveMappingProfile(profile);
            host.AssignMappingProfileToSlot(2, "mouse-slot");
            Assert.True(host.SetSelectedSlot(2));

            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var slot2 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 2);
            Assert.True(host.SelectDevicesForSlot(2, keyboard, mouse));

            host.StartEmulation();
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);
            var gamepad2 = Assert.IsType<FakeVirtualGamepad>(slot2.Gamepad);

            fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, true);
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));

            fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, false);
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.A));

            // A different physical mouse must not drive the slot that selected this mouse.
            fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseLeftButton, true);
            Assert.False(gamepad2.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseLeftButton, false);

            fixture.Monitor.RaiseInput(mouse, InputKey.MouseWheelUp, true);
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.B));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.B));
            fixture.Monitor.RaiseInput(mouse, InputKey.MouseWheelUp, false);

            var timestamp = fixture.Time.Timestamp + Stopwatch.Frequency;
            fixture.Monitor.RaiseMouseMovement(mouse, 12000, 0, timestamp);
            Assert.True(gamepad2.GetAxisState((uint)XboxAxis.X) > 0);
            Assert.Equal(0, gamepad1.GetAxisState((uint)XboxAxis.X));
            Assert.Equal(0, gamepad2.GetAxisState((uint)XboxAxis.Rx));

            fixture.Monitor.RaiseMouseMovement(foreignMouse, 8000, 0, timestamp + Stopwatch.Frequency);
            Assert.Equal(0, gamepad1.GetAxisState((uint)XboxAxis.X));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_SelectPresetForSelectedSlot_RaisesSelectedPresetNotification()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        using var host = fixture.CreateHost();
        try
        {
            var notifications = new List<string?>();
            ((INotifyPropertyChanged)host).PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
            var preset = new Preset { Name = "Phase4 Preset" };

            Assert.True(host.SelectPresetForSlot(1, preset));
            Assert.Contains(nameof(BreadHost.SelectedPreset), notifications);
            Assert.Same(preset, host.SelectedPreset);

            notifications.Clear();
            Assert.True(host.SelectPresetForAllSlots(Preset.Default));
            Assert.Contains(nameof(BreadHost.SelectedPreset), notifications);
            Assert.Same(Preset.Default, host.SelectedPreset);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_SaveMappingProfile_ReplacesActiveProfileAndPersistsMouseLayout()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            var original = host.ActiveMappingProfile;

            var updated = ProfileWith(
                "default",
                KeyButton("y-north", InputKey.Y, "Pad.FaceNorth", XboxButton.Y));
            updated.MouseLayout.PartOverrides[MouseControls.Left] = "left_click.obj";
            updated.MouseLayout.HiddenControls.Add(MouseControls.WheelLeft);
            host.SaveMappingProfile(updated);

            Assert.Same(updated, host.ActiveMappingProfile);
            Assert.Same(updated, host.MappingExecutor.Profile);
            Assert.NotSame(original, host.ActiveMappingProfile);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.Y), true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.Y));
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.Y), false);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.Y));

            var reloaded = host.MappingProfileStore.LoadDocument().Profiles
                .Single(profile => profile.ProfileId == "default");
            Assert.Equal("left_click.obj", reloaded.MouseLayout.PartOverrides[MouseControls.Left]);
            Assert.Contains(MouseControls.WheelLeft, reloaded.MouseLayout.HiddenControls);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_MouseMovementObserved_FiresWhileStoppedWithStableDeviceKey()
    {
        using var fixture = new HostFixture();
        var mouse = TestDevices.CreateMouse(11);
        fixture.Monitor.MiceList.Add(mouse);
        using var host = fixture.CreateHost();
        try
        {
            var observed = new List<MouseMovementObservedEventArgs>();
            host.MouseMovementObserved += (_, e) => observed.Add(e);

            Assert.False(host.IsEmulationStarted);
            fixture.Monitor.RaiseMouseMovement(mouse, 12, -7, 4242);

            var sample = Assert.Single(observed);
            Assert.Equal(MouseControls.GetDeviceKey(mouse), sample.DeviceKey);
            Assert.Equal(12, sample.DeltaX);
            Assert.Equal(-7, sample.DeltaY);
            Assert.Equal(4242, sample.TimestampTicks);
        }
        finally
        {
            host.Dispose();
        }
    }
}

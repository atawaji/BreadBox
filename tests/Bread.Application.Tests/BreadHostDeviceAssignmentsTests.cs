namespace Bread.Application.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public class BreadHostDeviceAssignmentsTests
{
    private static PhysicalInputId KeyId(InputKey key, string deviceId = "keyboard") =>
        new(deviceId, InputKind.Key, (int)key, $"Key.{key}");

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

    [Fact]
    public void Host_AssignedKeyboardsAndMice_RouteOnlyMatchingDevicesToSlot()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        var mouse1 = TestDevices.CreateMouse(11);
        var mouse2 = TestDevices.CreateMouse(12);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        fixture.Monitor.MiceList.Add(mouse1);
        fixture.Monitor.MiceList.Add(mouse2);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            var profile = ProfileWith(
                "multi",
                KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A),
                MouseButton("left-south", MouseControls.Left, "Pad.FaceSouth", XboxButton.A));
            host.SaveMappingProfile(profile);
            host.AssignMappingProfileToSlot(1, "multi");
            Assert.True(host.SetSelectedSlot(1));
            Assert.True(host.AssignDeviceToSlot(1, keyboard1).Success);
            Assert.True(host.AssignDeviceToSlot(1, mouse1).Success);
            Assert.True(host.AssignDeviceToSlot(2, keyboard2).Success);
            Assert.True(host.AssignDeviceToSlot(2, mouse2).Success);

            host.StartEmulation();
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var slot2 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 2);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);
            var gamepad2 = Assert.IsType<FakeVirtualGamepad>(slot2.Gamepad);

            fixture.Monitor.RaiseInput(keyboard2, InputKey.A, true);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(keyboard2, InputKey.A, false);

            fixture.Monitor.RaiseInput(keyboard1, InputKey.A, true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(keyboard1, InputKey.A, false);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));

            fixture.Monitor.RaiseInput(mouse2, InputKey.MouseLeftButton, true);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(mouse2, InputKey.MouseLeftButton, false);

            fixture.Monitor.RaiseInput(mouse1, InputKey.MouseLeftButton, true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(mouse1, InputKey.MouseLeftButton, false);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));

            // Direct legacy store writes keep matching the assigned keyboard binding.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.A), true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.A), false);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_SharingAndEnabledFlags_AreEnforcedAndGateRouting()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            Assert.True(host.SelectDevicesForSlot(2, keyboard2, Mouse.None));
            var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard);
            Assert.True(host.AssignDeviceToSlot(1, keyboard).Success);
            var exclusive = host.AssignDeviceToSlot(2, keyboard);
            Assert.False(exclusive.Success);
            Assert.NotNull(exclusive.Error);

            Assert.True(host.SetDeviceAssignmentShared(1, key, true).Success);
            Assert.True(host.AssignDeviceToSlot(2, keyboard, shared: true).Success);
            Assert.All(host.DeviceAssignments.SelectMany(slot => slot.Devices), binding => Assert.True(binding.Shared));
            Assert.False(host.SetDeviceAssignmentShared(1, key, false).Success);

            var profile = ProfileWith("a", KeyButton("a", InputKey.A, "Pad.FaceSouth", XboxButton.A));
            host.SaveMappingProfile(profile);
            host.AssignMappingProfileToSlot(1, "a");
            Assert.True(host.SetSelectedSlot(1));
            Assert.True(host.SetDeviceAssignmentEnabled(1, key, false).Success);
            host.StartEmulation();
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);

            fixture.Monitor.RaiseInput(keyboard, InputKey.A, true);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(keyboard, InputKey.A, false);

            Assert.True(host.SetDeviceAssignmentEnabled(1, key, true).Success);
            fixture.Monitor.RaiseInput(keyboard, InputKey.A, true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            fixture.Monitor.RaiseInput(keyboard, InputKey.A, false);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_DeviceLayerProfile_RunsForBoundDeviceOnly_AndClearsOnLayerRemoval()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            host.SaveMappingProfile(ProfileWith("base", KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A)));
            host.SaveMappingProfile(ProfileWith("layer", KeyButton("c-west", InputKey.C, "Pad.FaceWest", XboxButton.X)));
            host.AssignMappingProfileToSlot(1, "base");
            var invalid = host.AssignDeviceToSlot(1, keyboard1, layerProfileId: "missing-layer");
            Assert.False(invalid.Success);
            Assert.Empty(host.GetDeviceAssignmentsForSlot(1));
            Assert.True(host.AssignDeviceToSlot(1, keyboard1, layerProfileId: "layer").Success);
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);

            fixture.Monitor.RaiseInput(keyboard1, InputKey.C, true);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.X));
            fixture.Monitor.RaiseInput(keyboard1, InputKey.C, false);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.X));

            fixture.Monitor.RaiseInput(keyboard2, InputKey.C, true);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.X));
            fixture.Monitor.RaiseInput(keyboard2, InputKey.C, false);

            var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard1);
            Assert.True(host.SetDeviceAssignmentLayer(1, key, null).Success);
            Assert.Null(host.GetDeviceAssignmentsForSlot(1).Single().MappingProfileId);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_GroupsConfigurationsAndLayers_PersistAcrossReload()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        var options = TwoSlotOptions(fixture);
        using (var host = fixture.CreateHost(options))
        {
            try
            {
                host.SaveMappingProfile(ProfileWith("layer", KeyButton("c", InputKey.C, "Pad.FaceWest", XboxButton.X)));
                var k1 = DeviceAssignmentIdentity.GetDeviceKey(keyboard1);
                var k2 = DeviceAssignmentIdentity.GetDeviceKey(keyboard2);
                Assert.True(host.AddOrUpdateDeviceGroup(
                    "g1",
                    "Two boards",
                    new[]
                    {
                        new DeviceAssignment
                        {
                            DeviceKey = k1,
                            DeviceName = keyboard1.FriendlyName,
                            Kind = InputDeviceKind.Keyboard,
                        },
                        new DeviceAssignment
                        {
                            DeviceKey = k2,
                            DeviceName = keyboard2.FriendlyName,
                            Kind = InputDeviceKind.Keyboard,
                            Shared = true,
                        },
                    }).Success);
                Assert.True(host.AssignDeviceGroup("g1", 1).Success);
                Assert.False(host.AssignDeviceGroup("g1", 2).Success);
                Assert.True(host.SetDeviceAssignmentLayer(1, k1, "layer").Success);
                Assert.True(host.SaveDeviceAssignmentConfiguration("cfg1", "Desk", new[] { 1u }).Success);
            }
            finally
            {
                host.Dispose();
            }
        }

        var json = File.ReadAllText(options.MappingProfilesFilePath);
        Assert.Contains("\"deviceAssignments\"", json);
        Assert.Contains("\"deviceGroups\"", json);
        Assert.Contains("\"deviceAssignmentConfigurations\"", json);

        using (var secondFixture = new HostFixture())
        {
            using var reloaded = secondFixture.CreateHost(options);
            var slot = Assert.Single(reloaded.DeviceAssignments);
            Assert.Equal(1u, slot.SlotNumber);
            Assert.Equal(2, slot.Devices.Count);
            Assert.Equal("layer", slot.Devices.Single(device => device.DeviceKey.EndsWith("KBD_1", StringComparison.Ordinal)).MappingProfileId);
            Assert.True(slot.Devices.Single(device => device.DeviceKey.EndsWith("KBD_2", StringComparison.Ordinal)).Shared);
            Assert.Equal("g1", Assert.Single(reloaded.DeviceGroups).Id);
            Assert.Equal("cfg1", Assert.Single(reloaded.DeviceAssignmentConfigurations).Id);
        }
    }

    [Fact]
    public void Host_RemovingOrResettingSlot_PrunesBindingsAndNotifies()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        var options = TwoSlotOptions(fixture);
        using var host = fixture.CreateHost(options);
        try
        {
            Assert.True(host.AssignDeviceToSlot(2, keyboard).Success);
            Assert.True(host.RemoveSlot());
            Assert.Empty(host.DeviceAssignments);
            var document = host.MappingProfileStore.LoadDocument();
            Assert.Empty(document.DeviceAssignments);

            Assert.True(host.AssignDeviceToSlot(1, keyboard).Success);
            Assert.True(host.ResetSlot(1));
            Assert.Empty(host.DeviceAssignments);
        }
        finally
        {
            host.Dispose();
        }
    }
}

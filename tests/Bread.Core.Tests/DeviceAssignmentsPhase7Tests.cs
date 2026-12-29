namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;

public class DeviceAssignmentsPhase7Tests
{
    private static Keyboard Keyboard(uint id = 1) =>
        new(id, $@"HID\VID_KBD_{id}", $"Keyboard_{id:D2}", $"Keyboard {id}");

    private static Mouse Mouse(uint id = 11) =>
        new(id, $@"HID\VID_MOUSE_{id}", $"Mouse_{id - 10:D2}", $"Mouse {id - 10}");

    [Fact]
    public void Identity_DerivesStableKeysFromHardwareId_AndLegacyKeyboardStateMatches()
    {
        var keyboard = Keyboard(3);
        var mouse = Mouse(13);

        Assert.Equal(@"kbd:HID\VID_KBD_3", DeviceAssignmentIdentity.GetDeviceKey(keyboard));
        Assert.Equal(@"mouse:HID\VID_MOUSE_13", DeviceAssignmentIdentity.GetDeviceKey(mouse));
        Assert.Equal(InputDeviceKind.Keyboard, DeviceAssignmentIdentity.GetKind(keyboard));
        Assert.Equal(InputDeviceKind.Mouse, DeviceAssignmentIdentity.GetKind(mouse));
        Assert.True(DeviceAssignmentIdentity.MatchesStateDeviceId(
            InputDeviceKind.Keyboard,
            DeviceAssignmentIdentity.GetDeviceKey(keyboard),
            "keyboard"));
        Assert.False(DeviceAssignmentIdentity.MatchesStateDeviceId(
            InputDeviceKind.Keyboard,
            DeviceAssignmentIdentity.GetDeviceKey(keyboard),
            DeviceAssignmentIdentity.GetDeviceKey(Keyboard(4))));
        Assert.True(DeviceAssignmentIdentity.MatchesStateDeviceId(
            InputDeviceKind.Mouse,
            DeviceAssignmentIdentity.GetDeviceKey(mouse),
            DeviceAssignmentIdentity.GetDeviceKey(mouse)));
        Assert.False(DeviceAssignmentIdentity.MatchesStateDeviceId(
            InputDeviceKind.Mouse,
            DeviceAssignmentIdentity.GetDeviceKey(mouse),
            "mouse"));
    }

    [Fact]
    public void Assign_MultipleKeyboardsAndMiceToOneSlot_KeepsStableOrderAndDisplayNames()
    {
        var set = new DeviceAssignmentSet();
        var keyboard1 = Keyboard(1);
        var keyboard2 = Keyboard(2);
        var mouse1 = Mouse(11);
        var mouse2 = Mouse(12);

        Assert.True(set.Assign(1, keyboard1).Success);
        Assert.True(set.Assign(1, mouse1).Success);
        Assert.True(set.Assign(1, mouse2, shared: true).Success);
        Assert.True(set.Assign(1, keyboard2).Success);

        var devices = set.GetSlotDevices(1);
        Assert.Equal(4, devices.Count);
        Assert.Equal(
            new[]
            {
                DeviceAssignmentIdentity.GetDeviceKey(keyboard1),
                DeviceAssignmentIdentity.GetDeviceKey(mouse1),
                DeviceAssignmentIdentity.GetDeviceKey(mouse2),
                DeviceAssignmentIdentity.GetDeviceKey(keyboard2),
            },
            devices.Select(device => device.DeviceKey).ToArray());
        Assert.All(devices, device => Assert.True(device.Enabled));
        Assert.False(devices[0].Shared);
        Assert.True(devices[2].Shared);
        Assert.Equal(InputDeviceKind.Keyboard, devices[0].Kind);
        Assert.Equal(InputDeviceKind.Mouse, devices[1].Kind);
        Assert.Contains("Keyboard 1", devices[0].DeviceName);

        var duplicate = set.Assign(1, keyboard1);
        Assert.False(duplicate.Success);
        Assert.Contains("already assigned", duplicate.Error);
        Assert.False(set.Assign(9, keyboard1).Success);
    }

    [Fact]
    public void Sharing_RequiresExplicitSharedFlag_AndCannotBeRemovedWhileUsedElsewhere()
    {
        var set = new DeviceAssignmentSet();
        var keyboard = Keyboard(1);
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard);
        Assert.True(set.Assign(1, keyboard).Success);

        var conflict = set.Assign(2, keyboard);
        Assert.False(conflict.Success);
        Assert.Contains("exclusive to slot 1", conflict.Error);
        Assert.Empty(set.GetSlotDevices(2));

        Assert.True(set.SetShared(1, key, true).Success);
        Assert.True(set.Assign(2, keyboard).Success);
        Assert.True(set.IsSharedAcrossSlots(key));
        Assert.Equal(2, set.CountSlotsUsing(key));
        Assert.True(set.Find(1, key)!.Shared);
        Assert.True(set.Find(2, key)!.Shared);

        var unshare = set.SetShared(1, key, false);
        Assert.False(unshare.Success);
        Assert.Contains("still assigned to slot 2", unshare.Error);
        Assert.True(set.Find(1, key)!.Shared);

        Assert.True(set.Remove(2, key).Success);
        Assert.False(set.IsSharedAcrossSlots(key));
        Assert.True(set.SetShared(1, key, false).Success);
        Assert.False(set.Find(1, key)!.Shared);
    }

    [Fact]
    public void EnabledAndLayer_ArePerDeviceAndIndependentOfSlotPreset()
    {
        var set = new DeviceAssignmentSet();
        var keyboard = Keyboard(1);
        var mouse = Mouse(11);
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard);
        var mouseKey = DeviceAssignmentIdentity.GetDeviceKey(mouse);
        set.Assign(1, keyboard);
        set.Assign(1, mouse);

        var disabled = set.SetEnabled(1, key, false);
        Assert.True(disabled.Success);
        Assert.False(set.Find(1, key)!.Enabled);
        Assert.True(set.Find(1, mouseKey)!.Enabled);

        var layer = set.SetLayer(1, mouseKey, "  sniper-layer  ");
        Assert.True(layer.Success);
        Assert.Equal("sniper-layer", set.Find(1, mouseKey)!.MappingProfileId);
        Assert.True(set.SetLayer(1, mouseKey, "   ").Success);
        Assert.Null(set.Find(1, mouseKey)!.MappingProfileId);

        Assert.False(set.SetEnabled(1, "missing", false).Success);
        Assert.False(set.SetLayer(1, "missing", "layer").Success);
        Assert.True(set.Remove(1, key).Success);
        Assert.Equal(mouseKey, Assert.Single(set.GetSlotDevices(1)).DeviceKey);
        Assert.True(set.Remove(1, mouseKey).Success);
        Assert.Empty(set.Slots);
    }

    [Fact]
    public void Groups_AreReusable_AndAssignBindingsWithSharingRules()
    {
        var set = new DeviceAssignmentSet();
        var keyboard = Keyboard(1);
        var mouse = Mouse(11);
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard);
        var groupDevices = new[]
        {
            new DeviceAssignment
            {
                DeviceKey = key,
                DeviceName = "Keyboard 1",
                Kind = InputDeviceKind.Keyboard,
                Shared = true,
            },
            new DeviceAssignment
            {
                DeviceKey = DeviceAssignmentIdentity.GetDeviceKey(mouse),
                DeviceName = "Mouse 1",
                Kind = InputDeviceKind.Mouse,
                Shared = true,
                MappingProfileId = "fps-layer",
            },
        };

        var created = set.AddOrUpdateGroup("g1", "FPS duo", groupDevices);
        Assert.True(created.Success);
        Assert.Equal("FPS duo", Assert.Single(set.Groups).Name);
        Assert.False(set.AddOrUpdateGroup("g2", "Empty", Array.Empty<DeviceAssignment>()).Success);

        Assert.True(set.AssignGroup("g1", 1).Success);
        Assert.True(set.AssignGroup("g1", 2).Success);
        var slot1 = set.GetSlotDevices(1);
        var slot2 = set.GetSlotDevices(2);
        Assert.Equal(2, slot1.Count);
        Assert.Equal(2, slot2.Count);
        Assert.True(set.IsSharedAcrossSlots(key));
        Assert.Equal("fps-layer", slot2.Single(device => device.Kind == InputDeviceKind.Mouse).MappingProfileId);

        // A group containing an exclusive device refuses to land in a second slot atomically.
        set.AddOrUpdateGroup("g-exclusive", "Solo", new[]
        {
            new DeviceAssignment
            {
                DeviceKey = DeviceAssignmentIdentity.GetDeviceKey(Keyboard(2)),
                DeviceName = "Keyboard 2",
                Kind = InputDeviceKind.Keyboard,
            },
        });
        Assert.True(set.AssignGroup("g-exclusive", 1).Success);
        var conflict = set.AssignGroup("g-exclusive", 2);
        Assert.False(conflict.Success);
        Assert.Contains("exclusive to slot 1", conflict.Error);
        Assert.DoesNotContain(set.GetSlotDevices(2), device => device.DeviceKey.EndsWith("KBD_2", StringComparison.Ordinal));
        Assert.False(set.AssignGroup("missing", 1).Success);
        Assert.True(set.RemoveGroup("g1").Success);
        Assert.False(set.RemoveGroup("g1").Success);
    }

    [Fact]
    public void Configurations_CaptureAndApplySlotBindings_AndRejectInvalidSharing()
    {
        var set = new DeviceAssignmentSet();
        var keyboard = Keyboard(1);
        var mouse = Mouse(11);
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard);
        set.Assign(1, keyboard);
        set.Assign(2, mouse, shared: true);
        set.SetLayer(1, key, "layer-a");

        var saved = set.SaveConfiguration("cfg-duo", "Duo", new[] { 1u, 2u });
        Assert.True(saved.Success);
        Assert.Equal("cfg-duo", Assert.Single(set.Configurations).Id);
        Assert.False(set.SaveConfiguration("cfg-empty", "Empty", Array.Empty<uint>()).Success);
        Assert.False(set.SaveConfiguration("cfg-none", "None", new[] { 3u }).Success);

        // Reconfigure live state completely, then restore the reusable configuration.
        set.Remove(1, key);
        set.Assign(1, Keyboard(2), shared: true);
        var applied = set.ApplyConfiguration("cfg-duo");
        Assert.True(applied.Success);
        Assert.Equal(key, set.GetSlotDevices(1).Single().DeviceKey);
        Assert.Equal("layer-a", set.GetSlotDevices(1).Single().MappingProfileId);
        Assert.Equal(DeviceAssignmentIdentity.GetDeviceKey(mouse), set.GetSlotDevices(2).Single().DeviceKey);
        Assert.False(set.ApplyConfiguration("missing").Success);

        // A configuration holding the same exclusive device twice must fail validation.
        var invalid = new DeviceAssignmentConfiguration
        {
            Id = "broken",
            Name = "Broken",
            Slots =
            {
                new SlotDeviceAssignment
                {
                    SlotNumber = 1,
                    Devices = { new DeviceAssignment { DeviceKey = key, DeviceName = "Keyboard 1", Kind = InputDeviceKind.Keyboard } },
                },
                new SlotDeviceAssignment
                {
                    SlotNumber = 2,
                    Devices = { new DeviceAssignment { DeviceKey = key, DeviceName = "Keyboard 1", Kind = InputDeviceKind.Keyboard } },
                },
            },
        };
        var invalidSet = new DeviceAssignmentSet(configurations: new[] { invalid });
        var rejected = invalidSet.ApplyConfiguration("broken");
        Assert.False(rejected.Success);
        Assert.Contains("not marked shared", rejected.Error);
        Assert.Empty(invalidSet.Slots);

        Assert.True(set.RemoveConfiguration("cfg-duo").Success);
        Assert.False(set.RemoveConfiguration("cfg-duo").Success);
    }

    [Fact]
    public void PruneSlots_DropsRemovedSlotsButKeepsGroupsAndConfigurations()
    {
        var set = new DeviceAssignmentSet();
        set.Assign(1, Keyboard(1), shared: true);
        set.Assign(2, Keyboard(1));
        set.AddOrUpdateGroup("g", "G", new[]
        {
            new DeviceAssignment { DeviceKey = @"kbd:HID\VID_KBD_1", DeviceName = "Keyboard 1", Kind = InputDeviceKind.Keyboard },
        });
        set.SaveConfiguration("cfg", "C", new[] { 1u });

        set.PruneSlots(new[] { 1u });

        Assert.Equal(1u, Assert.Single(set.Slots).SlotNumber);
        Assert.Single(set.Groups);
        Assert.Single(set.Configurations);
    }

    [Fact]
    public void Store_RoundTripsDeviceAssignmentsGroupsAndConfigurations_InSchemaSeven()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("mapping_profiles.json"));
        var keyboard = Keyboard(1);
        keyboard = new Keyboard(1, @"HID\VID_KBD_1", "Keyboard_01", "Test Keyboard 1");
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard);
        var document = new MappingProfileStoreDocument
        {
            Profiles = { new MappingProfile("default", "Default", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId) },
            DeviceAssignments =
            {
                new SlotDeviceAssignment
                {
                    SlotNumber = 1,
                    Devices =
                    {
                        new DeviceAssignment
                        {
                            DeviceKey = key,
                            DeviceName = "Test Keyboard 1",
                            Kind = InputDeviceKind.Keyboard,
                            Enabled = false,
                            Shared = true,
                            MappingProfileId = "layer-1",
                        },
                    },
                },
            },
            DeviceGroups =
            {
                new DeviceGroup
                {
                    Id = "g1",
                    Name = "Group one",
                    Devices = { new DeviceAssignment { DeviceKey = key, DeviceName = "Test Keyboard 1", Kind = InputDeviceKind.Keyboard, Shared = true } },
                },
            },
            DeviceAssignmentConfigurations =
            {
                new DeviceAssignmentConfiguration
                {
                    Id = "cfg1",
                    Name = "Config one",
                    Slots = { new SlotDeviceAssignment { SlotNumber = 1, Devices = { new DeviceAssignment { DeviceKey = key, DeviceName = "Test Keyboard 1", Kind = InputDeviceKind.Keyboard, Shared = true } } } },
                },
            },
        };

        store.SaveDocument(document);
        var json = File.ReadAllText(store.FilePath);
        Assert.Contains("\"schemaVersion\": 7", json);
        Assert.Contains("\"deviceAssignments\"", json);
        Assert.Contains("\"deviceGroups\"", json);
        Assert.Contains("\"deviceAssignmentConfigurations\"", json);
        Assert.Contains("\"mappingProfileId\": \"layer-1\"", json);

        var loaded = store.LoadDocument();
        Assert.Equal(7, loaded.SchemaVersion);
        var slot = Assert.Single(loaded.DeviceAssignments);
        var binding = Assert.Single(slot.Devices);
        Assert.Equal(1u, slot.SlotNumber);
        Assert.Equal(key, binding.DeviceKey);
        Assert.False(binding.Enabled);
        Assert.True(binding.Shared);
        Assert.Equal("layer-1", binding.MappingProfileId);
        Assert.Equal("g1", Assert.Single(loaded.DeviceGroups).Id);
        Assert.Equal("cfg1", Assert.Single(loaded.DeviceAssignmentConfigurations).Id);
    }

    [Fact]
    public void Store_SchemaSixLoadsWithEmptyDeviceAssignmentData_AndFutureSchemaStillRejected()
    {
        const string v6Json = """
            {
              "schemaVersion": 6,
              "selectedSlot": 1,
              "slotProfiles": { "1": "default" },
              "profiles": [
                { "profileId": "default", "name": "Default" }
              ]
            }
            """;

        var document = MappingProfileStore.FromJsonDocument(v6Json);
        Assert.Equal(7, document.SchemaVersion);
        Assert.Empty(document.DeviceAssignments);
        Assert.Empty(document.DeviceGroups);
        Assert.Empty(document.DeviceAssignmentConfigurations);
        Assert.Equal("default", document.SlotProfiles[1]);

        var future = $$"""{ "schemaVersion": {{MappingProfileStore.CurrentSchemaVersion + 1}}, "profiles": [] }""";
        Assert.Throws<InvalidDataException>(() => MappingProfileStore.FromJsonDocument(future));
    }

    [Fact]
    public void Store_InvalidDeviceAssignments_AreIgnoredOnLoad()
    {
        const string json = """
            {
              "schemaVersion": 7,
              "deviceAssignments": [
                {
                  "slotNumber": 9,
                  "devices": [ { "deviceKey": "kbd:bad", "deviceName": "Bad", "kind": "Keyboard" } ]
                },
                {
                  "slotNumber": 2,
                  "devices": [
                    { "deviceKey": "", "deviceName": "Blank", "kind": "Mouse" },
                    { "deviceKey": "mouse:good", "deviceName": "Good", "kind": "Mouse" },
                    { "deviceKey": "mouse:good", "deviceName": "Duplicate", "kind": "Mouse" }
                  ]
                }
              ],
              "profiles": []
            }
            """;

        var document = MappingProfileStore.FromJsonDocument(json);
        var slot = Assert.Single(document.DeviceAssignments);
        Assert.Equal(2u, slot.SlotNumber);
        var binding = Assert.Single(slot.Devices);
        Assert.Equal("mouse:good", binding.DeviceKey);
        Assert.Equal("Good", binding.DeviceName);
    }
}

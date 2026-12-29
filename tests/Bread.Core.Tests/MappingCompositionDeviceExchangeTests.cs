namespace Bread.Core.Tests;

using Bread.Core.Input;

public class MappingCompositionDeviceExchangeTests
{
    [Fact]
    public void Exchange_SchemaV7DeviceData_RoundTripsAndParticipatesInCompare()
    {
        var document = new MappingProfileStoreDocument
        {
            DeviceAssignments = new List<SlotDeviceAssignment>
            {
                new()
                {
                    SlotNumber = 1,
                    Devices = new List<DeviceAssignment>
                    {
                        new()
                        {
                            DeviceKey = "kbd:HID\\VID_KBD_1",
                            DeviceName = "Keyboard 1",
                            Kind = InputDeviceKind.Keyboard,
                            Shared = true,
                            MappingProfileId = "layer-a",
                        },
                    },
                },
            },
            DeviceGroups = new List<DeviceGroup>
            {
                new()
                {
                    Id = "g1",
                    Name = "Group 1",
                    Devices = new List<DeviceAssignment>
                    {
                        new()
                        {
                            DeviceKey = "mouse:HID\\VID_MOUSE_1",
                            DeviceName = "Mouse 1",
                            Kind = InputDeviceKind.Mouse,
                            Enabled = false,
                        },
                    },
                },
            },
            DeviceAssignmentConfigurations = new List<DeviceAssignmentConfiguration>
            {
                new()
                {
                    Id = "cfg1",
                    Name = "Desk",
                    Slots = new List<SlotDeviceAssignment>
                    {
                        new()
                        {
                            SlotNumber = 2,
                            Devices = new List<DeviceAssignment>
                            {
                                new()
                                {
                                    DeviceKey = "kbd:HID\\VID_KBD_2",
                                    DeviceName = "Keyboard 2",
                                    Kind = InputDeviceKind.Keyboard,
                                },
                            },
                        },
                    },
                },
            },
        };

        var json = MappingCompositionExchange.ExportDocument(document);
        Assert.Contains("\"deviceAssignments\"", json);
        Assert.Contains("\"deviceGroups\"", json);
        Assert.Contains("\"deviceAssignmentConfigurations\"", json);

        var imported = MappingCompositionExchange.Import(json);
        Assert.Equal(MappingCompositionExchange.CurrentSchemaVersion, imported.SchemaVersion);
        Assert.Single(imported.DeviceAssignments);
        Assert.Equal("kbd:HID\\VID_KBD_1", imported.DeviceAssignments[0].Devices[0].DeviceKey);
        Assert.True(imported.DeviceAssignments[0].Devices[0].Shared);
        Assert.Equal("layer-a", imported.DeviceAssignments[0].Devices[0].MappingProfileId);
        Assert.Equal("g1", Assert.Single(imported.DeviceGroups).Id);
        Assert.Equal("cfg1", Assert.Single(imported.DeviceAssignmentConfigurations).Id);

        var reimported = imported.ToDocument();
        Assert.Empty(MappingCompositionExchange.Compare(document, reimported).Differences);

        reimported.DeviceAssignments[0].Devices[0].Enabled = false;
        var changed = MappingCompositionExchange.Compare(document, reimported);
        Assert.Contains(changed.Differences, difference => difference.Contains("multi-device", StringComparison.Ordinal));
    }
}

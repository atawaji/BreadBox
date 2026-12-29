namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;

public class DeviceAssignmentsViewModelTests
{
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

    private static DeviceAssignmentsViewModel CreateViewModel(BreadHost host, StatusRecorder status) =>
        new(host, status.Report);

    [Fact]
    public void AddDeviceCommand_AssignsSelectedDeviceAndShowsExclusiveState()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, status);

        Assert.Equal(new uint[] { 1, 2 }, vm.SlotNumbers.ToArray());
        Assert.Contains(vm.LayerOptions, option => option.ProfileId is null);
        vm.SelectedAddSlot = 1;
        vm.SelectedAddDevice = vm.KnownDevices.Single(device => device.Key == DeviceAssignmentIdentity.GetDeviceKey(keyboard1));
        Assert.True(vm.AddDeviceCommand.CanExecute(null));
        vm.AddDeviceCommand.Execute(null);

        var slot = Assert.Single(vm.Slots, candidate => candidate.SlotNumber == 1);
        var binding = Assert.Single(slot.Bindings);
        Assert.Equal(keyboard1.FriendlyName, binding.DeviceName);
        Assert.True(binding.Enabled);
        Assert.Equal("Exclusive", binding.SharingStateText);
        Assert.False(binding.IsSharedNow);
        Assert.True(status.Last.IsError == false);
        Assert.Single(host.GetDeviceAssignmentsForSlot(1));
        Assert.Empty(host.GetDeviceAssignmentsForSlot(2));
    }

    [Fact]
    public void Bindings_EnableShareLayerAndRemove_FlowThroughHostRules()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        host.SaveMappingProfile(new MappingProfile(
            "layer-a",
            "Layer A",
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId));
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, status);
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard1);

        vm.SelectedAddSlot = 1;
        vm.SelectedAddDevice = vm.KnownDevices.Single(device => device.Key == key);
        vm.AddDeviceCommand.Execute(null);
        var binding = vm.Slots.Single(slot => slot.SlotNumber == 1).Bindings.Single();

        binding.Enabled = false;
        Assert.False(host.GetDeviceAssignmentsForSlot(1).Single().Enabled);
        vm.Slots.Single(slot => slot.SlotNumber == 1).Bindings.Single().Enabled = true;
        Assert.True(host.GetDeviceAssignmentsForSlot(1).Single().Enabled);

        vm.Slots.Single(slot => slot.SlotNumber == 1).Bindings.Single().SelectedLayer =
            vm.LayerOptions.Single(option => option.ProfileId == "layer-a");
        Assert.Equal("layer-a", host.GetDeviceAssignmentsForSlot(1).Single().MappingProfileId);

        vm.Slots.Single(slot => slot.SlotNumber == 1).Bindings.Single().Shared = true;
        Assert.True(host.GetDeviceAssignmentsForSlot(1).Single().Shared);

        vm.SelectedAddSlot = 2;
        vm.SelectedAddDevice = vm.KnownDevices.Single(device => device.Key == key);
        vm.AddDeviceShared = true;
        vm.AddDeviceCommand.Execute(null);
        Assert.Single(host.GetDeviceAssignmentsForSlot(2));
        var sharedBinding = vm.Slots.Single(slot => slot.SlotNumber == 1).Bindings.Single();
        Assert.True(sharedBinding.IsSharedNow);
        Assert.Contains("Shared across 2 slots", sharedBinding.SharingStateText);

        sharedBinding.Shared = false;
        Assert.True(status.Last.IsError);
        Assert.True(host.GetDeviceAssignmentsForSlot(1).Single().Shared);

        vm.Slots.Single(slot => slot.SlotNumber == 1).Bindings.Single().RemoveCommand.Execute(null);
        Assert.Empty(host.GetDeviceAssignmentsForSlot(1));
        Assert.Single(host.GetDeviceAssignmentsForSlot(2));
    }

    [Fact]
    public void DeviceGroups_SaveAssignAndRemove()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, status);

        foreach (var option in vm.GroupDeviceOptions)
        {
            option.IsSelected = true;
        }

        vm.NewGroupName = "Desk";
        Assert.True(vm.SaveGroupCommand.CanExecute(null));
        vm.SaveGroupCommand.Execute(null);
        var group = Assert.Single(vm.Groups);
        Assert.Equal("Desk", group.Name);
        Assert.Contains(keyboard1.FriendlyName, group.DeviceSummary);

        vm.SelectedTargetSlot = 1;
        vm.AssignGroupCommand.Execute(group);
        Assert.Equal(2, host.GetDeviceAssignmentsForSlot(1).Count);

        vm.AssignGroupCommand.Execute(group);
        Assert.True(status.Last.IsError);
        Assert.Equal(2, host.GetDeviceAssignmentsForSlot(1).Count);

        vm.RemoveGroupCommand.Execute(group);
        Assert.Empty(vm.Groups);
        Assert.Empty(host.DeviceGroups);
        Assert.Equal(2, host.GetDeviceAssignmentsForSlot(1).Count);
    }

    [Fact]
    public void AssignmentConfigurations_CaptureApplyAndRemove()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        var status = new StatusRecorder();
        using var vm = CreateViewModel(host, status);
        var key = DeviceAssignmentIdentity.GetDeviceKey(keyboard1);

        vm.SelectedAddSlot = 1;
        vm.SelectedAddDevice = vm.KnownDevices.Single(device => device.Key == key);
        vm.AddDeviceCommand.Execute(null);

        vm.ConfigurationSlotOptions.Single(option => option.SlotNumber == 1).IsSelected = true;
        vm.NewConfigurationName = "Desk layout";
        vm.SaveConfigurationCommand.Execute(null);
        var configuration = Assert.Single(vm.Configurations);
        Assert.Equal("Desk layout", configuration.Name);
        Assert.Contains("Slot 1", configuration.Summary);

        host.RemoveDeviceFromSlot(1, key);
        vm.RefreshFromHost();
        Assert.Empty(host.GetDeviceAssignmentsForSlot(1));

        vm.ApplyConfigurationCommand.Execute(configuration);
        Assert.Single(host.GetDeviceAssignmentsForSlot(1));

        vm.RemoveConfigurationCommand.Execute(configuration);
        Assert.Empty(vm.Configurations);
        Assert.Empty(host.DeviceAssignmentConfigurations);
    }
}

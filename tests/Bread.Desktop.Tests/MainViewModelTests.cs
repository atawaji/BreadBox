namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Logging;
using Bread.Application.Tests;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Masking;
using Bread.Core.Preset;
using Bread.Core.Profiles;
using Bread.Desktop.ViewModels;
using Microsoft.Extensions.Logging;

public class MainViewModelTests
{
    [Fact]
    public void Constructor_ReflectsHostStateAndLoadsExistingLogEntries()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        logHub.CreateLogger("Tests").LogInformation("before view model");

        using var vm = new MainViewModel(host, logHub);

        Assert.Equal("Ready.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.False(vm.IsInputRunning);
        Assert.False(vm.IsEmulationStarted);
        var slot = Assert.Single(vm.Slots);
        Assert.Equal(1u, slot.SlotNumber);
        Assert.Equal("Slot #1", slot.SlotTitle);
        Assert.Same(host.EmulationManager.Slots[0], slot.Slot);
        Assert.Equal("1 slot configured", vm.SlotCountText);
        Assert.True(vm.HasSlots);
        Assert.Equal("Input capture stopped", vm.CaptureStatusText);
        Assert.Equal("Emulation stopped", vm.EmulationStatusText);
        Assert.Equal(4, vm.MaxSlots);
        Assert.Equal(4, vm.SlotCapacity);

        Assert.True(vm.StartEmulationCommand.CanExecute(null));
        Assert.False(vm.StopEmulationCommand.CanExecute(null));
        Assert.True(vm.StartCaptureCommand.CanExecute(null));
        Assert.False(vm.StopCaptureCommand.CanExecute(null));
        Assert.True(vm.AddSlotCommand.CanExecute(null));
        Assert.False(vm.RemoveSlotCommand.CanExecute(null));
        Assert.True(vm.AutoAssignDevicesCommand.CanExecute(null));
        Assert.True(vm.RefreshDiagnosticsCommand.CanExecute(null));
        Assert.True(vm.ClearLogsCommand.CanExecute(null));

        var entry = Assert.Single(vm.LogEntries);
        Assert.Equal("before view model", entry.Message);
        Assert.Equal("Tests", entry.Category);

        Assert.Equal("Stopped", vm.DiagInputCapture);
        Assert.Equal("Stopped", vm.DiagEmulation);
        Assert.Equal("None", vm.DiagActiveProfile);
        Assert.Equal("1", vm.DiagSlotCount);
        Assert.Equal("Asynchronous bounded channel", vm.DiagPipelineMode);
        Assert.Equal("0", vm.DiagQueuedEvents);
        Assert.Equal("0", vm.DiagProcessedEvents);
        Assert.Equal("0", vm.DiagDroppedEvents);
        Assert.Equal("0", vm.DiagBackpressureDrops);
        Assert.Equal("0", vm.DiagMovementDrops);
        Assert.Equal("0", vm.DiagReconciledEvents);
        Assert.Equal("0", vm.DiagQueueHighWaterMark);
        Assert.Equal("0.00 ms avg · 0.00 ms p95 · 0.00 ms max", vm.DiagTranslationLatency);
        Assert.Equal("0", vm.DiagStuckKeyReleases);
        Assert.Equal("0", vm.DiagPendingReconnects);
        Assert.Equal("0", vm.DiagTrackedPressedKeys);
        Assert.Equal("0", vm.DiagActiveMacros);
        Assert.Equal("0", vm.DiagMacroSteps);
        Assert.Equal("Raw Input diagnostics unavailable", vm.DiagRawInputSummary);
        Assert.Equal("—", vm.DiagRawInputEvents);
        Assert.Equal("—", vm.DiagRawInputFiltering);
        Assert.Equal("Proxy available", vm.DiagMaskingAvailability);
        Assert.Equal(@"C:\fake\hidshim.exe", vm.DiagMaskingProxy);
        Assert.Equal("0", vm.DiagMaskingRuleCount);
        Assert.StartsWith("Updated ", vm.DiagnosticsUpdatedText);

        Assert.Empty(vm.GameProfiles.Profiles);
        Assert.Equal("None", vm.GameProfiles.ActiveProfileText);
        Assert.True(vm.Masking.HasService);
        Assert.Empty(vm.Masking.Rules);
        Assert.Equal(Preset.Default.Name, vm.Presets.SelectedPreset?.Name);
    }

    [Fact]
    public void Initialize_StartsCaptureAutoAssignsDevicesAndSetsStatus()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        var keyboard = TestDevices.CreateKeyboard(1);
        var mouse = TestDevices.CreateMouse(11);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        fixture.Monitor.MiceList.Add(mouse);
        fixture.Monitor.RaiseDeviceChanged(keyboard, isRemoved: false);
        fixture.Monitor.RaiseDeviceChanged(mouse, isRemoved: false);

        vm.Initialize();

        Assert.True(host.IsInputRunning);
        Assert.True(vm.IsInputRunning);
        Assert.Equal("Input capture running", vm.CaptureStatusText);
        Assert.False(vm.IsStatusError);
        Assert.Equal(
            "Input capture is running. Assign input devices to each slot, then start emulation.",
            vm.StatusMessage);
        Assert.True(vm.Slots[0].SelectedKeyboard.Match(keyboard));
        Assert.True(vm.Slots[0].SelectedMouse.Match(mouse));
        Assert.False(vm.StartCaptureCommand.CanExecute(null));
        Assert.True(vm.StopCaptureCommand.CanExecute(null));
        Assert.Contains(vm.LogEntries, entry =>
            entry.Category == typeof(MainViewModel).FullName
            && entry.Message == "Input capture started automatically");
        Assert.Contains(vm.LogEntries, entry => entry.Level == LogLevel.Information);
        Assert.Equal("Running", vm.DiagInputCapture);

        // Calling Initialize again is harmless and does not start capture twice.
        vm.Initialize();
        Assert.Equal(1, fixture.Monitor.StartCount);
    }

    [Fact]
    public void Initialize_WhenCaptureFails_ReportsErrorStatusAndLogs()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);
        fixture.Monitor.ThrowOnStart = true;

        vm.Initialize();

        Assert.True(vm.IsStatusError);
        Assert.Equal("Starting input capture failed: monitor start failed", vm.StatusMessage);
        Assert.False(vm.IsInputRunning);
        Assert.False(host.IsInputRunning);
        Assert.True(vm.StartCaptureCommand.CanExecute(null));
        Assert.False(vm.StopCaptureCommand.CanExecute(null));
        var error = Assert.Single(vm.LogEntries, entry => entry.Level == LogLevel.Error);
        Assert.Equal(typeof(MainViewModel).FullName, error.Category);
        Assert.Equal("Starting input capture automatically failed", error.Message);
        Assert.IsType<InvalidOperationException>(error.Exception);
    }

    [Fact]
    public void StartAndStopEmulationCommands_DriveHostAndUpdateStatus()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        vm.StartEmulationCommand.Execute(null);

        Assert.True(host.IsEmulationStarted);
        Assert.True(vm.IsEmulationStarted);
        Assert.True(vm.IsInputRunning);
        Assert.True(host.IsInputRunning);
        Assert.Equal("Emulating 1 controller(s)", vm.EmulationStatusText);
        Assert.Equal("Emulation started for 1 controller(s).", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.False(vm.StartEmulationCommand.CanExecute(null));
        Assert.True(vm.StopEmulationCommand.CanExecute(null));
        Assert.False(vm.AddSlotCommand.CanExecute(null));
        Assert.False(vm.RemoveSlotCommand.CanExecute(null));
        Assert.False(vm.AutoAssignDevicesCommand.CanExecute(null));
        Assert.False(vm.CanEditSlots);
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
        Assert.Equal(1, gamepad.PlugInCount);
        Assert.Contains(vm.LogEntries, entry =>
            entry.Category == typeof(MainViewModel).FullName
            && entry.Message == "Emulation started for 1 slot(s)");
        Assert.Equal("Started", vm.DiagEmulation);

        vm.StopEmulationCommand.Execute(null);

        Assert.False(host.IsEmulationStarted);
        Assert.False(vm.IsEmulationStarted);
        Assert.True(host.IsInputRunning);
        Assert.True(vm.IsInputRunning);
        Assert.Equal("Emulation stopped; input capture is still running.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.True(vm.StartEmulationCommand.CanExecute(null));
        Assert.False(vm.StopEmulationCommand.CanExecute(null));
        Assert.True(vm.AddSlotCommand.CanExecute(null));
        Assert.False(vm.RemoveSlotCommand.CanExecute(null));
        Assert.True(vm.AutoAssignDevicesCommand.CanExecute(null));
        Assert.True(vm.CanEditSlots);
        Assert.Equal(1, gamepad.UnplugCount);
        Assert.Contains(vm.LogEntries, entry =>
            entry.Category == typeof(MainViewModel).FullName
            && entry.Message == "Emulation stopped");
        Assert.Equal("Stopped", vm.DiagEmulation);
    }

    [Fact]
    public void StartEmulation_WhenSlotIsInvalid_ReportsErrorWithoutThrowing()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        vm.StartEmulationCommand.Execute(null);

        Assert.False(host.IsEmulationStarted);
        Assert.False(vm.IsEmulationStarted);
        Assert.True(host.IsInputRunning);
        Assert.True(vm.IsInputRunning);
        Assert.True(vm.IsStatusError);
        Assert.StartsWith("Starting emulation failed: ", vm.StatusMessage);
        Assert.Contains("Slot #1", vm.StatusMessage);
        var error = Assert.Single(vm.LogEntries, entry => entry.Level == LogLevel.Error);
        Assert.Equal("Starting emulation failed", error.Message);
        Assert.IsType<SlotInvalidatedException>(error.Exception);
        Assert.True(vm.Slots[0].IsInvalidated);
        Assert.Equal("Select a keyboard or mouse", vm.Slots[0].StatusText);
    }

    [Fact]
    public void CaptureCommands_StopStopsEmulationAndReportStartFailure()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        vm.Initialize();
        vm.StartEmulationCommand.Execute(null);
        Assert.True(host.IsEmulationStarted);

        vm.StopCaptureCommand.Execute(null);

        Assert.False(host.IsInputRunning);
        Assert.False(host.IsEmulationStarted);
        Assert.False(vm.IsInputRunning);
        Assert.False(vm.IsEmulationStarted);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Input capture stopped and emulation was stopped.", vm.StatusMessage);
        Assert.True(vm.StartCaptureCommand.CanExecute(null));
        Assert.False(vm.StopCaptureCommand.CanExecute(null));

        vm.StartCaptureCommand.Execute(null);

        Assert.True(host.IsInputRunning);
        Assert.True(vm.IsInputRunning);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Input capture started.", vm.StatusMessage);

        vm.StopCaptureCommand.Execute(null);

        Assert.False(host.IsInputRunning);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Input capture stopped.", vm.StatusMessage);

        fixture.Monitor.ThrowOnStart = true;
        vm.StartCaptureCommand.Execute(null);

        Assert.False(host.IsInputRunning);
        Assert.False(vm.IsInputRunning);
        Assert.True(vm.IsStatusError);
        Assert.Equal("Starting input capture failed: monitor start failed", vm.StatusMessage);
        var error = Assert.Single(vm.LogEntries, entry => entry.Level == LogLevel.Error && entry.Message == "Starting input capture failed");
        Assert.IsType<InvalidOperationException>(error.Exception);
    }

    [Fact]
    public void SlotCommands_AddRemoveAutoAssignAndResetSyncSlots()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        Assert.Single(vm.Slots);
        Assert.False(vm.RemoveSlotCommand.CanExecute(null));

        vm.AddSlotCommand.Execute(null);

        Assert.Equal(2, host.EmulationManager.Slots.Count);
        Assert.Equal(2, vm.Slots.Count);
        Assert.Equal(2u, vm.Slots[1].SlotNumber);
        Assert.Equal("2 slots configured", vm.SlotCountText);
        Assert.Equal("Slot added. 2 of 4 slot(s) configured.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.True(vm.RemoveSlotCommand.CanExecute(null));
        Assert.Equal((uint)0, vm.Slots[1].SelectedKeyboard.DeviceID);
        Assert.Equal((uint)0, vm.Slots[1].SelectedMouse.DeviceID);

        var keyboard2 = TestDevices.CreateKeyboard(2);
        var mouse2 = TestDevices.CreateMouse(12);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        fixture.Monitor.MiceList.Add(mouse2);
        fixture.Monitor.RaiseDeviceChanged(keyboard2, isRemoved: false);
        fixture.Monitor.RaiseDeviceChanged(mouse2, isRemoved: false);
        Assert.Contains(vm.Slots[1].AvailableKeyboards, keyboard => keyboard.DeviceID == 2);

        vm.AutoAssignDevicesCommand.Execute(null);

        Assert.True(vm.Slots[1].SelectedKeyboard.Match(keyboard2));
        Assert.True(vm.Slots[1].SelectedMouse.Match(mouse2));
        Assert.Equal(
            "Free keyboards and mice were assigned to empty slots (2 of 2 slot(s) have a device).",
            vm.StatusMessage);
        Assert.False(vm.IsStatusError);

        vm.RemoveSlotCommand.Execute(null);

        Assert.Single(host.EmulationManager.Slots);
        Assert.Single(vm.Slots);
        Assert.Equal("Last slot removed. 1 slot(s) remain.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.False(vm.RemoveSlotCommand.CanExecute(null));

        var oldSlot = vm.Slots[0];
        var oldModel = oldSlot.Slot;
        oldSlot.ResetSlotCommand.Execute(null);

        Assert.NotSame(oldModel, vm.Slots[0].Slot);
        Assert.Same(host.EmulationManager.Slots[0], vm.Slots[0].Slot);
        Assert.Equal("Slot #1 reset.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);

        while (vm.AddSlotCommand.CanExecute(null))
        {
            vm.AddSlotCommand.Execute(null);
        }

        Assert.Equal(4, vm.Slots.Count);
        Assert.Equal("4 slots configured", vm.SlotCountText);
        Assert.False(vm.AddSlotCommand.CanExecute(null));
        Assert.True(vm.RemoveSlotCommand.CanExecute(null));
    }

    [Fact]
    public void ActivityLog_TrimsToMaximumAndClearRemovesEntries()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 500);
        using var vm = new MainViewModel(host, logHub);
        var logger = logHub.CreateLogger("LogTests");

        for (var index = 0; index < 405; index++)
        {
            logger.LogInformation("line {Index}", index);
        }

        Assert.Equal(400, vm.LogEntries.Count);
        Assert.Equal("line 5", vm.LogEntries[0].Message);
        Assert.Equal("line 404", vm.LogEntries[^1].Message);
        Assert.Equal(405, logHub.Count);

        vm.ClearLogsCommand.Execute(null);

        Assert.Empty(vm.LogEntries);
        Assert.Empty(logHub.Snapshot());
        Assert.Equal("Activity log cleared.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);

        logger.LogInformation("after clear");

        var entry = Assert.Single(vm.LogEntries);
        Assert.Equal("after clear", entry.Message);
    }

    [Fact]
    public void Dispose_UnsubscribesFromHostAndLogHub()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        var vm = new MainViewModel(host, logHub);
        var logger = logHub.CreateLogger("DisposeTests");

        vm.Dispose();
        vm.Dispose();

        host.Start();
        logger.LogInformation("after dispose");
        vm.Initialize();
        vm.RefreshFromHost();

        Assert.True(host.IsInputRunning);
        Assert.False(vm.IsInputRunning);
        Assert.Empty(vm.LogEntries);
        Assert.Empty(vm.Slots);
    }

    [Fact]
    public void HostStateAndMaskingChanges_RefreshStatusAndDiagnostics()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        host.Start();

        Assert.True(vm.IsInputRunning);
        Assert.Equal("Running", vm.DiagInputCapture);

        host.ApplyGameProfile(new GameProfile { Name = "Test Profile" });

        Assert.Equal("Test Profile", vm.DiagActiveProfile);
        Assert.Equal("Test Profile", vm.GameProfiles.ActiveProfileText);
        Assert.True(vm.GameProfiles.HasActiveProfile);

        fixture.Masking.SetRules(new[] { new HidMaskingRule("game", HideKeyboards: true, HideMice: true) });

        Assert.Equal("1", vm.DiagMaskingRuleCount);
        vm.Masking.RefreshFromHost();
        Assert.Equal("1 masking rule.", vm.Masking.RulesSummary);

        vm.RefreshDiagnosticsCommand.Execute(null);

        Assert.StartsWith("Updated ", vm.DiagnosticsUpdatedText);
        Assert.Equal("1", vm.DiagMaskingRuleCount);
    }

    [Fact]
    public void PresetChangesInPresetsTab_RefreshSlotAndProfileOptions()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        vm.Presets.NewPresetName = "custom";
        vm.Presets.AddPresetCommand.Execute(null);

        Assert.Equal("custom", vm.Presets.SelectedPreset?.Name);
        Assert.Contains(vm.GameProfiles.PresetNameOptions, option => option == "custom");
        Assert.Contains(vm.Slots[0].AvailablePresets, preset => preset.Name == "custom");
        Assert.Equal(Preset.Default.Name, vm.Slots[0].Slot.Preset.Name);

        var item = vm.Presets.SelectedPresetItem!;
        item.Name = "renamed";

        Assert.Contains(vm.GameProfiles.PresetNameOptions, option => option == "renamed");
        Assert.DoesNotContain(vm.GameProfiles.PresetNameOptions, option => option == "custom");
        Assert.Contains(vm.Slots[0].AvailablePresets, preset => preset.Name == "renamed");
        Assert.DoesNotContain(vm.Slots[0].AvailablePresets, preset => preset.Name == "custom");

        vm.Presets.SavePresetsCommand.Execute(null);
        Assert.True(File.Exists(vm.Presets.PresetsFilePath));

        var original = host.PresetManager.FindPreset("renamed");
        Assert.NotNull(original);
        vm.Slots[0].SelectedPreset = original;
        Assert.Same(original, host.EmulationManager.Slots[0].Preset);
        Assert.Equal("Preset 'renamed' selected for Slot #1.", vm.StatusMessage);

        vm.Presets.ReloadPresetsCommand.Execute(null);

        var reloaded = host.PresetManager.FindPreset("renamed");
        Assert.NotNull(reloaded);
        Assert.NotSame(original, reloaded);
        Assert.Equal("renamed", vm.Slots[0].SelectedPreset?.Name);
        Assert.Same(reloaded, vm.Slots[0].SelectedPreset);
        Assert.Same(reloaded, vm.Slots[0].Slot.Preset);
        Assert.Equal($"Presets reloaded from {vm.Presets.PresetsFilePath}.", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
    }

    [Fact]
    public void DriverMissing_ShowsBannerAndInstallCommandInstallsDriver()
    {
        using var fixture = new HostFixture();
        fixture.Bus.DriverInstalled = false;
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        var installCalls = 0;
        using var vm = new MainViewModel(host, logHub, installDriver: () =>
        {
            installCalls++;
            fixture.Bus.DriverInstalled = true;
            return true;
        });

        Assert.False(vm.IsDriverInstalled);
        Assert.True(vm.IsDriverMissing);
        Assert.True(vm.InstallDriverCommand.CanExecute(null));

        vm.InstallDriverCommand.Execute(null);

        Assert.Equal(1, installCalls);
        Assert.Equal(1, fixture.Bus.RefreshDriverStateCount);
        Assert.True(vm.IsDriverInstalled);
        Assert.False(vm.IsDriverMissing);
        Assert.False(vm.InstallDriverCommand.CanExecute(null));
        Assert.False(vm.IsStatusError);
        Assert.Equal("Virtual controller driver installed. You can start emulation now.", vm.StatusMessage);
        Assert.Contains(vm.LogEntries, entry => entry.Message == "Virtual controller driver installed");
    }

    [Fact]
    public void InstallDriver_WhenCancelled_ReportsErrorAndStaysMissing()
    {
        using var fixture = new HostFixture();
        fixture.Bus.DriverInstalled = false;
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub, installDriver: () => false);

        vm.InstallDriverCommand.Execute(null);

        Assert.True(vm.IsDriverMissing);
        Assert.True(vm.IsStatusError);
        Assert.Contains("cancelled or failed", vm.StatusMessage);
        Assert.Contains(vm.LogEntries, entry =>
            entry.Level == LogLevel.Warning
            && entry.Message == "Virtual controller driver installation did not complete");
    }

    [Fact]
    public void StartEmulation_WhenDriverMissing_ReportsActionableErrorWithoutThrowing()
    {
        using var fixture = new HostFixture();
        fixture.Bus.DriverInstalled = false;
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        fixture.Gamepads[0].PlugInException = new VirtualBusNotInstalledException("HIDMaestro driver is not installed!");
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub);

        vm.StartEmulationCommand.Execute(null);

        Assert.False(vm.IsEmulationStarted);
        Assert.True(vm.IsStatusError);
        Assert.Contains("Install driver", vm.StatusMessage);
        Assert.True(vm.IsDriverMissing);
        Assert.Contains(vm.LogEntries, entry =>
            entry.Level == LogLevel.Error
            && entry.Message == "Starting emulation failed: the virtual controller driver is not installed");
        Assert.Equal(SlotInvalidationReason.VirtualBus_Not_Installed, vm.Slots[0].InvalidateReason);
        Assert.Equal("Virtual controller driver is not installed", vm.Slots[0].StatusText);
    }

    [Fact]
    public void CircularDiagnostics_AreOptInAndCanBeCleared()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        using var vm = new MainViewModel(host, new LogHub(capacity: 50));

        Assert.False(vm.CircularDiagnosticsEnabled);
        Assert.False(host.AnalogRuntime.CircularDiagnosticsEnabled);
        Assert.StartsWith("0 sample(s)", vm.DiagCircularDiagnostics);

        var changed = ViewModelTestHelpers.RecordPropertyChanged(vm);
        vm.CircularDiagnosticsEnabled = true;
        Assert.True(host.AnalogRuntime.CircularDiagnosticsEnabled);
        Assert.Contains(nameof(MainViewModel.CircularDiagnosticsEnabled), changed);
        Assert.Contains(nameof(MainViewModel.DiagCircularDiagnostics), changed);

        var profile = new AnalogCircularMotionProfile();
        profile.LeftStick.Enabled = true;
        host.AnalogRuntime.SetCircularMotionProfile(profile);
        var timestamp = System.Diagnostics.Stopwatch.Frequency * 10L;
        host.AnalogRuntime.SubmitPresetAxis((uint)XboxAxis.X, short.MaxValue, timestamp);
        host.AnalogRuntime.Update(timestamp + System.Diagnostics.Stopwatch.Frequency / 100L);
        vm.RefreshDiagnosticsCommand.Execute(null);
        Assert.False(vm.DiagCircularDiagnostics.StartsWith("0 sample(s)", StringComparison.Ordinal));

        vm.ClearCircularDiagnosticsCommand.Execute(null);
        Assert.StartsWith("0 sample(s)", vm.DiagCircularDiagnostics);
        Assert.Empty(host.AnalogRuntime.GetCircularDiagnostics());

        vm.CircularDiagnosticsEnabled = false;
        Assert.False(host.AnalogRuntime.CircularDiagnosticsEnabled);
        Assert.StartsWith("0 sample(s)", vm.DiagCircularDiagnostics);
    }
}

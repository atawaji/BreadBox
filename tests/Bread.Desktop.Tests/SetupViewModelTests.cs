namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

public sealed class SetupViewModelTests
{
    private sealed class FakeStartupRegistration : IStartupRegistration
    {
        public bool IsEnabled() => false;

        public bool SetEnabled(bool enabled, out string? error)
        {
            error = null;
            return true;
        }
    }

    private sealed class Harness : IDisposable
    {
        public Harness(bool driverInstalled = true, Action<string>? seedSettingsFile = null, bool devices = false)
        {
            Fixture = new HostFixture();
            Fixture.Bus.DriverInstalled = driverInstalled;
            if (devices)
            {
                Fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
                Fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
            }

            SettingsPath = Fixture.Temp.File(SettingsStore.FileName);
            seedSettingsFile?.Invoke(SettingsPath);
            Service = new SettingsService(SettingsPath);
            Service.Load();
            Host = Fixture.CreateHost();
        }

        public HostFixture Fixture { get; }

        public string SettingsPath { get; }

        public SettingsService Service { get; }

        public BreadHost Host { get; }

        public int InstallCalls { get; private set; }

        public int ResumeStepAtInstallCall { get; private set; } = -1;

        public bool CompletedAtInstallCall { get; private set; } = true;

        public string? ScenarioAtInstallCall { get; private set; }

        public string? TargetProcessAtInstallCall { get; private set; }

        public bool InstallResult { get; set; } = true;

        public bool InstallMarksDriverInstalled { get; set; } = true;

        public SetupViewModel CreateVm(
            Func<bool>? installDriver = null,
            Func<bool>? isElevated = null,
            Action<Action>? dispatch = null,
            Func<bool>? useBackgroundInstall = null)
        {
            var vm = new SetupViewModel(
                Host,
                Service,
                dispatch: dispatch ?? (action => action()),
                installDriver: installDriver ?? DefaultInstall,
                isElevated: isElevated ?? (() => false),
                useBackgroundInstall: useBackgroundInstall ?? (() => false));
            return vm;
        }

        private bool DefaultInstall()
        {
            InstallCalls++;
            ResumeStepAtInstallCall = Service.Current.Setup.ResumeStep;
            CompletedAtInstallCall = Service.Current.Setup.Completed;
            ScenarioAtInstallCall = Service.Current.Setup.Scenario;
            TargetProcessAtInstallCall = Service.Current.Setup.TargetProcess;
            if (InstallResult && InstallMarksDriverInstalled)
            {
                Fixture.Bus.DriverInstalled = true;
            }

            return InstallResult;
        }

        public MainViewModel CreateMain(
            Func<bool>? installDriver = null,
            Action<Action>? dispatch = null,
            LogHub? logHub = null) =>
            new(
                Host,
                logHub ?? new LogHub(capacity: 50),
                dispatch: dispatch ?? (action => action()),
                installDriver: installDriver ?? DefaultInstall,
                settingsService: Service,
                startupRegistration: new FakeStartupRegistration());

        public void Dispose()
        {
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    private static void AdvanceTo(SetupViewModel vm, int step)
    {
        var guard = 0;
        while (vm.CurrentStep != step && guard++ < SetupViewModel.StepCount + 2)
        {
            vm.Next();
        }

        Assert.Equal(step, vm.CurrentStep);
    }

    [Fact]
    public void FreshProfile_OpensAtWelcome_NotCompleted()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();

        Assert.False(vm.IsOpen);
        Assert.False(h.Service.Current.Setup.Completed);

        vm.OpenForFirstRun();

        Assert.True(vm.IsOpen);
        Assert.Equal(SetupViewModel.WelcomeStep, vm.CurrentStep);
        Assert.Equal(7, SetupViewModel.StepCount);
        Assert.Equal("Step 1 of 7", vm.StepPositionText);
        Assert.True(vm.IsWelcomeStep);
        Assert.False(vm.CanGoBack);
        Assert.True(vm.CanNext);
        Assert.Equal("Next", vm.NextLabel);
        Assert.Equal("Welcome to Bread", vm.CurrentStepTitle);
        Assert.False(string.IsNullOrWhiteSpace(vm.CurrentStepSubtitle));
        Assert.True(vm.IsDriverInstalled);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void OpenForFirstRun_ResumesAtClampedPersistedStep(int resumeStep)
    {
        using var h = new Harness(seedSettingsFile: path =>
            File.WriteAllText(path,
                $"{{ \"schemaVersion\": 1, \"setup\": {{ \"completed\": false, \"resumeStep\": {resumeStep} }} }}"));
        using var vm = h.CreateVm();

        vm.OpenForFirstRun();

        Assert.Equal(resumeStep, vm.CurrentStep);
        Assert.Equal($"Step {resumeStep + 1} of 7", vm.StepPositionText);
        Assert.Equal(resumeStep > 0, vm.CanGoBack);
    }

    [Fact]
    public void BackAndNext_RespectBounds()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();

        vm.Back();
        Assert.Equal(0, vm.CurrentStep);

        for (var expected = 1; expected <= SetupViewModel.FinishStep; expected++)
        {
            vm.Next();
            Assert.Equal(expected, vm.CurrentStep);
        }

        Assert.True(vm.IsFinishStep);
        Assert.Equal("Finish", vm.NextLabel);
        Assert.True(vm.CanNext);
        Assert.True(vm.CanGoBack);

        // Back/Next around the Finish boundary does not finish until Next is pressed there.
        vm.Back();
        Assert.Equal(SetupViewModel.FinishStep - 1, vm.CurrentStep);
        vm.Next();
        Assert.Equal(SetupViewModel.FinishStep, vm.CurrentStep);
        Assert.True(vm.IsOpen);

        var completedRaised = false;
        vm.Completed += (_, _) => completedRaised = true;
        vm.Next();

        Assert.False(vm.IsOpen);
        Assert.True(h.Service.Current.Setup.Completed);
        Assert.True(completedRaised);
    }

    [Fact]
    public void Finish_GamepadPassthrough_SavesCompletedAndEnablesPassthrough()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        SetupCompletedEventArgs? completed = null;
        vm.Completed += (_, e) => completed = e;

        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.ScenarioStep);
        vm.IsGamepadPassthroughScenario = true;
        Assert.True(vm.WillEnableGamepadPassthrough);

        AdvanceTo(vm, SetupViewModel.FinishStep);
        Assert.Contains(vm.FinishSummary, line => line.Contains("Physical gamepad passthrough"));
        Assert.Contains(vm.FinishSummary, line => line.Contains("Gamepad passthrough after finishing: On"));

        vm.Next();

        Assert.False(vm.IsOpen);
        Assert.NotNull(completed);
        Assert.False(completed!.StartEmulation);
        Assert.False(completed.OpenControllerTesting);
        Assert.True(h.Service.Current.Setup.Completed);
        Assert.Equal(SetupPreferences.WelcomeStep, h.Service.Current.Setup.ResumeStep);
        Assert.Equal(SetupPreferences.ScenarioGamepadPassthrough, h.Service.Current.Setup.Scenario);
        Assert.True(h.Host.IsGamepadPassthroughEnabled);

        var reloaded = new SettingsService(h.SettingsPath).Load();
        Assert.True(reloaded.Setup.Completed);
        Assert.Equal(SetupPreferences.WelcomeStep, reloaded.Setup.ResumeStep);
        Assert.Equal(SetupPreferences.ScenarioGamepadPassthrough, reloaded.Setup.Scenario);
    }

    [Fact]
    public void Finish_KeyboardMouseScenario_DisablesPassthrough()
    {
        using var h = new Harness();
        h.Host.SetGamepadPassthrough(true);
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        vm.IsKeyboardMouseScenario = true;

        AdvanceTo(vm, SetupViewModel.FinishStep);
        vm.Next();

        Assert.True(h.Service.Current.Setup.Completed);
        Assert.Equal(SetupPreferences.ScenarioKeyboardMouse, h.Service.Current.Setup.Scenario);
        Assert.False(h.Host.IsGamepadPassthroughEnabled);
    }

    [Fact]
    public void OptionalStep_PersistsPreferencesAndValidatesTargetProcess()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();

        AdvanceTo(vm, SetupViewModel.OptionalStep);
        vm.KeyboardBlockingEnabled = true;
        vm.IntegrationsEnabled = true;
        vm.TargetProcess = new string('a', SetupViewModel.MaxTargetProcessLength + 1);

        vm.Next();

        Assert.Equal(SetupViewModel.OptionalStep, vm.CurrentStep);
        Assert.True(vm.IsStatusError);
        Assert.Contains("260", vm.StatusMessage);
        Assert.False(h.Service.Current.Setup.Completed);

        vm.TargetProcess = "  game.exe  ";
        Assert.False(vm.IsStatusError);
        vm.Next();
        Assert.Equal(SetupViewModel.FinishStep, vm.CurrentStep);

        vm.Next();

        Assert.True(h.Service.Current.Setup.Completed);
        Assert.True(h.Service.Current.Setup.KeyboardBlockingEnabled);
        Assert.True(h.Service.Current.Setup.IntegrationsEnabled);
        Assert.Equal("game.exe", h.Service.Current.Setup.TargetProcess);
        Assert.Contains(vm.FinishSummary, line => line.Contains("game.exe"));
    }

    [Fact]
    public void Finish_SaveFailure_StaysOpenWithError()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.FinishStep);

        // A directory at the settings path makes the atomic write fail deterministically.
        File.Delete(h.SettingsPath);
        Directory.CreateDirectory(h.SettingsPath);
        try
        {
            var raised = false;
            vm.Completed += (_, _) => raised = true;

            vm.Next();

            Assert.True(vm.IsOpen);
            Assert.True(vm.IsStatusError);
            Assert.Contains("could not be saved", vm.StatusMessage);
            Assert.False(raised);
            Assert.False(h.Service.Current.Setup.Completed);
        }
        finally
        {
            Directory.Delete(h.SettingsPath, recursive: true);
        }
    }

    [Fact]
    public void CloseWithoutFinish_LeavesCompletionUnchanged_AndRerunStartsAtWelcome()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();

        // Complete once.
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.FinishStep);
        vm.Next();
        Assert.True(h.Service.Current.Setup.Completed);
        Assert.False(h.Host.IsGamepadPassthroughEnabled);

        // Rerun: draft starts fresh at Welcome; completion stays true until Finish.
        vm.OpenCommand.Execute(null);
        Assert.True(vm.IsOpen);
        Assert.Equal(SetupViewModel.WelcomeStep, vm.CurrentStep);
        Assert.True(h.Service.Current.Setup.Completed);

        vm.IsGamepadPassthroughScenario = true;
        AdvanceTo(vm, SetupViewModel.FinishStep);
        vm.CloseCommand.Execute(null);

        Assert.False(vm.IsOpen);
        Assert.True(h.Service.Current.Setup.Completed);
        Assert.Equal(SetupPreferences.ScenarioKeyboardMouse, h.Service.Current.Setup.Scenario);
        Assert.False(h.Host.IsGamepadPassthroughEnabled);
        Assert.True(new SettingsService(h.SettingsPath).Load().Setup.Completed);
    }

    [Fact]
    public void InstallDriver_Missing_CannotExecuteWhenNotMissing()
    {
        using var h = new Harness(driverInstalled: true);
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        Assert.False(vm.IsDriverMissing);
        Assert.False(vm.InstallDriverCommand.CanExecute(null));
        vm.InstallDriverCommand.Execute(null);
        Assert.Equal(0, h.InstallCalls);
    }

    [Fact]
    public void InstallDriver_SavesResumeCheckpointBeforeDelegate_ThenRefreshesAndClears()
    {
        using var h = new Harness(driverInstalled: false);
        using var vm = h.CreateVm(isElevated: () => true);
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        Assert.True(vm.IsDriverMissing);
        Assert.True(vm.IsElevated);
        Assert.True(vm.InstallDriverCommand.CanExecute(null));
        Assert.Contains("Not installed", vm.DriverStatusText);

        vm.InstallDriverCommand.Execute(null);

        Assert.Equal(1, h.InstallCalls);
        Assert.Equal(SetupViewModel.EnvironmentStep, h.ResumeStepAtInstallCall);
        Assert.False(h.CompletedAtInstallCall);
        Assert.True(vm.IsOpen);
        Assert.Equal(SetupViewModel.EnvironmentStep, vm.CurrentStep);
        Assert.True(vm.IsDriverInstalled);
        Assert.False(vm.IsDriverMissing);
        Assert.False(vm.IsStatusError);
        Assert.Contains("installed", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(SetupPreferences.WelcomeStep, h.Service.Current.Setup.ResumeStep);
        Assert.False(h.Service.Current.Setup.Completed);
        Assert.False(vm.InstallDriverCommand.CanExecute(null));
    }

    [Fact]
    public void InstallDriver_Failure_StaysOnEnvironmentWithResumeCheckpointPersisted()
    {
        using var h = new Harness(driverInstalled: false);
        using var vm = h.CreateVm();
        h.InstallResult = false;
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        vm.InstallDriverCommand.Execute(null);

        Assert.Equal(1, h.InstallCalls);
        Assert.Equal(SetupViewModel.EnvironmentStep, h.ResumeStepAtInstallCall);
        Assert.True(vm.IsOpen);
        Assert.Equal(SetupViewModel.EnvironmentStep, vm.CurrentStep);
        Assert.True(vm.IsDriverMissing);
        Assert.True(vm.IsStatusError);
        Assert.Equal(SetupViewModel.EnvironmentStep, h.Service.Current.Setup.ResumeStep);
        Assert.False(h.Service.Current.Setup.Completed);
        Assert.Equal(SetupViewModel.EnvironmentStep, new SettingsService(h.SettingsPath).Load().Setup.ResumeStep);

        // Next launch resumes at Environment.
        using var vm2 = h.CreateVm();
        vm2.OpenForFirstRun();
        Assert.Equal(SetupViewModel.EnvironmentStep, vm2.CurrentStep);
    }

    [Fact]
    public void InstallDriver_DelegateThrows_ReportsError()
    {
        using var h = new Harness(driverInstalled: false);
        using var vm = h.CreateVm(installDriver: () => throw new InvalidOperationException("uac failed"));
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        vm.InstallDriverCommand.Execute(null);

        Assert.True(vm.IsOpen);
        Assert.True(vm.IsStatusError);
        Assert.Contains("uac failed", vm.StatusMessage);
        Assert.False(vm.IsBusy);
        Assert.Equal(SetupViewModel.EnvironmentStep, h.Service.Current.Setup.ResumeStep);
    }

    [Fact]
    public void EnvironmentStep_ShowsCountsAndRefreshes()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        Assert.Equal(0, vm.KeyboardCount);
        Assert.Equal(0, vm.MouseCount);

        var keyboard = TestDevices.CreateKeyboard(1);
        var mouse = TestDevices.CreateMouse(11);
        h.Fixture.Monitor.KeyboardsList.Add(keyboard);
        h.Fixture.Monitor.MiceList.Add(mouse);
        h.Fixture.Monitor.RaiseDeviceChanged(keyboard, isRemoved: false);
        h.Fixture.Monitor.RaiseDeviceChanged(mouse, isRemoved: false);

        vm.RefreshDevicesCommand.Execute(null);

        Assert.Equal(1, vm.KeyboardCount);
        Assert.Equal(1, vm.MouseCount);
        Assert.Contains("1 keyboard(s) and 1 mouse/mice", vm.DeviceCountsText);
    }

    [Fact]
    public void DevicesStep_ListsSlots_BuildsOptionsLikeSlotCards_AndChangesSelection()
    {
        using var h = new Harness(devices: true);
        var keyboard = h.Fixture.Monitor.KeyboardsList[0];
        var mouse = h.Fixture.Monitor.MiceList[0];
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.DevicesStep);

        var row = Assert.Single(vm.Slots);
        Assert.Equal(1u, row.SlotNumber);
        Assert.Equal("Slot #1", row.SlotTitle);
        Assert.Contains(row.AvailableKeyboards, option => ReferenceEquals(option, keyboard));
        Assert.Contains(row.AvailableKeyboards, option => option.DeviceID == 0);
        Assert.Contains(row.AvailableMice, option => ReferenceEquals(option, mouse));
        Assert.True(row.CanEditDevices);

        row.SelectedKeyboard = keyboard;
        row.SelectedMouse = mouse;

        Assert.True(h.Host.EmulationManager.Slots[0].Keyboard.Match(keyboard));
        Assert.True(h.Host.EmulationManager.Slots[0].Mouse.Match(mouse));
        Assert.Contains("Test Keyboard 1", row.DeviceSummary);
        Assert.Contains("Test Mouse 1", row.DeviceSummary);

        // Never unset a device from a null write (ComboBox rebuild).
        row.SelectedKeyboard = null!;
        Assert.True(h.Host.EmulationManager.Slots[0].Keyboard.Match(keyboard));
    }

    [Fact]
    public void DevicesStep_KeepsCurrentDeviceEvenIfNotEnumerated()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        var phantom = new Keyboard(99, @"HID\PHANTOM", "Phantom", "Unplugged Keyboard");
        h.Host.SelectDevicesForSlot(1, phantom, Mouse.None);

        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.DevicesStep);

        var row = Assert.Single(vm.Slots);
        Assert.Contains(row.AvailableKeyboards, option => ReferenceEquals(option, phantom));
        Assert.Same(phantom, row.SelectedKeyboard);
    }

    [Fact]
    public void DevicesStep_AutoAssignFillsEmptySlots()
    {
        using var h = new Harness(devices: true);
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.DevicesStep);

        vm.AutoAssignDevicesCommand.Execute(null);

        var row = Assert.Single(vm.Slots);
        Assert.NotEqual(0u, row.SelectedKeyboard.DeviceID);
        Assert.NotEqual(0u, row.SelectedMouse.DeviceID);
        Assert.False(vm.IsStatusError);
    }

    [Fact]
    public void PresetStep_ListsPresets_AndSelectingAppliesToAllSlots()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.PresetStep);

        Assert.True(vm.HasPresets);
        Assert.Equal(h.Host.Presets.Count, vm.Presets.Count);
        Assert.NotNull(vm.SelectedPreset);
        Assert.False(string.IsNullOrWhiteSpace(vm.SelectedPreset!.Summary));

        var target = vm.Presets.Last();
        vm.SelectedPreset = target;

        Assert.Same(target.Preset, h.Host.EmulationManager.Slots[0].Preset);
        Assert.False(vm.IsStatusError);
        Assert.Contains(target.Name, vm.SelectedPresetText);
    }

    [Fact]
    public void CompletedEvent_CarriesStartAndOpenFlags()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        SetupCompletedEventArgs? completed = null;
        vm.Completed += (_, e) => completed = e;
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.FinishStep);
        vm.StartEmulationOnFinish = true;
        vm.OpenControllerTestingOnFinish = true;

        vm.Next();

        Assert.NotNull(completed);
        Assert.True(completed!.StartEmulation);
        Assert.True(completed.OpenControllerTesting);
    }

    [Fact]
    public void MainViewModel_ApplySetupOnStartup_OpensWizardForFreshProfile()
    {
        using var h = new Harness();
        using var vm = h.CreateMain();

        vm.ApplySetupOnStartup();

        Assert.True(vm.Setup.IsOpen);
        Assert.Equal(SetupViewModel.WelcomeStep, vm.Setup.CurrentStep);
        Assert.False(h.Host.IsGamepadPassthroughEnabled);
    }

    [Fact]
    public void MainViewModel_ApplySetupOnStartup_SkipsWizardAndAppliesPassthroughWhenCompleted()
    {
        using var h = new Harness();
        var candidate = h.Service.Current.Clone();
        candidate.Setup.Completed = true;
        candidate.Setup.Scenario = SetupPreferences.ScenarioGamepadPassthrough;
        h.Service.Save(candidate, h.Host);
        h.Host.SetGamepadPassthrough(false);
        using var vm = h.CreateMain();

        vm.ApplySetupOnStartup();

        Assert.False(vm.Setup.IsOpen);
        Assert.True(h.Host.IsGamepadPassthroughEnabled);
    }

    [Fact]
    public void MainViewModel_SetupCompleted_StartsEmulationOpensTestingAndSetsStatus()
    {
        using var h = new Harness(devices: true);
        using var vm = h.CreateMain();
        var navigation = new List<string>();
        vm.NavigationRequested += (_, key) => navigation.Add(key);
        vm.ApplySetupOnStartup();

        AdvanceTo(vm.Setup, SetupViewModel.FinishStep);
        vm.Setup.StartEmulationOnFinish = true;
        vm.Setup.OpenControllerTestingOnFinish = true;
        vm.Setup.Next();

        Assert.False(vm.Setup.IsOpen);
        Assert.True(h.Host.IsEmulationStarted);
        Assert.Contains("Setup complete", vm.StatusMessage);
        Assert.False(vm.IsStatusError);
        Assert.Equal(new[] { "ControllerTesting" }, navigation);
    }

    [Fact]
    public void MainViewModel_SetupCompleted_WithoutFlagsDoesNotStartEmulationOrNavigate()
    {
        using var h = new Harness();
        using var vm = h.CreateMain();
        var navigation = new List<string>();
        vm.NavigationRequested += (_, key) => navigation.Add(key);
        vm.ApplySetupOnStartup();

        AdvanceTo(vm.Setup, SetupViewModel.FinishStep);
        vm.Setup.Next();

        Assert.False(h.Host.IsEmulationStarted);
        Assert.Empty(navigation);
        Assert.Contains("Setup complete", vm.StatusMessage);
    }

    [Fact]
    public void SettingsPageSave_PreservesSetupSectionAndCompletion()
    {
        using var h = new Harness();
        var candidate = h.Service.Current.Clone();
        candidate.Setup.Completed = true;
        candidate.Setup.Scenario = SetupPreferences.ScenarioGamepadPassthrough;
        candidate.Setup.TargetProcess = "game.exe";
        candidate.Setup.KeyboardBlockingEnabled = true;
        candidate.Setup.IntegrationsEnabled = true;
        candidate.Setup.ResumeStep = 0;
        Assert.True(h.Service.Save(candidate, h.Host).Success);
        using var vm = h.CreateMain();

        vm.Settings.StartMinimized = true;
        vm.Settings.Save();

        Assert.False(vm.Settings.IsStatusError);
        var saved = h.Service.Current.Setup;
        Assert.True(saved.Completed);
        Assert.Equal(SetupPreferences.ScenarioGamepadPassthrough, saved.Scenario);
        Assert.Equal("game.exe", saved.TargetProcess);
        Assert.True(saved.KeyboardBlockingEnabled);
        Assert.True(saved.IntegrationsEnabled);
        Assert.Equal(0, saved.ResumeStep);

        var reloaded = new SettingsService(h.SettingsPath).Load();
        Assert.True(reloaded.Setup.Completed);
        Assert.Equal(SetupPreferences.ScenarioGamepadPassthrough, reloaded.Setup.Scenario);
        Assert.Equal("game.exe", reloaded.Setup.TargetProcess);
    }

    [Fact]
    public void SettingsPageSave_PreservesLegacyUpgradedCompletion()
    {
        using var h = new Harness(seedSettingsFile: path =>
            File.WriteAllText(path, "{ \"schemaVersion\": 1, \"general\": { \"theme\": \"Dark\" } }"));
        Assert.True(h.Service.Current.Setup.Completed);
        using var vm = h.CreateMain();

        vm.Settings.StartMinimized = true;
        vm.Settings.Save();

        Assert.False(vm.Settings.IsStatusError);
        Assert.True(h.Service.Current.Setup.Completed);
        Assert.True(new SettingsService(h.SettingsPath).Load().Setup.Completed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InstallDriver_DoesNotPersistDraftAnswers_OnCheckpointOrCompletion(bool installSucceeds)
    {
        using var h = new Harness(
            driverInstalled: false,
            seedSettingsFile: path => File.WriteAllText(
                path,
                "{ \"schemaVersion\": 1, \"setup\": { \"completed\": false, \"scenario\": \"custom\", "
                + "\"targetProcess\": \"orig.exe\", \"keyboardBlockingEnabled\": true, "
                + "\"integrationsEnabled\": true, \"resumeStep\": 0 } }"));
        h.InstallResult = installSucceeds;
        using var vm = h.CreateVm(isElevated: () => true);

        var original = h.Service.Current.Setup;
        var originalScenario = original.Scenario;
        var originalTarget = original.TargetProcess;
        var originalBlocking = original.KeyboardBlockingEnabled;
        var originalIntegrations = original.IntegrationsEnabled;

        vm.OpenForFirstRun();

        // Change uncommitted draft answers: scenario, optional toggles and an oversize target.
        AdvanceTo(vm, SetupViewModel.ScenarioStep);
        vm.IsGamepadPassthroughScenario = true;
        AdvanceTo(vm, SetupViewModel.OptionalStep);
        vm.KeyboardBlockingEnabled = !originalBlocking;
        vm.IntegrationsEnabled = !originalIntegrations;
        vm.TargetProcess = new string('x', SetupViewModel.MaxTargetProcessLength + 20);

        // Walk back to Environment (Back does not validate) and install the driver.
        for (var step = 0; step < SetupViewModel.OptionalStep - SetupViewModel.EnvironmentStep; step++)
        {
            vm.Back();
        }

        Assert.Equal(SetupViewModel.EnvironmentStep, vm.CurrentStep);
        // The oversize draft target must not block the driver install checkpoint.
        Assert.True(vm.InstallDriverCommand.CanExecute(null));
        vm.InstallDriverCommand.Execute(null);

        Assert.Equal(1, h.InstallCalls);
        Assert.Equal(SetupViewModel.EnvironmentStep, h.ResumeStepAtInstallCall);
        Assert.False(h.CompletedAtInstallCall);
        Assert.Equal(originalScenario, h.ScenarioAtInstallCall);
        Assert.Equal(originalTarget, h.TargetProcessAtInstallCall);
        Assert.Equal(installSucceeds ? SetupViewModel.WelcomeStep : SetupViewModel.EnvironmentStep, h.Service.Current.Setup.ResumeStep);

        // Closing after the install leaves the persisted answers at their pre-open values.
        vm.Close();
        Assert.False(vm.IsOpen);

        var reloaded = new SettingsService(h.SettingsPath).Load();
        Assert.False(reloaded.Setup.Completed);
        Assert.Equal(originalScenario, reloaded.Setup.Scenario);
        Assert.Equal(originalTarget, reloaded.Setup.TargetProcess);
        Assert.Equal(originalBlocking, reloaded.Setup.KeyboardBlockingEnabled);
        Assert.Equal(originalIntegrations, reloaded.Setup.IntegrationsEnabled);
        Assert.Equal(installSucceeds ? SetupViewModel.WelcomeStep : SetupViewModel.EnvironmentStep, reloaded.Setup.ResumeStep);

        // Next launch must not enable passthrough from the discarded draft scenario.
        h.Host.SetGamepadPassthrough(true);
        using var vm2 = h.CreateMain();
        vm2.ApplySetupOnStartup();

        Assert.True(vm2.Setup.IsOpen);
        Assert.False(h.Host.IsGamepadPassthroughEnabled);
        Assert.Equal(installSucceeds ? SetupViewModel.WelcomeStep : SetupViewModel.EnvironmentStep, vm2.Setup.CurrentStep);
    }

    [Fact]
    public void MainViewModel_SetupCompleted_StartEmulationFailure_KeepsErrorStatus()
    {
        using var h = new Harness(devices: true);
        h.Fixture.Gamepads[0].PlugInException =
            new VirtualBusNotInstalledException("HIDMaestro driver is not installed!");
        h.Fixture.Bus.DriverInstalled = false;
        using var vm = h.CreateMain();
        var navigation = new List<string>();
        vm.NavigationRequested += (_, key) => navigation.Add(key);
        vm.ApplySetupOnStartup();

        AdvanceTo(vm.Setup, SetupViewModel.FinishStep);
        vm.Setup.StartEmulationOnFinish = true;
        vm.Setup.OpenControllerTestingOnFinish = true;
        vm.Setup.Next();

        Assert.False(vm.Setup.IsOpen);
        Assert.False(h.Host.IsEmulationStarted);
        Assert.True(vm.IsStatusError);
        Assert.Contains("not installed", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Setup complete", vm.StatusMessage);
        Assert.Equal(new[] { "ControllerTesting" }, navigation);
    }

    [Fact]
    public void RefreshPresets_OnReentry_SelectedPresetStaysALiveRowInPresets()
    {
        using var h = new Harness();
        using var vm = h.CreateVm();
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.PresetStep);

        var initial = vm.SelectedPreset;
        Assert.NotNull(initial);
        Assert.Contains(initial, vm.Presets);

        var properties = ViewModelTestHelpers.RecordPropertyChanged(vm);

        // Leave the Preset step and come back: the preset collection is unchanged.
        vm.Next();
        vm.Back();

        Assert.True(vm.IsPresetStep);
        Assert.NotNull(vm.SelectedPreset);
        Assert.Contains(vm.SelectedPreset, vm.Presets);
        Assert.Same(initial, vm.SelectedPreset);
        Assert.Contains(initial!.Name, vm.SelectedPresetText);
        Assert.DoesNotContain(nameof(SetupViewModel.SelectedPreset), properties);
    }

    [Fact]
    public async Task InstallDriver_BackgroundPath_HoldsBusyUntilQueuedCallbackCompletes()
    {
        using var h = new Harness(driverInstalled: false);
        var queued = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var vm = h.CreateVm(
            dispatch: action => queued.TrySetResult(action),
            useBackgroundInstall: () => true);
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        Assert.True(vm.InstallDriverCommand.CanExecute(null));
        vm.InstallDriverCommand.Execute(null);

        // The installer runs off-thread; the UI callback is queued, not run yet.
        var callback = await queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsBusy);
        Assert.False(vm.CloseCommand.CanExecute(null));
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.False(vm.BackCommand.CanExecute(null));
        Assert.Contains("Installing", vm.StatusMessage);

        callback();

        Assert.False(vm.IsBusy);
        Assert.Equal(1, h.InstallCalls);
        Assert.True(vm.IsDriverInstalled);
        Assert.False(vm.IsStatusError);
        Assert.Contains("installed", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(SetupPreferences.WelcomeStep, h.Service.Current.Setup.ResumeStep);
        Assert.False(h.Service.Current.Setup.Completed);
        Assert.True(vm.CloseCommand.CanExecute(null));
    }

    [Fact]
    public async Task InstallDriver_BackgroundPath_DisposeBeforeQueuedCallbackSkipsCompletionWithoutThrowing()
    {
        using var h = new Harness(driverInstalled: false);
        var queued = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var vm = h.CreateVm(
            dispatch: action => queued.TrySetResult(action),
            useBackgroundInstall: () => true);
        vm.OpenForFirstRun();
        AdvanceTo(vm, SetupViewModel.EnvironmentStep);

        vm.InstallDriverCommand.Execute(null);

        var callback = await queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(vm.IsBusy);

        vm.Dispose();
        var exception = Record.Exception(callback);

        Assert.Null(exception);
        Assert.Equal(1, h.InstallCalls);
        // Complete was skipped: busy stays set, the host state was not refreshed and the
        // persisted checkpoint was not cleared.
        Assert.True(vm.IsBusy);
        Assert.Equal(0, h.Fixture.Bus.RefreshDriverStateCount);
        Assert.Contains("Installing", vm.StatusMessage);
        Assert.Equal(SetupViewModel.EnvironmentStep, h.Service.Current.Setup.ResumeStep);
        Assert.False(h.Service.Current.Setup.Completed);
    }
}

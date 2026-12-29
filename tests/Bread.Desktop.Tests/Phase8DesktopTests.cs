namespace Bread.Desktop.Tests;

using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Application.Tests;
using Bread.Core.Preset;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

public sealed class Phase8DesktopTests
{
    private sealed class FakeStartupRegistration : IStartupRegistration
    {
        public bool Enabled { get; set; }

        public int SetCount { get; private set; }

        public bool Fail { get; set; }

        public Action<bool>? OnSet { get; set; }

        public bool IsEnabled() => Enabled;

        public bool SetEnabled(bool enabled, out string? error)
        {
            SetCount++;
            OnSet?.Invoke(enabled);
            if (Fail)
            {
                error = "registry write denied";
                return false;
            }

            Enabled = enabled;
            error = null;
            return true;
        }
    }

    [Fact]
    public void SettingsViewModel_RejectsMalformedNumbersAndDuplicateHotkeysWithoutSaving()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var service = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        var startup = new FakeStartupRegistration();
        var vm = new SettingsViewModel(service, host, startup);

        Assert.Equal("Editing saved settings.", vm.StatusMessage);
        Assert.Equal("2048", vm.InputQueueCapacity);

        vm.InputQueueCapacity = "nope";
        vm.Save();
        Assert.True(vm.IsStatusError);
        Assert.Contains("Input queue capacity must be a whole number.", vm.ValidationErrors);
        Assert.False(File.Exists(service.FilePath));
        Assert.Equal(0, startup.SetCount);

        vm.RevertCommand.Execute(null);
        Assert.Equal("2048", vm.InputQueueCapacity);
        Assert.False(vm.IsStatusError);

        vm.Hotkeys.Single(binding => binding.Action == HotkeyAction.ToggleEmulation).Gesture = "alt + ctrl + f9";
        vm.Hotkeys.Single(binding => binding.Action == HotkeyAction.PauseTranslation).Gesture = "Ctrl+Alt+F9";
        vm.Save();
        Assert.True(vm.IsStatusError);
        Assert.Contains("assigned to both", vm.ValidationErrors);
        Assert.False(File.Exists(service.FilePath));
        Assert.Equal(0, startup.SetCount);

        vm.Hotkeys.Single(binding => binding.Action == HotkeyAction.PauseTranslation).Gesture = "";
        vm.InputQueueCapacity = "15";
        vm.Save();
        Assert.True(vm.IsStatusError);
        Assert.Contains("Input queue capacity must be between 16 and 65536.", vm.ValidationErrors);
        Assert.False(File.Exists(service.FilePath));
        Assert.Equal(0, startup.SetCount);
    }

    [Fact]
    public void SettingsViewModel_SaveSynchronizesStartupFirstPersistsAppliesLiveAndReportsRestart()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var filePath = fixture.Temp.File(SettingsStore.FileName);
        var service = new SettingsService(filePath);
        var startup = new FakeStartupRegistration();
        var observedFileExists = new List<bool>();
        startup.OnSet = _ => observedFileExists.Add(File.Exists(filePath));
        var vm = new SettingsViewModel(service, host, startup);
        var saved = new List<AppSettings>();
        vm.Saved += (_, settings) => saved.Add(settings);

        vm.StartWithWindows = true;
        vm.Theme = "Dark";
        vm.InputQueueCapacity = "4096";
        vm.MouseMoveDeadZone = "4";
        vm.AutomaticSwitchingEnabled = false;
        vm.PollIntervalSeconds = "7";
        vm.RefreshIntervalMs = "750";
        vm.Hotkeys.Single(binding => binding.Action == HotkeyAction.ToggleEmulation).Gesture = "alt + ctrl + f9";
        vm.Save();

        Assert.False(vm.IsStatusError);
        Assert.True(startup.Enabled);
        Assert.Equal(1, startup.SetCount);
        Assert.Equal(new[] { false }, observedFileExists);
        Assert.True(File.Exists(filePath));
        var single = Assert.Single(saved);
        Assert.Equal("Dark", single.General.Theme);
        Assert.Equal("Ctrl+Alt+F9", single.Hotkeys.Bindings["ToggleEmulation"]);
        Assert.Equal(750, single.Diagnostics.RefreshIntervalMs);
        Assert.Equal(4, host.MouseMoveDeadZone);
        Assert.False(host.AutomaticProfileSwitchingEnabled);
        Assert.Equal(7, host.GameProfilePollIntervalSeconds);
        Assert.Contains("next time Bread starts", vm.StatusMessage);
        Assert.Equal("Ctrl+Alt+F9", vm.Hotkeys.Single(binding => binding.Action == HotkeyAction.ToggleEmulation).Gesture);

        var reloaded = new SettingsService(filePath);
        var loaded = reloaded.Load();
        Assert.Equal("Dark", loaded.General.Theme);
        Assert.Equal(4096, loaded.Performance.InputQueueCapacity);
        Assert.Equal("Ctrl+Alt+F9", loaded.Hotkeys.Bindings["ToggleEmulation"]);

        vm.InputQueueCapacity = "8192";
        vm.RevertCommand.Execute(null);
        Assert.Equal("4096", vm.InputQueueCapacity);

        vm.InputQueueCapacity = "8192";
        vm.Save();
        Assert.False(vm.IsStatusError);
        Assert.Equal(1, startup.SetCount);
        Assert.Contains("next time Bread starts", vm.StatusMessage);
        Assert.Equal(8192, service.Current.Performance.InputQueueCapacity);
    }

    [Fact]
    public void SettingsViewModel_StartupFailureAbortsSaveAndRestoresNothing()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var filePath = fixture.Temp.File(SettingsStore.FileName);
        var service = new SettingsService(filePath);
        var startup = new FakeStartupRegistration { Fail = true };
        var savedCount = 0;
        var vm = new SettingsViewModel(service, host, startup);
        vm.Saved += (_, _) => savedCount++;

        vm.StartWithWindows = true;
        vm.MouseMoveDeadZone = "5";
        vm.Save();

        Assert.True(vm.IsStatusError);
        Assert.Contains("start with Windows could not be updated", vm.StatusMessage);
        Assert.Contains("registry write denied", vm.StatusMessage);
        Assert.False(File.Exists(filePath));
        Assert.False(startup.Enabled);
        Assert.Equal(0, savedCount);
        Assert.Equal(0, host.MouseMoveDeadZone);
        Assert.False(service.Current.General.StartWithWindows);

        vm.StartWithWindows = false;
        vm.Save();
        Assert.False(vm.IsStatusError);
        Assert.True(File.Exists(filePath));
        Assert.Equal(5, host.MouseMoveDeadZone);
        Assert.Equal(1, savedCount);
    }

    [Fact]
    public void SettingsViewModel_ServiceSaveFailureRestoresStartupRegistration()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settingsPath = fixture.Temp.File(SettingsStore.FileName);
        Directory.CreateDirectory(settingsPath);
        var service = new SettingsService(settingsPath);
        var startup = new FakeStartupRegistration();
        var vm = new SettingsViewModel(service, host, startup);

        vm.StartWithWindows = true;
        vm.Save();

        Assert.True(vm.IsStatusError);
        Assert.Contains("could not be saved", vm.StatusMessage);
        Assert.Equal(2, startup.SetCount);
        Assert.False(startup.Enabled);
        Assert.False(service.Current.General.StartWithWindows);
    }

    [Fact]
    public void MainViewModel_HotkeyEntryPointsDriveHostStateAndReportErrors()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        host.PresetManager.AddPreset(new Preset { Name = "second" });
        var service = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        var startup = new FakeStartupRegistration();
        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(host, logHub, settingsService: service, startupRegistration: startup);
        var toggleRequests = 0;
        vm.ToggleWindowRequested += (_, _) => toggleRequests++;
        var errors = new List<string>();
        vm.CriticalErrorRaised += (_, message) => errors.Add(message);

        vm.HandleHotkeyAction(HotkeyAction.ToggleWindow);
        Assert.Equal(1, toggleRequests);

        vm.HandleHotkeyAction(HotkeyAction.PauseTranslation);
        Assert.False(host.IsTranslationPaused);
        Assert.Contains("not paused because emulation is stopped", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        vm.HandleHotkeyAction(HotkeyAction.ToggleEmulation);
        Assert.True(host.IsEmulationStarted);
        Assert.True(vm.IsEmulationStarted);
        Assert.Contains("Emulating 1 controller(s)", vm.TrayStatusText);

        vm.HandleHotkeyAction(HotkeyAction.PauseTranslation);
        Assert.True(host.IsTranslationPaused);
        Assert.True(vm.IsTranslationPaused);
        Assert.Contains("Paused", vm.TrayStatusText);
        Assert.Equal("Translation paused", vm.TranslationStateText);

        vm.HandleHotkeyAction(HotkeyAction.EmergencyStop);
        Assert.False(host.IsEmulationStarted);
        Assert.False(host.IsTranslationPaused);
        Assert.False(vm.IsTranslationPaused);
        Assert.Contains("Emergency stop", vm.StatusMessage);
        Assert.DoesNotContain("Paused", vm.TrayStatusText);

        vm.HandleHotkeyAction(HotkeyAction.ToggleMasking);
        Assert.True(vm.IsStatusError);
        Assert.Contains("Masking is unavailable", vm.StatusMessage);
        Assert.Single(errors);
        Assert.Equal(vm.StatusMessage, errors[0]);
        Assert.Contains("Emulation stopped", vm.TrayStatusText);

        Assert.True(host.SetSelectedSlot(1));
        vm.HandleHotkeyAction(HotkeyAction.NextPreset);
        Assert.StartsWith("Preset switched to", vm.StatusMessage);

        Assert.True(host.AddSlot());
        vm.HandleHotkeyAction(HotkeyAction.NextSlot);
        Assert.Equal(2u, host.SelectedSlot);
        Assert.Equal("Selected controller slot #2.", vm.StatusMessage);

        vm.HandleHotkeyAction(HotkeyAction.CancelMacros);
        Assert.Equal("No macro is running.", vm.StatusMessage);
    }

    [Fact]
    public void MainViewModel_InitializeHonorsCaptureOffAndLiveDiagnosticsIntervalUpdates()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = new AppSettings();
        settings.Input.StartCaptureOnStartup = false;
        settings.Diagnostics.RefreshIntervalMs = 500;
        var service = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        var startup = new FakeStartupRegistration();
        Assert.True(service.Save(settings).Success);

        var logHub = new LogHub(capacity: 50);
        using var vm = new MainViewModel(
            host,
            logHub,
            dispatch: action => action(),
            settingsService: service,
            startupRegistration: startup);

        Assert.Equal(500, vm.DiagnosticsRefreshIntervalMs);
        var applied = new List<AppSettings>();
        vm.SettingsApplied += (_, settingsApplied) => applied.Add(settingsApplied);

        vm.Initialize();

        Assert.False(host.IsInputRunning);
        Assert.False(vm.IsInputRunning);
        Assert.False(vm.IsStatusError);
        Assert.Contains("stay off at startup", vm.StatusMessage);
        Assert.True(vm.StartCaptureCommand.CanExecute(null));

        vm.Settings.RefreshIntervalMs = "750";
        vm.Settings.SaveCommand.Execute(null);

        Assert.False(vm.Settings.IsStatusError);
        Assert.Equal(750, vm.DiagnosticsRefreshIntervalMs);
        var single = Assert.Single(applied);
        Assert.Equal(750, single.Diagnostics.RefreshIntervalMs);
        Assert.Equal(750, service.Current.Diagnostics.RefreshIntervalMs);
    }
}

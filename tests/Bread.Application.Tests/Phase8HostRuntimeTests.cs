namespace Bread.Application.Tests;

using Bread.Application.Settings;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Masking;
using Bread.Core.Preset;
using Bread.Core.Settings;
using Bread.Core.Translation;

public sealed class Phase8HostRuntimeTests
{
    private static void AddDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static ManualTimer[] Timers(HostFixture fixture) =>
        fixture.Time.ActiveTimers.Where(timer => timer.Period > TimeSpan.FromSeconds(1)).ToArray();

    [Fact]
    public void PauseTranslation_ReleasesOutputsAndResumesWithoutReplayingPausedInput()
    {
        using var fixture = new HostFixture();
        AddDevices(fixture);
        var keyboardOutput = new FakeKeyboardOutput();
        var host = fixture.CreateHost(keyboardOutput: keyboardOutput);
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.AddOrUpdate(new InputMapping(
                "k-to-a",
                new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.K, "Key.K"),
                new TargetAction(TargetActionType.VirtualGamepadButton, 111u, "A")
                {
                    SemanticId = "Pad.FaceSouth",
                },
                MappingDirection.KeyboardToGamepad));
            host.StartEmulation();
            var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
            host.InputStateStore.UpdateKeyboard(
                new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.K, "Key.K"),
                true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            host.SetTranslationPaused(true);

            Assert.True(host.IsTranslationPaused);
            Assert.True(host.Splitter.IsTranslationPaused);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(keyboardOutput.IsPressed(InputKey.G));

            host.InputStateStore.UpdateKeyboard(
                new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.K, "Key.K"),
                false);
            host.SetTranslationPaused(false);
            Assert.False(host.IsTranslationPaused);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));

            host.InputStateStore.UpdateKeyboard(
                new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.K, "Key.K"),
                true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void PauseTranslation_RejectsOutOfRangeDeadZoneAndReportsSupport()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();

        Assert.True(host.SetMouseMoveDeadZone(5));
        Assert.Equal(5, host.MouseMoveDeadZone);
        Assert.Equal(5, fixture.Monitor.MouseMoveDeadZone);
        Assert.Throws<ArgumentOutOfRangeException>(() => host.SetMouseMoveDeadZone(13));
        Assert.Throws<ArgumentOutOfRangeException>(() => host.SetMouseMoveDeadZone(-1));
        Assert.Equal(5, fixture.Monitor.MouseMoveDeadZone);
    }

    [Fact]
    public void AutomaticProfileSwitching_DisableStopsTimersAndEnableRestartsThem()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        host.Start();
        Assert.Single(Timers(fixture));
        Assert.True(host.AutomaticProfileSwitchingEnabled);
        Assert.Equal(2, host.GameProfilePollIntervalSeconds);

        host.SetAutomaticProfileSwitching(false);
        Assert.Empty(Timers(fixture));
        Assert.False(host.AutomaticProfileSwitchingEnabled);

        host.SetGameProfilePollIntervalSeconds(5);
        Assert.Equal(5, host.GameProfilePollIntervalSeconds);
        Assert.Empty(Timers(fixture));

        host.SetAutomaticProfileSwitching(true);
        var timer = Assert.Single(Timers(fixture));
        Assert.Equal(TimeSpan.FromSeconds(5), timer.Period);
        Assert.Throws<ArgumentOutOfRangeException>(() => host.SetGameProfilePollIntervalSeconds(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => host.SetGameProfilePollIntervalSeconds(61));
    }

    [Fact]
    public void EmergencyStop_StopsEmulationAndReleasesVirtualControls()
    {
        using var fixture = new HostFixture();
        AddDevices(fixture);
        using var host = fixture.CreateHost();
        Assert.False(host.EmergencyStop());

        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
        host.ApplyOutputTestPattern(1, 1);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

        Assert.True(host.EmergencyStop());
        Assert.False(host.IsEmulationStarted);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(gamepad.IsOwned);
        Assert.True(host.IsInputRunning);
    }

    [Fact]
    public void AdjacentPresetAndSlotNavigationWraps()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        host.PresetManager.AddPreset(new Preset { Name = "second" });
        host.AddSlot();
        host.AddSlot();

        Assert.Equal((uint)1, host.SelectedSlot);
        Assert.True(host.SelectAdjacentSlot(1));
        Assert.Equal((uint)2, host.SelectedSlot);
        Assert.True(host.SelectAdjacentSlot(-1));
        Assert.Equal((uint)1, host.SelectedSlot);
        Assert.True(host.SelectAdjacentSlot(-1));
        Assert.Equal((uint)3, host.SelectedSlot);
        Assert.False(host.SelectAdjacentSlot(0));
        Assert.True(host.SetSelectedSlot(1));

        var startName = host.EmulationManager.Slots[0].Preset.Name;
        Assert.True(host.SelectAdjacentPreset(1));
        Assert.NotEqual(startName, host.EmulationManager.Slots[0].Preset.Name);
        Assert.True(host.SelectAdjacentPreset(-1));
        Assert.Equal(startName, host.EmulationManager.Slots[0].Preset.Name);
        Assert.False(host.SelectAdjacentPreset(0));
    }

    [Fact]
    public void ToggleMasking_SuspendsAndRestoresRulesOnlyWhenAvailable()
    {
        using var fixture = new HostFixture();
        using (var host = fixture.CreateHost())
        {
            Assert.False(host.ToggleMasking());
            host.Masking!.SetRules(new[] { new HidMaskingRule("game.exe") });
            Assert.False(host.IsMaskingSuspended);

            Assert.True(host.ToggleMasking());
            Assert.True(host.IsMaskingSuspended);
            Assert.Empty(fixture.Masking.Rules);

            Assert.True(host.ToggleMasking());
            Assert.False(host.IsMaskingSuspended);
            var rule = Assert.Single(fixture.Masking.Rules);
            Assert.Equal("game", rule.ProcessName);
            Assert.True(fixture.Masking.ApplyCount > 0);
        }

        using var noMaskingFixture = new HostFixture();
        using var noMasking = noMaskingFixture.CreateHost(includeMasking: false);
        Assert.False(noMasking.ToggleMasking());
    }

    [Fact]
    public void SettingsService_SavesValidatesAndAppliesLive()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var service = new SettingsService(fixture.Temp.File(SettingsStore.FileName));
        var events = new List<AppSettings>();
        service.Changed += (_, settings) => events.Add(settings);

        var invalid = new AppSettings();
        invalid.Performance.InputQueueCapacity = 2;
        invalid.Profiles.PollIntervalSeconds = 99;
        var rejected = service.Save(invalid, host);
        Assert.False(rejected.Success);
        Assert.Contains(rejected.Errors, error => error.Contains("Input queue capacity"));
        Assert.Contains(rejected.Errors, error => error.Contains("poll interval"));
        Assert.False(File.Exists(service.FilePath));
        Assert.Empty(events);

        var candidate = new AppSettings();
        candidate.Input.MouseMoveDeadZone = 4;
        candidate.Profiles.AutomaticSwitchingEnabled = false;
        candidate.Profiles.PollIntervalSeconds = 7;
        candidate.General.Theme = "Dark";
        candidate.Hotkeys.Bindings["ToggleEmulation"] = "ctrl+alt+f9";
        var saved = service.Save(candidate, host);
        Assert.True(saved.Success);
        Assert.False(saved.RestartRequired);
        Assert.Empty(saved.Errors);
        Assert.Single(events);

        Assert.Equal(4, host.MouseMoveDeadZone);
        Assert.False(host.AutomaticProfileSwitchingEnabled);
        Assert.Equal(7, host.GameProfilePollIntervalSeconds);
        Assert.Equal("Ctrl+Alt+F9", service.Current.Hotkeys.Bindings["ToggleEmulation"]);

        var reloaded = new SettingsService(service.FilePath);
        var loaded = reloaded.Load();
        Assert.Equal("Dark", loaded.General.Theme);
        Assert.Equal(7, loaded.Profiles.PollIntervalSeconds);
        Assert.Equal("Ctrl+Alt+F9", loaded.Hotkeys.Bindings["ToggleEmulation"]);

        var restart = new AppSettings();
        restart.Input.MouseMoveDeadZone = 4;
        restart.Profiles.AutomaticSwitchingEnabled = false;
        restart.Profiles.PollIntervalSeconds = 7;
        restart.General.Theme = "Light";
        restart.Hotkeys.Bindings["ToggleEmulation"] = "Ctrl+Alt+F9";
        restart.Performance.InputQueueCapacity = 64;
        var restarted = service.Save(restart, host);
        Assert.True(restarted.Success);
        Assert.True(restarted.RestartRequired);
        Assert.Contains("next time Bread starts", restarted.Message);
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void SettingsService_CreateHostOptionsPreservesPathsAndMapsPerformance()
    {
        using var fixture = new HostFixture();
        var settings = new AppSettings();
        settings.Performance.ProcessingMode = ProcessingMode.Synchronous;
        settings.Performance.InputQueueCapacity = 128;
        settings.Performance.MovementQueueCapacity = 32;
        settings.Performance.StuckKeyTimeoutSeconds = 4;
        settings.Profiles.PollIntervalSeconds = 9;

        var options = SettingsService.CreateHostOptions(fixture.Options, settings);

        Assert.Equal(ProcessingMode.Synchronous, options.SplitterOptions.Mode);
        Assert.Equal(128, options.SplitterOptions.InputQueueCapacity);
        Assert.Equal(32, options.SplitterOptions.MovementQueueCapacity);
        Assert.Equal(TimeSpan.FromSeconds(4), options.SplitterOptions.StuckKeyTimeout);
        Assert.Equal(TimeSpan.FromSeconds(9), options.GameProfilePollInterval);
        Assert.Equal(fixture.Options.PresetsFilePath, options.PresetsFilePath);
        Assert.Equal(fixture.Options.GameProfilesFilePath, options.GameProfilesFilePath);
        Assert.Equal(fixture.Options.MappingProfilesFilePath, options.MappingProfilesFilePath);
        Assert.Equal(fixture.Options.TrajectoriesFilePath, options.TrajectoriesFilePath);
        Assert.Equal(fixture.Options.MacrosFilePath, options.MacrosFilePath);
        Assert.Equal(fixture.Options.InitialSlotCount, options.InitialSlotCount);
    }
}

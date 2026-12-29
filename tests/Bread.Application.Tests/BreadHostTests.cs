namespace Bread.Application.Tests;

using System.Text;
using System.Xml.Serialization;
using Bread.Application.Logging;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Masking;
using Bread.Core.Preset;
using Bread.Core.Profiles;
using Bread.Core.Services;
using Bread.Core.Translation;
using Microsoft.Extensions.Logging;

public class BreadHostTests
{
    private static BreadHostOptions OptionsFor(
        HostFixture fixture,
        SplitterOptions? splitter = null,
        int initialSlots = 1,
        string defaultPreset = "default",
        TimeSpan? poll = null) => new()
        {
            PresetsFilePath = fixture.Temp.File("splitter_presets.xml"),
            GameProfilesFilePath = fixture.Temp.File("game_profiles.yaml"),
            MappingProfilesFilePath = fixture.Temp.File("mapping_profiles.json"),
            TrajectoriesFilePath = fixture.Temp.File("trajectories.json"),
            SplitterOptions = splitter ?? new SplitterOptions(),
            EmulationManagerOptions = new EmulationManagerOptions
            {
                SuggestInputDevicesForNewSlots = true,
                MinimumStartStopInterval = TimeSpan.Zero
            },
            InitialSlotCount = initialSlots,
            DefaultPresetName = defaultPreset,
            GameProfilePollInterval = poll ?? TimeSpan.FromSeconds(2)
        };

    private static Preset CreatePreset(string name, InputKey key = InputKey.S, XboxButton button = XboxButton.A)
    {
        var preset = new Preset { Name = name };
        preset.Buttons.Add(new PresetButton((uint)button, key));
        return preset;
    }

    private static void WritePresetsFile(string path, params Preset[] presets)
    {
        var manager = new PresetManager(path);
        foreach (var preset in presets)
        {
            manager.AddPreset(preset);
        }

        manager.Save();
    }

    private static string SerializePresetXml(Preset preset, string rootName)
    {
        var serializer = new XmlSerializer(typeof(Preset), new XmlRootAttribute(rootName));
        using var writer = new StringWriter();
        serializer.Serialize(writer, preset);
        return writer.ToString();
    }

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static ManualTimer[] ProfileTimers(HostFixture fixture) =>
        fixture.Time.Timers.Where(timer => timer.DueTime == TimeSpan.FromSeconds(2)).ToArray();

    [Fact]
    public void Constructor_ValidatesOptionsAndDependencies()
    {
        using var fixture = new HostFixture();
        var options = OptionsFor(fixture);

        Assert.Throws<ArgumentNullException>(() => new BreadHost(null!, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));
        Assert.Throws<ArgumentNullException>(() => new BreadHost(options, null!, fixture.Bus, fixture.CreateGamepad));
        Assert.Throws<ArgumentNullException>(() => new BreadHost(options, fixture.Monitor, null!, fixture.CreateGamepad));
        Assert.Throws<ArgumentNullException>(() => new BreadHost(options, fixture.Monitor, fixture.Bus));

        var tooManyInitial = new BreadHostOptions
        {
            PresetsFilePath = options.PresetsFilePath,
            GameProfilesFilePath = options.GameProfilesFilePath,
            InitialSlotCount = 5
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => new BreadHost(tooManyInitial, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        var zeroInitial = new BreadHostOptions
        {
            PresetsFilePath = options.PresetsFilePath,
            GameProfilesFilePath = options.GameProfilesFilePath,
            InitialSlotCount = 0
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => new BreadHost(zeroInitial, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        var invalidMax = new BreadHostOptions
        {
            PresetsFilePath = options.PresetsFilePath,
            GameProfilesFilePath = options.GameProfilesFilePath,
            EmulationManagerOptions = new EmulationManagerOptions { MaxSlotsCount = 5 }
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => new BreadHost(invalidMax, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        var blankPresets = new BreadHostOptions
        {
            PresetsFilePath = "  ",
            GameProfilesFilePath = options.GameProfilesFilePath
        };
        Assert.Throws<ArgumentException>(() => new BreadHost(blankPresets, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        var blankProfiles = new BreadHostOptions
        {
            PresetsFilePath = options.PresetsFilePath,
            GameProfilesFilePath = "  "
        };
        Assert.Throws<ArgumentException>(() => new BreadHost(blankProfiles, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        var blankMappingProfiles = new BreadHostOptions
        {
            PresetsFilePath = options.PresetsFilePath,
            GameProfilesFilePath = options.GameProfilesFilePath,
            MappingProfilesFilePath = "  "
        };
        Assert.Throws<ArgumentException>(() => new BreadHost(blankMappingProfiles, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        var blankTrajectories = new BreadHostOptions
        {
            PresetsFilePath = options.PresetsFilePath,
            GameProfilesFilePath = options.GameProfilesFilePath,
            MappingProfilesFilePath = options.MappingProfilesFilePath,
            TrajectoriesFilePath = "  "
        };
        Assert.Throws<ArgumentException>(() => new BreadHost(blankTrajectories, fixture.Monitor, fixture.Bus, fixture.CreateGamepad));

        // Nothing was created or started by the failed constructions.
        Assert.Empty(fixture.Gamepads);
        Assert.False(fixture.Monitor.IsRunning);
        Assert.Equal(0, fixture.Monitor.DisposeCount);
    }

    [Fact]
    public void Constructor_LoadsPresetsProfilesAndCreatesSlots()
    {
        using var fixture = new HostFixture();
        WritePresetsFile(OptionsFor(fixture).PresetsFilePath, CreatePreset("shooter"));
        File.WriteAllText(
            OptionsFor(fixture).GameProfilesFilePath,
            GameProfileStore.ToYaml(new[]
            {
                new GameProfile { Name = "Shooter Game", PresetName = "shooter", Processes = { "shootergame.exe" } }
            }));

        using var host = fixture.CreateHost(OptionsFor(fixture, initialSlots: 2, defaultPreset: "shooter"));

        Assert.Null(host.GetDiagnostics().RawInput);
        Assert.Null(host.LastError);
        Assert.Contains(host.Presets, p => p.Name == "default");
        Assert.Contains(host.Presets, p => p.Name == "shooter");

        var shooter = Assert.Single(host.Presets, p => p.Name == "shooter");
        Assert.Equal(2, host.EmulationManager.Slots.Count);
        Assert.All(host.EmulationManager.Slots, slot =>
        {
            Assert.Same(shooter, slot.Preset);
            Assert.Equal(SlotInvalidationReason.None, slot.InvalidateReason);
            Assert.Equal((uint)0, slot.Keyboard.DeviceID);
            Assert.Equal((uint)0, slot.Mouse.DeviceID);
        });

        var profile = Assert.Single(host.GameProfiles.Profiles);
        Assert.Equal("Shooter Game", profile.Name);
        Assert.Null(host.ActiveGameProfile);
        Assert.False(host.IsInputRunning);
        Assert.False(host.IsEmulationStarted);
        Assert.Equal(0, fixture.Monitor.StartCount);
        Assert.Equal(2, fixture.Gamepads.Count);
    }

    [Fact]
    public void CorruptPresetsFile_SetsErrorInvalidatesSlotsAndCanRecover()
    {
        using var fixture = new HostFixture();
        var options = OptionsFor(fixture);
        File.WriteAllText(options.PresetsFilePath, "<preset_data><preset name='broken'", Encoding.Unicode);

        var presetFailed = 0;
        PresetLoadFailedEventArgs? failureArgs = null;
        using var host = fixture.CreateHost(options);
        host.PresetLoadFailed += (_, args) =>
        {
            presetFailed++;
            failureArgs = args;
        };

        Assert.NotNull(host.PresetManager.LastLoadError);
        Assert.NotNull(host.LastPresetError);
        Assert.Contains("presets file", host.LastPresetError, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(host.PresetManager.BackupFilePath));
        Assert.Equal(Preset.Default.Name, Assert.Single(host.Presets).Name);

        var slot = Assert.Single(host.EmulationManager.Slots);
        Assert.Equal(SlotInvalidationReason.Presets_Parse_Failed, slot.InvalidateReason);
        Assert.True(slot.IsInvalidated);

        // A failed reload raises the forwarded event and invalidates again.
        Assert.False(host.ReloadPresets());
        Assert.Equal(1, presetFailed);
        Assert.NotNull(failureArgs);
        Assert.False(host.StartEmulationSafe());

        // Fix the file through the host and reload.
        var custom = CreatePreset("recovered");
        host.PresetManager.AddPreset(custom);
        host.SavePresets();
        Assert.True(host.ReloadPresets());
        Assert.Null(host.LastPresetError);
        Assert.Equal(1, presetFailed);

        // The previously invalidated slot keeps its reason until it is reset.
        Assert.Equal(SlotInvalidationReason.Presets_Parse_Failed, slot.InvalidateReason);
        Assert.True(host.ResetSlot(1));
        var resetSlot = Assert.Single(host.EmulationManager.Slots);
        Assert.NotSame(slot, resetSlot);
        Assert.Equal(SlotInvalidationReason.None, resetSlot.InvalidateReason);
        Assert.Equal(Preset.Default.Name, resetSlot.Preset.Name);

        // PresetsChanged was raised by the successful reload.
        Assert.Contains(host.Presets, p => p.Name == "recovered");
    }

    [Fact]
    public void Start_RunsCaptureAutoAssignsDevicesAndIsIdempotent()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var slot = Assert.Single(host.EmulationManager.Slots);
        Assert.Equal((uint)0, slot.Keyboard.DeviceID);
        Assert.Equal((uint)0, slot.Mouse.DeviceID);

        var keyboard = TestDevices.CreateKeyboard(1);
        var mouse = TestDevices.CreateMouse(11);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        fixture.Monitor.MiceList.Add(mouse);
        fixture.Monitor.RaiseDeviceChanged(keyboard, isRemoved: false);
        fixture.Monitor.RaiseDeviceChanged(mouse, isRemoved: false);

        var changed = new List<string?>();
        host.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var stateChanges = 0;
        host.StateChanged += (_, _) => stateChanges++;

        host.Start();

        Assert.True(host.IsInputRunning);
        Assert.True(fixture.Monitor.IsRunning);
        Assert.Equal(1, fixture.Monitor.StartCount);
        Assert.True(slot.Keyboard.Match(keyboard));
        Assert.True(slot.Mouse.Match(mouse));
        Assert.Contains(nameof(BreadHost.IsInputRunning), changed);
        Assert.True(stateChanges >= 1);
        var timer = Assert.Single(ProfileTimers(fixture));
        Assert.Equal(TimeSpan.FromSeconds(2), timer.Period);

        host.Start();
        Assert.Equal(1, fixture.Monitor.StartCount);
        Assert.Single(ProfileTimers(fixture));

        host.Stop();
        Assert.False(host.IsInputRunning);
        Assert.Equal(1, fixture.Monitor.StopCount);
        Assert.True(timer.Disposed);

        host.Start();
        Assert.Equal(2, fixture.Monitor.StartCount);
        Assert.Equal(2, ProfileTimers(fixture).Length);
        host.Stop();
        Assert.Equal(2, fixture.Monitor.StopCount);
    }

    [Fact]
    public void Start_WhenMonitorFails_PropagatesAndLeavesHostStopped()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        fixture.Monitor.ThrowOnStart = true;

        Assert.Throws<InvalidOperationException>(() => host.Start());

        Assert.False(host.IsInputRunning);
        Assert.False(fixture.Monitor.IsRunning);
        Assert.Empty(ProfileTimers(fixture));
    }

    [Fact]
    public void StartEmulation_StartsCapturePlugsControllersAndStopUnplugs()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var slot = Assert.Single(host.EmulationManager.Slots);
        var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

        Assert.True(slot.Keyboard.Match(TestDevices.CreateKeyboard(1)));
        Assert.True(slot.Mouse.Match(TestDevices.CreateMouse(11)));

        var changed = new List<string?>();
        host.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var startedEvents = 0;
        var stoppedEvents = 0;
        host.EmulationManager.EmulationStarted += (_, _) => startedEvents++;
        host.EmulationManager.EmulationStopped += (_, _) => stoppedEvents++;

        host.StartEmulation();

        Assert.True(host.IsEmulationStarted);
        Assert.True(host.IsInputRunning);
        Assert.Equal(1, fixture.Monitor.StartCount);
        Assert.Equal(1, gamepad.PlugInCount);
        Assert.True(gamepad.Exists);
        Assert.True(gamepad.IsOwned);
        Assert.Equal(1, startedEvents);
        Assert.Contains(nameof(BreadHost.IsEmulationStarted), changed);
        Assert.Contains(nameof(BreadHost.IsInputRunning), changed);

        var diagnostics = host.GetDiagnostics();
        Assert.True(diagnostics.InputRunning);
        Assert.True(diagnostics.EmulationStarted);
        Assert.Equal(1, diagnostics.SlotCount);
        Assert.Null(diagnostics.ActiveGameProfile);
        Assert.Null(diagnostics.RawInput);
        Assert.True(diagnostics.Pipeline.IsAsyncPipeline);

        Assert.Throws<EmulationException>(() => host.StartEmulation());

        host.StopEmulation();
        Assert.False(host.IsEmulationStarted);
        Assert.Equal(1, stoppedEvents);
        Assert.Equal(1, gamepad.UnplugCount);
        Assert.False(gamepad.IsOwned);
        Assert.True(host.IsInputRunning);

        host.Stop();
        Assert.False(host.IsInputRunning);
        Assert.True(host.GetDiagnostics().Pipeline.IsAsyncPipeline);
    }

    [Fact]
    public void StartEmulation_WithoutSelectedDevices_InvalidatesSlotAndThrows()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var slot = Assert.Single(host.EmulationManager.Slots);
        var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

        var exception = Assert.Throws<SlotInvalidatedException>(() => host.StartEmulation());

        Assert.Contains("Slot #1", exception.Message);
        Assert.False(host.IsEmulationStarted);
        Assert.Equal(SlotInvalidationReason.No_Input_Device_Selected, slot.InvalidateReason);
        Assert.Equal(0, gamepad.PlugInCount);
        Assert.Equal(1, fixture.Monitor.StartCount);
        Assert.True(host.IsInputRunning);
    }

    [Fact]
    public void AddAndRemoveSlots_RespectLimitsPresetsAndLockState()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var custom = CreatePreset("custom");
        host.PresetManager.AddPreset(custom);

        Assert.True(host.SelectPresetForSlot(1, custom));
        Assert.Same(custom, host.EmulationManager.Slots[0].Preset);
        Assert.False(host.SelectPresetForSlot(99, custom));

        Assert.True(host.AddSlot());
        Assert.Equal(2, host.EmulationManager.Slots.Count);
        var second = host.EmulationManager.Slots[1];
        Assert.Equal(2u, second.SlotNumber);
        Assert.Equal(2u, second.Gamepad.UserIndex);
        Assert.Same(custom, second.Preset);

        // Devices are suggested for new slots from the connected, unassigned devices.
        Assert.True(host.AddSlot());
        Assert.True(host.AddSlot());
        Assert.Equal(4, host.EmulationManager.Slots.Count);
        Assert.False(host.AddSlot());
        Assert.Equal(4, fixture.Gamepads.Count);
        Assert.Equal(new uint[] { 1, 2, 3, 4 }, fixture.Gamepads.Select(g => g.UserIndex).ToArray());

        // The preferred preset follows the last slot selection for slots added later.
        var other = CreatePreset("other", InputKey.D, XboxButton.B);
        host.PresetManager.AddPreset(other);
        Assert.True(host.SelectPresetForSlot(2, other));
        Assert.True(host.RemoveSlot());
        Assert.True(host.AddSlot());
        Assert.Same(other, host.EmulationManager.Slots[^1].Preset);
        Assert.Equal(new uint[] { 1, 2, 3, 4 }, host.EmulationManager.Slots.Select(s => s.SlotNumber).ToArray());

        Assert.True(host.SelectPresetForAllSlots(custom));
        Assert.All(host.EmulationManager.Slots, slot => Assert.Same(custom, slot.Preset));

        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(2));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(12));
        fixture.Monitor.RaiseDeviceChanged(TestDevices.CreateKeyboard(2), isRemoved: false);
        Assert.True(host.SelectDevicesForSlot(2, TestDevices.CreateKeyboard(2), TestDevices.CreateMouse(12)));
        Assert.False(host.SelectDevicesForSlot(99, TestDevices.CreateKeyboard(2), TestDevices.CreateMouse(12)));
        Assert.Equal((uint)2, host.EmulationManager.Slots[1].Keyboard.DeviceID);

        for (uint number = 1; number <= 4; number++)
        {
            Assert.True(host.SelectDevicesForSlot(number, TestDevices.CreateKeyboard(number), TestDevices.CreateMouse(10 + number)));
        }

        host.StartEmulation();
        Assert.Throws<InvalidOperationException>(() => host.AddSlot());
        Assert.Throws<InvalidOperationException>(() => host.RemoveSlot());
        Assert.Throws<InvalidOperationException>(() =>
            host.SelectDevicesForSlot(1, TestDevices.CreateKeyboard(1), TestDevices.CreateMouse(11)));
        Assert.Throws<InvalidOperationException>(() => host.ResetSlot(1));

        // Preset changes stay allowed while emulating.
        Assert.True(host.SelectPresetForSlot(1, other));
        Assert.Same(other, host.EmulationManager.Slots[0].Preset);

        host.StopEmulation();
        Assert.True(host.ResetSlot(1));
        Assert.Same(other, host.EmulationManager.Slots[0].Preset);
        Assert.False(host.ResetSlot(99));

        while (host.EmulationManager.Slots.Count > 1)
        {
            Assert.True(host.RemoveSlot());
        }

        Assert.False(host.RemoveSlot());
        Assert.Single(host.EmulationManager.Slots);
    }

    [Fact]
    public void GameProfiles_MatchRunningProcessesAndRestoreBasePresets()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var basePreset = CreatePreset("base");
        var profileAPreset = CreatePreset("profile-a");
        var profileBPreset = CreatePreset("profile-b");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(profileAPreset);
        host.PresetManager.AddPreset(profileBPreset);
        host.SelectPresetForAllSlots(basePreset);

        var disabled = new GameProfile { Name = "Disabled", PresetName = "profile-b", Enabled = false, Processes = { "game" } };
        var firstMatch = new GameProfile { Name = "Profile A", PresetName = "profile-a", Processes = { "Game.exe", "other" } };
        var secondMatch = new GameProfile { Name = "Profile B", PresetName = "profile-b", Processes = { "game" } };
        host.GameProfiles.Profiles.Add(disabled);
        host.GameProfiles.Profiles.Add(firstMatch);
        host.GameProfiles.Profiles.Add(secondMatch);

        var activeChanges = 0;
        host.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BreadHost.ActiveGameProfile))
            {
                activeChanges++;
            }
        };

        fixture.Processes.ProcessNames.Add("GAME");
        host.RefreshActiveGameProfile();

        Assert.Same(firstMatch, host.ActiveGameProfile);
        Assert.Equal("Profile A", host.GetDiagnostics().ActiveGameProfile);
        Assert.Equal(1, activeChanges);
        Assert.Same(profileAPreset, host.EmulationManager.Slots[0].Preset);
        Assert.Null(host.LastProfileError);

        // Same profile still running: nothing changes even if another configured process appears.
        fixture.Processes.ProcessNames.Add("other.exe");
        host.RefreshActiveGameProfile();
        Assert.Same(firstMatch, host.ActiveGameProfile);
        Assert.Equal(1, activeChanges);

        // Selecting a base preset while a profile overrides it only changes the fallback.
        var baseTwo = CreatePreset("base-two");
        host.PresetManager.AddPreset(baseTwo);
        Assert.True(host.SelectPresetForSlot(1, baseTwo));
        Assert.Same(profileAPreset, host.EmulationManager.Slots[0].Preset);

        // Ending the game restores the base preset.
        fixture.Processes.ProcessNames.Clear();
        fixture.Processes.ProcessNames.Add("explorer");
        host.RefreshActiveGameProfile();
        Assert.Null(host.ActiveGameProfile);
        Assert.Same(baseTwo, host.EmulationManager.Slots[0].Preset);
        Assert.Equal(2, activeChanges);

        // A profile without preset only marks itself active.
        var marker = new GameProfile { Name = "Marker", Processes = { "explorer.exe" } };
        host.GameProfiles.Profiles.Add(marker);
        host.RefreshActiveGameProfile();
        Assert.Same(marker, host.ActiveGameProfile);
        Assert.Same(baseTwo, host.EmulationManager.Slots[0].Preset);
    }

    [Fact]
    public void ApplyGameProfile_LoadsPresetFilesRelativeToProfilesFile()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var basePreset = CreatePreset("base");
        host.PresetManager.AddPreset(basePreset);
        host.SelectPresetForAllSlots(basePreset);

        var jsonPreset = CreatePreset("json-profile", InputKey.J, XboxButton.X);
        File.WriteAllText(fixture.Temp.File("json_profile.json"), PresetJsonSerializer.ToJson(jsonPreset), Encoding.UTF8);

        var xmlPreset = CreatePreset("xml-profile", InputKey.K, XboxButton.Y);
        File.WriteAllText(fixture.Temp.File("xml_profile.xml"), SerializePresetXml(xmlPreset, "preset"), Encoding.UTF8);

        var jsonProfile = new GameProfile { Name = "JSON", PresetFile = "json_profile.json" };
        host.ApplyGameProfile(jsonProfile);
        Assert.Same(jsonProfile, host.ActiveGameProfile);
        Assert.Equal("json-profile", host.EmulationManager.Slots[0].Preset.Name);
        Assert.Equal(InputKey.J, host.EmulationManager.Slots[0].Preset.Buttons[0].Key);
        Assert.Equal((uint)XboxButton.X, host.EmulationManager.Slots[0].Preset.Buttons[0].Button);

        var xmlProfile = new GameProfile { Name = "XML", PresetFile = "xml_profile.xml" };
        host.ApplyGameProfile(xmlProfile);
        Assert.Same(xmlProfile, host.ActiveGameProfile);
        Assert.Equal("xml-profile", host.EmulationManager.Slots[0].Preset.Name);
        Assert.Equal(InputKey.K, host.EmulationManager.Slots[0].Preset.Buttons[0].Key);

        host.ApplyGameProfile(null);
        Assert.Null(host.ActiveGameProfile);
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
    }

    [Fact]
    public void ApplyGameProfile_WithUnresolvablePreset_KeepsPreviousStateAndReportsError()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var basePreset = CreatePreset("base");
        var validPreset = CreatePreset("valid");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(validPreset);
        host.SelectPresetForAllSlots(basePreset);

        var valid = new GameProfile { Name = "Valid", PresetName = "valid" };
        host.ApplyGameProfile(valid);
        Assert.Same(valid, host.ActiveGameProfile);
        Assert.Same(validPreset, host.EmulationManager.Slots[0].Preset);

        var unknownPreset = new GameProfile { Name = "Missing preset", PresetName = "does-not-exist" };
        host.ApplyGameProfile(unknownPreset);
        Assert.Same(valid, host.ActiveGameProfile);
        Assert.Same(validPreset, host.EmulationManager.Slots[0].Preset);
        Assert.NotNull(host.LastProfileError);
        Assert.Contains("does-not-exist", host.LastProfileError);
        Assert.Equal(host.LastProfileError, host.LastError);

        var missingFile = new GameProfile { Name = "Missing file", PresetFile = "nope.json" };
        host.ApplyGameProfile(missingFile);
        Assert.Same(valid, host.ActiveGameProfile);
        Assert.Contains("nope.json", host.LastProfileError);

        host.ApplyGameProfile(null);
        Assert.Null(host.ActiveGameProfile);
        Assert.Null(host.LastProfileError);
        Assert.Null(host.LastError);
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
    }

    [Fact]
    public void ReloadProfiles_LoadsYamlOrJsonSavesAndHandlesMalformedFiles()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost(OptionsFor(fixture));
        var profilesChanged = 0;
        host.ProfilesChanged += (_, _) => profilesChanged++;

        var yaml = new[]
        {
            new GameProfile { Name = "Game One", PresetName = "default", Processes = { "game-one", "game-one.exe" }, Enabled = true },
            new GameProfile { Name = "Game Two", PresetFile = "two.json", Processes = { "game-two" }, Enabled = false }
        };
        File.WriteAllText(OptionsFor(fixture).GameProfilesFilePath, GameProfileStore.ToYaml(yaml), Encoding.UTF8);

        host.ReloadProfiles();
        Assert.Equal(1, profilesChanged);
        Assert.Equal(2, host.GameProfiles.Profiles.Count);
        Assert.Equal("Game One", host.GameProfiles.Profiles[0].Name);
        Assert.Equal(new[] { "game-one", "game-one.exe" }, host.GameProfiles.Profiles[0].Processes);
        Assert.Equal("two.json", host.GameProfiles.Profiles[1].PresetFile);
        Assert.False(host.GameProfiles.Profiles[1].Enabled);
        Assert.Null(host.LastProfileError);

        // Malformed content keeps the previously loaded profiles and reports the error.
        File.WriteAllText(OptionsFor(fixture).GameProfilesFilePath, "not: [valid yaml", Encoding.UTF8);
        host.ReloadProfiles();
        Assert.Equal(2, profilesChanged);
        Assert.Equal(2, host.GameProfiles.Profiles.Count);
        Assert.NotNull(host.LastProfileError);
        Assert.Contains("could not be read", host.LastProfileError, StringComparison.OrdinalIgnoreCase);

        // Edits are persisted in the configured format (YAML here) and clear the error.
        host.GameProfiles.Profiles.Add(new GameProfile { Name = "Game Three", PresetName = "default", Processes = { "game-three" } });
        host.SaveProfiles();
        var saved = File.ReadAllText(OptionsFor(fixture).GameProfilesFilePath);
        Assert.Contains("name: \"Game Three\"", saved);
        Assert.Contains("preset: \"default\"", saved);
        Assert.Contains("- \"game-three\"", saved);

        host.ReloadProfiles();
        Assert.Null(host.LastProfileError);
        Assert.Equal(3, host.GameProfiles.Profiles.Count);

        // JSON format is selected by file extension.
        using var jsonFixture = new HostFixture();
        var jsonOptions = OptionsFor(jsonFixture);
        jsonOptions = new BreadHostOptions
        {
            PresetsFilePath = jsonOptions.PresetsFilePath,
            GameProfilesFilePath = jsonFixture.Temp.File("game_profiles.json"),
            MappingProfilesFilePath = jsonOptions.MappingProfilesFilePath,
            TrajectoriesFilePath = jsonOptions.TrajectoriesFilePath,
            GameProfilePollInterval = TimeSpan.Zero
        };
        new GameProfileStore(new[] { new GameProfile { Name = "Json Game", PresetName = "default", Processes = { "jsongame" } } })
            .Save(jsonOptions.GameProfilesFilePath);
        using var jsonHost = jsonFixture.CreateHost(jsonOptions);
        Assert.Equal("Json Game", Assert.Single(jsonHost.GameProfiles.Profiles).Name);
    }

    [Fact]
    public void GameProfileTimer_PollsProcessesAndStopsOnStopAndDispose()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var profilePreset = CreatePreset("timer-preset");
        host.PresetManager.AddPreset(profilePreset);
        var profile = new GameProfile { Name = "Timer", PresetName = "timer-preset", Processes = { "target-game.exe" } };
        host.GameProfiles.Profiles.Add(profile);

        host.Start();
        var timer = Assert.Single(ProfileTimers(fixture));
        Assert.Null(host.ActiveGameProfile);

        fixture.Processes.ProcessNames.Add("Target-Game");
        fixture.Time.FireAll();

        Assert.Same(profile, host.ActiveGameProfile);
        Assert.Same(profilePreset, host.EmulationManager.Slots[0].Preset);

        host.Stop();
        Assert.True(timer.Disposed);

        fixture.Processes.ProcessNames.Clear();
        fixture.Time.FireAll();
        Assert.Same(profile, host.ActiveGameProfile);

        host.Start();
        Assert.Equal(2, ProfileTimers(fixture).Length);
        fixture.Time.FireAll();
        Assert.Null(host.ActiveGameProfile);
        Assert.Equal(Preset.Default.Name, host.EmulationManager.Slots[0].Preset.Name);

        host.Dispose();
        Assert.True(ProfileTimers(fixture)[^1].Disposed);
    }

    [Fact]
    public void PollingDisabled_CreatesNoTimer()
    {
        using var fixture = new HostFixture();
        var options = OptionsFor(fixture, poll: TimeSpan.Zero);
        using var host = fixture.CreateHost(options);

        host.Start();
        Assert.Empty(ProfileTimers(fixture));
        Assert.True(host.IsInputRunning);
    }

    [Fact]
    public void MaskingService_IsExposedAndRuleChangesRaiseStateChanged()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var stateChanges = 0;
        host.StateChanged += (_, _) => stateChanges++;

        Assert.Same(fixture.Masking, host.Masking);
        var before = host.GetDiagnostics();
        Assert.True(before.MaskingAvailable);
        Assert.Equal(@"C:\fake\hidshim.exe", before.MaskingProxyPath);
        Assert.Equal(0, before.MaskingRuleCount);

        host.Masking!.SetRules(new[] { new HidMaskingRule("game.exe", HideMice: false) });
        Assert.True(stateChanges >= 1);
        var after = host.GetDiagnostics();
        Assert.Equal(1, after.MaskingRuleCount);

        host.Masking.Clear();
        Assert.Equal(0, host.GetDiagnostics().MaskingRuleCount);

        using var fixtureWithoutMasking = new HostFixture();
        using var hostWithoutMasking = fixtureWithoutMasking.CreateHost(includeMasking: false);
        Assert.Null(hostWithoutMasking.Masking);
        var diagnostics = hostWithoutMasking.GetDiagnostics();
        Assert.False(diagnostics.MaskingAvailable);
        Assert.Null(diagnostics.MaskingProxyPath);
        Assert.Equal(0, diagnostics.MaskingRuleCount);
        hostWithoutMasking.Dispose();
        Assert.False(fixtureWithoutMasking.Masking.Disposed);
    }

    [Fact]
    public void OutputTestPattern_RequiresRunningEmulationAndDrivesTheVirtualGamepad()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);

        Assert.Throws<InvalidOperationException>(() => host.ApplyOutputTestPattern(1, 1));
        Assert.Throws<InvalidOperationException>(() => host.ResetOutputTest(1));

        host.StartEmulation();

        host.ApplyOutputTestPattern(1, 1);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftThumb));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Left), gamepad.GetDpadState());

        host.ApplyOutputTestPattern(1, 2);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.RightBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.RightThumb));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((int)(XboxDpadDirection.Down | XboxDpadDirection.Right), gamepad.GetDpadState());

        host.ApplyOutputTestPattern(1, 3);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Start));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Guide));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Right));

        host.ResetOutputTest(1);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.Start));
        Assert.Equal(0, gamepad.GetDpadState());
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.X));

        var unknownSlot = Assert.Throws<ArgumentException>(() => host.ApplyOutputTestPattern(9, 1));
        Assert.Contains("Slot #9", unknownSlot.Message);
        Assert.Throws<ArgumentException>(() => host.ResetOutputTest(9));
    }

    [Fact]
    public void Diagnostics_ReportTranslatedInputPipeline()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var options = OptionsFor(fixture, splitter: new SplitterOptions { Mode = ProcessingMode.Synchronous });
        using var host = fixture.CreateHost(options);
        var preset = CreatePreset("diagnostics", InputKey.S, XboxButton.A);
        host.PresetManager.AddPreset(preset);
        host.SelectPresetForAllSlots(preset);
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
        var keyboard = fixture.Monitor.KeyboardsList[0];

        fixture.Monitor.RaiseInput(keyboard, InputKey.S, isDown: true);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

        var diagnostics = host.GetDiagnostics();
        Assert.False(diagnostics.Pipeline.IsAsyncPipeline);
        Assert.Equal(1, diagnostics.Pipeline.ProcessedEvents);
        Assert.Equal(0, diagnostics.Pipeline.DroppedEvents);
        Assert.Equal(1, diagnostics.Pipeline.TrackedPressedKeys);

        fixture.Monitor.RaiseInput(keyboard, InputKey.S, isDown: false);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Equal(2, host.GetDiagnostics().Pipeline.ProcessedEvents);
    }

    [Fact]
    public void EmergencyStopGesture_StopsEmulationButKeepsCaptureRunning()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
        host.StartEmulation();
        Assert.True(host.IsEmulationStarted);

        var keyboard = fixture.Monitor.KeyboardsList[0];
        fixture.Monitor.KeyDownProvider = (device, key) =>
            ReferenceEquals(device, keyboard)
            && key is InputKey.LeftControl or InputKey.LeftAlt or InputKey.Delete;

        var stopped = 0;
        host.EmulationManager.EmulationStopped += (_, _) => stopped++;
        fixture.Monitor.RaiseInput(keyboard, InputKey.Delete, isDown: true);

        Assert.False(host.IsEmulationStarted);
        Assert.True(host.IsInputRunning);
        Assert.Equal(1, stopped);
        Assert.Equal(1, gamepad.UnplugCount);
        Assert.False(gamepad.IsOwned);

        // A later gesture while nothing is running is harmless.
        fixture.Monitor.RaiseInput(keyboard, InputKey.Delete, isDown: true);
        Assert.Equal(1, stopped);
    }

    [Fact]
    public void Dispose_StopsEmulationDisposesDependenciesAndIsIdempotent()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(host.EmulationManager.Slots[0].Gamepad);
        host.StartEmulation();
        var timer = Assert.Single(ProfileTimers(fixture));
        Assert.True(host.IsEmulationStarted);

        host.Dispose();
        host.Dispose();

        Assert.False(host.IsEmulationStarted);
        Assert.False(host.IsInputRunning);
        Assert.Equal(1, gamepad.UnplugCount);
        Assert.True(timer.Disposed);
        Assert.Equal(1, fixture.Monitor.DisposeCount);
        Assert.True(fixture.Bus.Disposed);
        Assert.True(fixture.Masking.Disposed);
        Assert.Empty(host.EmulationManager.Slots);

        Assert.Throws<ObjectDisposedException>(() => host.Start());
        Assert.Throws<ObjectDisposedException>(() => host.Stop());
        Assert.Throws<ObjectDisposedException>(() => host.StartEmulation());
        Assert.Throws<ObjectDisposedException>(() => host.StopEmulation());
        Assert.Throws<ObjectDisposedException>(() => host.AddSlot());
        Assert.Throws<ObjectDisposedException>(() => host.RemoveSlot());
        Assert.Throws<ObjectDisposedException>(() => host.SelectPresetForSlot(1, Preset.Default));
        Assert.Throws<ObjectDisposedException>(() => host.SelectPresetForAllSlots(Preset.Default));
        Assert.Throws<ObjectDisposedException>(() => host.SelectDevicesForSlot(1, Keyboard.None, Mouse.None));
        Assert.Throws<ObjectDisposedException>(() => host.ResetSlot(1));
        Assert.Throws<ObjectDisposedException>(() => host.ReloadPresets());
        Assert.Throws<ObjectDisposedException>(() => host.SavePresets());
        Assert.Throws<ObjectDisposedException>(() => host.ReloadProfiles());
        Assert.Throws<ObjectDisposedException>(() => host.SaveProfiles());
        Assert.Throws<ObjectDisposedException>(() => host.ApplyGameProfile(null));
        Assert.Throws<ObjectDisposedException>(() => host.ApplyOutputTestPattern(1, 1));
        Assert.Throws<ObjectDisposedException>(() => host.ResetOutputTest(1));
    }

    [Fact]
    public void Host_LogsFailuresThroughProvidedLoggerFactory()
    {
        using var fixture = new HostFixture();
        var hub = new LogHub();
        using var host = fixture.CreateHost(OptionsFor(fixture), loggerFactory: hub);
        host.GameProfiles.Profiles.Add(new GameProfile { Name = "Broken", PresetName = "missing-preset" });

        host.ApplyGameProfile(host.GameProfiles.Profiles[0]);
        host.Start();

        var entries = hub.Snapshot();
        Assert.Contains(entries, e => e.Level == LogLevel.Warning && e.Message.Contains("could not be resolved", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(entries, e => e.ShortCategory == "BreadHost");
    }

    [Fact]
    public void VirtualControllerDriver_ExposesStateAndInstallAndRefresh()
    {
        using var fixture = new HostFixture();
        fixture.Bus.DriverInstalled = false;
        using var host = fixture.CreateHost();

        Assert.False(host.IsVirtualControllerDriverInstalled);

        host.InstallVirtualControllerDriver();
        host.RefreshVirtualControllerDriverState();

        Assert.Equal(1, fixture.Bus.InstallDriverCount);
        Assert.Equal(1, fixture.Bus.RefreshDriverStateCount);
        Assert.True(host.IsVirtualControllerDriverInstalled);
    }
}

internal static class BreadHostTestExtensions
{
    public static bool StartEmulationSafe(this BreadHost host)
    {
        try
        {
            host.StartEmulation();
            return true;
        }
        catch (SlotInvalidatedException)
        {
            return false;
        }
    }
}

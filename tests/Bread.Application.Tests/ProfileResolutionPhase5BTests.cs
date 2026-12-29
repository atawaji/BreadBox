namespace Bread.Application.Tests;

using System.Text;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Bread.Core.Profiles;

public class ProfileResolutionPhase5BTests
{
    private static Preset CreatePreset(string name, InputKey key = InputKey.S, XboxButton button = XboxButton.A)
    {
        var preset = new Preset { Name = name };
        preset.Buttons.Add(new PresetButton((uint)button, key));
        return preset;
    }

    private static BreadHostOptions TwoSlotOptions(HostFixture fixture) => new()
    {
        PresetsFilePath = fixture.Options.PresetsFilePath,
        GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
        MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
        GameProfilePollInterval = TimeSpan.Zero,
        InitialSlotCount = 2,
        DefaultPresetName = fixture.Options.DefaultPresetName,
        EmulationManagerOptions = new EmulationManagerOptions
        {
            SuggestInputDevicesForNewSlots = true,
            MinimumStartStopInterval = TimeSpan.Zero
        }
    };

    [Fact]
    public void Refresh_SelectsHighestPriorityAndFallsBackWhenHigherProfileExits()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var basePreset = CreatePreset("base");
        var lowPreset = CreatePreset("low");
        var highPreset = CreatePreset("high");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(lowPreset);
        host.PresetManager.AddPreset(highPreset);
        host.SelectPresetForAllSlots(basePreset);

        var low = new GameProfile { Name = "Low", Priority = 1, PresetName = "low", Processes = { "game" } };
        var high = new GameProfile { Name = "High", Priority = 10, PresetName = "high", Processes = { "game" } };
        host.GameProfiles.Profiles.Add(low);
        host.GameProfiles.Profiles.Add(high);

        fixture.Processes.ProcessNames.Add("game.exe");
        host.RefreshActiveGameProfile();

        Assert.Same(high, host.ActiveGameProfile);
        Assert.Same(highPreset, host.EmulationManager.Slots[0].Preset);

        // The low-priority profile's process still runs, but the higher priority one is gone.
        high.Processes.Clear();
        high.Processes.Add("other-game");
        fixture.Processes.ProcessNames.Clear();
        fixture.Processes.ProcessNames.Add("game");
        host.RefreshActiveGameProfile();

        Assert.Same(low, host.ActiveGameProfile);
        Assert.Same(lowPreset, host.EmulationManager.Slots[0].Preset);

        fixture.Processes.ProcessNames.Clear();
        host.RefreshActiveGameProfile();

        Assert.Null(host.ActiveGameProfile);
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
        Assert.Null(host.LastProfileError);
    }

    [Fact]
    public void Refresh_AppliesPerSlotProfilesAndRestoresEachSlotsBasePreset()
    {
        using var fixture = new HostFixture();
        var options = TwoSlotOptions(fixture);
        using var host = fixture.CreateHost(options);
        var basePreset = CreatePreset("base");
        var slotOnePreset = CreatePreset("slot-one");
        var slotTwoPreset = CreatePreset("slot-two");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(slotOnePreset);
        host.PresetManager.AddPreset(slotTwoPreset);
        host.SelectPresetForAllSlots(basePreset);

        var slotOne = new GameProfile
        {
            Name = "Slot One Game",
            PresetName = "slot-one",
            Processes = { "game" },
            SlotNumbers = { 1 }
        };
        var slotTwo = new GameProfile
        {
            Name = "Slot Two Game",
            PresetName = "slot-two",
            Processes = { "game" },
            SlotNumbers = { 2 }
        };
        host.GameProfiles.Profiles.Add(slotOne);
        host.GameProfiles.Profiles.Add(slotTwo);

        fixture.Processes.ProcessNames.Add("game");
        host.RefreshActiveGameProfile();

        Assert.Equal(2, host.EmulationManager.Slots.Count);
        Assert.Same(slotOnePreset, host.EmulationManager.Slots[0].Preset);
        Assert.Same(slotTwoPreset, host.EmulationManager.Slots[1].Preset);
        Assert.Same(slotOne, host.GetActiveGameProfileForSlot(1));
        Assert.Same(slotTwo, host.GetActiveGameProfileForSlot(2));

        // Only the slot-2 profile stops matching.
        slotTwo.Processes.Clear();
        slotTwo.Processes.Add("other");
        host.RefreshActiveGameProfile();

        Assert.Same(slotOnePreset, host.EmulationManager.Slots[0].Preset);
        Assert.Same(basePreset, host.EmulationManager.Slots[1].Preset);
        Assert.Same(slotOne, host.GetActiveGameProfileForSlot(1));
        Assert.Null(host.GetActiveGameProfileForSlot(2));

        // Selecting a base preset for a slot under an override only changes the fallback.
        Assert.True(host.SelectPresetForSlot(1, basePreset));
        Assert.Same(slotOnePreset, host.EmulationManager.Slots[0].Preset);

        fixture.Processes.ProcessNames.Clear();
        host.RefreshActiveGameProfile();
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
        Assert.Null(host.ActiveGameProfile);
    }

    [Fact]
    public void ApplyGameProfile_WhenExternalPresetMissing_FallsBackToConfiguredPresetName()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var basePreset = CreatePreset("base");
        var fallback = CreatePreset("fallback");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(fallback);
        host.SelectPresetForAllSlots(basePreset);

        var profile = new GameProfile
        {
            Name = "Missing File",
            PresetFile = "gone.json",
            PresetName = "fallback"
        };
        host.ApplyGameProfile(profile);

        Assert.Same(profile, host.ActiveGameProfile);
        Assert.Same(fallback, host.EmulationManager.Slots[0].Preset);
        Assert.Null(host.LastProfileError);

        // Corrupt external file also falls back instead of leaving a stale preset.
        File.WriteAllText(fixture.Temp.File("broken.json"), "{ not json", Encoding.UTF8);
        var corrupt = new GameProfile { Name = "Corrupt", PresetFile = "broken.json", PresetName = "fallback" };
        host.ApplyGameProfile(corrupt);
        Assert.Same(corrupt, host.ActiveGameProfile);
        Assert.Same(fallback, host.EmulationManager.Slots[0].Preset);
    }

    [Fact]
    public void ApplyGameProfile_WhenExternalPresetIsInPresetsDirectory_RecoversIt()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var external = CreatePreset("recovered", InputKey.K, XboxButton.Y);
        var presetDirectory = Path.GetDirectoryName(fixture.Options.PresetsFilePath)!;
        File.WriteAllText(
            Path.Combine(presetDirectory, "recovered.json"),
            PresetJsonSerializer.ToJson(external),
            Encoding.UTF8);

        var profile = new GameProfile { Name = "Recovered", PresetFile = "recovered.json" };
        host.ApplyGameProfile(profile);

        Assert.Same(profile, host.ActiveGameProfile);
        Assert.Equal("recovered", host.EmulationManager.Slots[0].Preset.Name);
        Assert.Equal(InputKey.K, host.EmulationManager.Slots[0].Preset.Buttons[0].Key);
        Assert.Null(host.LastProfileError);
    }

    [Fact]
    public void Refresh_MatchesExecutablePathAndLauncherSnapshots()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var basePreset = CreatePreset("base");
        var pathPreset = CreatePreset("path-game");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(pathPreset);
        host.SelectPresetForAllSlots(basePreset);

        var pathProfile = new GameProfile
        {
            Name = "Path Match",
            Priority = 2,
            PresetName = "path-game",
            Executables = { @"C:\Games\Arena\arena.exe" }
        };
        var launcherProfile = new GameProfile
        {
            Name = "Launcher Match",
            Priority = 1,
            PresetName = "base",
            Launchers = { "steam" }
        };
        host.GameProfiles.Profiles.Add(pathProfile);
        host.GameProfiles.Profiles.Add(launcherProfile);

        fixture.Processes.ProcessInfos.Add(new RunningProcessInfo(10, "arena", @"C:\Games\Arena\arena.exe"));
        host.RefreshActiveGameProfile();

        Assert.Same(pathProfile, host.ActiveGameProfile);
        Assert.Same(pathPreset, host.EmulationManager.Slots[0].Preset);

        fixture.Processes.ProcessInfos.Clear();
        fixture.Processes.ProcessInfos.Add(new RunningProcessInfo(20, "steam", @"C:\Program Files\Steam\steam.exe"));
        host.RefreshActiveGameProfile();

        Assert.Same(launcherProfile, host.ActiveGameProfile);
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
    }

    [Fact]
    public void Refresh_ProfileWithNoSlotsAppliesToAllSlotsAndSlotsAddedLater()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        var basePreset = CreatePreset("base");
        var globalPreset = CreatePreset("global");
        host.PresetManager.AddPreset(basePreset);
        host.PresetManager.AddPreset(globalPreset);
        host.SelectPresetForAllSlots(basePreset);

        var global = new GameProfile { Name = "Global", PresetName = "global", Processes = { "game" } };
        host.GameProfiles.Profiles.Add(global);
        fixture.Processes.ProcessNames.Add("game");
        host.RefreshActiveGameProfile();

        Assert.Same(globalPreset, host.EmulationManager.Slots[0].Preset);
        Assert.Same(globalPreset, host.EmulationManager.Slots[1].Preset);
        Assert.Same(global, host.GetActiveGameProfileForSlot(2));

        fixture.Processes.ProcessNames.Clear();
        host.RefreshActiveGameProfile();
        Assert.Same(basePreset, host.EmulationManager.Slots[0].Preset);
        Assert.Same(basePreset, host.EmulationManager.Slots[1].Preset);
    }
}

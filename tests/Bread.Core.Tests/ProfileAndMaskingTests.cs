namespace Bread.Core.Tests;

using Bread.Core.Masking;
using Bread.Core.Profiles;

public class ProfileAndMaskingTests
{
    private static List<GameProfile> SampleProfiles() => new()
    {
        new GameProfile
        {
            Name = "Shooter",
            Processes = { "shooter.exe", "Arena" },
            PresetName = "default"
        },
        new GameProfile
        {
            Name = "Retro Arch",
            Processes = { "retroarch.exe", "snes9x.exe" },
            PresetName = "retro",
            PresetFile = @"profiles\retro.json"
        },
        new GameProfile
        {
            Name = "Disabled",
            Processes = { "ignored.exe" },
            PresetName = "other",
            Enabled = false
        }
    };

    [Fact]
    public void GameProfileStore_JsonRoundTrip_PreservesProfilesAndMatching()
    {
        var profiles = SampleProfiles();

        var json = GameProfileStore.ToJson(profiles);
        var loaded = GameProfileStore.FromJson(json);

        Assert.Equal(3, loaded.Count);
        Assert.Equal("Retro Arch", loaded[1].Name);
        Assert.Equal(@"profiles\retro.json", loaded[1].PresetFile);
        Assert.True(loaded[0].MatchesProcess(@"C:\Games\Arena.EXE"));
        Assert.False(loaded[2].MatchesProcess("ignored.exe"));

        var store = new GameProfileStore(loaded);
        Assert.Equal("default", store.FindForProcess("SHOOTER")?.PresetName);
        Assert.Equal("retro", store.FindForProcess("snes9x.exe")?.PresetName);
        Assert.Null(store.FindForProcess("ignored.exe"));
        Assert.Null(store.FindForProcess("unknown.exe"));
    }

    [Fact]
    public void GameProfileStore_YamlRoundTrip_PreservesProfilesAndMatching()
    {
        var profiles = SampleProfiles();

        var yaml = GameProfileStore.ToYaml(profiles);
        Assert.Contains("profiles:", yaml);
        Assert.Contains("  - name: \"Retro Arch\"", yaml);
        Assert.Contains("    enabled: false", yaml);

        var loaded = GameProfileStore.FromYaml(yaml);

        Assert.Equal(3, loaded.Count);
        Assert.Equal("Shooter", loaded[0].Name);
        Assert.Equal(new[] { "shooter.exe", "Arena" }, loaded[0].Processes);
        Assert.Equal("default", loaded[0].PresetName);
        Assert.Null(loaded[0].PresetFile);
        Assert.Equal("Retro Arch", loaded[1].Name);
        Assert.Equal(@"profiles\retro.json", loaded[1].PresetFile);
        Assert.False(loaded[2].Enabled);
        Assert.True(loaded[0].MatchesProcess("shooter"));
        Assert.Null(new GameProfileStore(loaded).FindForProcess("ignored.exe"));
    }

    [Fact]
    public void GameProfileStore_ParsesHandWrittenYaml_WithCommentsAndInlineLists()
    {
        const string yaml = """
            # game profiles
            profiles:
              - name: "Racing" # inline comment
                preset: "racing"
                enabled: true
                processes: [f1_2025.exe, "assettocorsa.exe"]
              - name: 'Fighting'
                presetFile: 'fight.xml'
                processes:
                  - streetfighter6.exe # comment
                  - tekken8
            """;

        var loaded = GameProfileStore.FromYaml(yaml);

        Assert.Equal(2, loaded.Count);
        Assert.Equal("Racing", loaded[0].Name);
        Assert.Equal("racing", loaded[0].PresetName);
        Assert.Equal(new[] { "f1_2025.exe", "assettocorsa.exe" }, loaded[0].Processes);
        Assert.Equal("Fighting", loaded[1].Name);
        Assert.Null(loaded[1].PresetName);
        Assert.Equal("fight.xml", loaded[1].PresetFile);
        Assert.Equal(new[] { "streetfighter6.exe", "tekken8" }, loaded[1].Processes);
        Assert.True(loaded[1].MatchesProcess("StreetFighter6.EXE"));
    }

    [Fact]
    public void GameProfileStore_SaveAndLoad_UseExtensionFormat()
    {
        using var temp = new TempDirectory();
        var jsonPath = temp.File("profiles.json");
        var yamlPath = temp.File("profiles.yaml");
        var source = new GameProfileStore(SampleProfiles());

        source.Save(jsonPath);
        source.Save(yamlPath);

        Assert.StartsWith("{", File.ReadAllText(jsonPath).TrimStart());
        Assert.StartsWith("profiles:", File.ReadAllText(yamlPath).TrimStart());

        var jsonStore = new GameProfileStore();
        jsonStore.Load(jsonPath);
        var yamlStore = new GameProfileStore();
        yamlStore.Load(yamlPath);

        Assert.Equal(3, jsonStore.Profiles.Count);
        Assert.Equal(3, yamlStore.Profiles.Count);
        Assert.Equal("Shooter", yamlStore.Profiles[0].Name);
        Assert.Equal("Retro Arch", jsonStore.Profiles[1].Name);
    }

    [Fact]
    public void HidMaskingRule_NormalizeAndMatch_IgnoresCasePathAndExeSuffix()
    {
        var rule = new HidMaskingRule(@"C:\Games\Arena.exe", "  HID\\VID_1234  ").Normalize();

        Assert.Equal("Arena", rule.ProcessName);
        Assert.Equal("HID\\VID_1234", rule.DeviceInstanceId);
        Assert.True(rule.MatchesProcess("arena.EXE"));
        Assert.True(rule.MatchesProcess(@"D:\Other\ARENA.exe"));
        Assert.False(rule.MatchesProcess("arena2.exe"));
        Assert.False(rule.MatchesProcess(" "));
        Assert.False(rule.MatchesProcess(null));
    }

    [Fact]
    public void HidMaskingRule_WithBlankProcess_ThrowsOnNormalize()
    {
        var rule = new HidMaskingRule("   ");
        Assert.Throws<ArgumentException>(() => rule.Normalize());
    }
}

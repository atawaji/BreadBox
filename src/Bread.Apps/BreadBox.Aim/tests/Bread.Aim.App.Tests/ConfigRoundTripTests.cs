using System.Text.Json;
using Bread.Aim.Config;

namespace Bread.Aim.App.Tests;

// Deserialize directly: AppConfig.Load would also record the file as the user's "last config".
public class ConfigRoundTripTests
{
    public ConfigRoundTripTests()
    {
        TestConfig.Ensure();
    }

    private static AppConfig Reload(string json) => JsonSerializer.Deserialize<AppConfig>(json)!;

    [Fact]
    public void New_settings_survive_save_and_load()
    {
        var cfg = new AppConfig();
        cfg.Triggers[0].ShotLatencyMs = 80;
        cfg.ToggleState.AimAssist = true;
        cfg.ControllerSettings.GameDeadzonePct = 12;

        var loaded = Reload(JsonSerializer.Serialize(cfg));

        Assert.Equal(80, loaded.Triggers[0].ShotLatencyMs);
        Assert.True(loaded.ToggleState.AimAssist);
        Assert.Equal(12, loaded.ControllerSettings.GameDeadzonePct);
    }

    [Fact]
    public void Aim_point_settings_survive_save_and_load()
    {
        var cfg = new AppConfig();
        var profile = new AimProfile { Name = "p", DynamicOffset = true, AdditionalOffsetY = -6, PoseTarget = PoseAimTarget.Chest };
        profile.ClassSpecs.Add(new ClassTargetSpec { ClassId = 2, Priority = 0, UseAnchor = true, AnchorY = 0.25f, Ignored = false });
        cfg.AimSettings.Profiles.Add(profile);

        var loaded = Reload(JsonSerializer.Serialize(cfg)).AimSettings.Profiles.Single(p => p.Name == "p");

        Assert.True(loaded.DynamicOffset);
        Assert.Equal(-6, loaded.AdditionalOffsetY);
        Assert.Equal(PoseAimTarget.Chest, loaded.PoseTarget);
        var spec = Assert.Single(loaded.ClassSpecs);
        Assert.Equal((2, 0, true, 0.25f), (spec.ClassId, spec.Priority, spec.UseAnchor, spec.AnchorY));
    }
}

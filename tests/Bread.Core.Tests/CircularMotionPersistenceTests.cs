namespace Bread.Core.Tests;

using System.Text;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Preset;

public class CircularMotionPersistenceTests
{
    private static Preset MakePreset()
    {
        var preset = new Preset
        {
            Name = "circular",
            CircularMotion = new AnalogCircularMotionProfile
            {
                LeftStick = new StickCircularMotionSettings
                {
                    Enabled = true,
                    Direction = CircularDirection.CounterClockwise,
                    DurationMode = CircularDurationMode.AngularSpeed,
                    AngularSpeedDegreesPerSecond = 720,
                    Easing = CircularEasingKind.Custom,
                    CustomAcceleration = 0.25,
                    CustomDeceleration = 0.45,
                    InterruptionPolicy = CircularInterruptionPolicy.Queue,
                    QueueCapacity = 6,
                    EnableKey = InputKey.LeftAlt,
                    EnableKeyMode = CircularEnableMode.Toggle,
                },
                RightStick = new StickCircularMotionSettings
                {
                    Enabled = true,
                    Direction = CircularDirection.Clockwise,
                    HalfTurnDurationMs = 90,
                    Easing = CircularEasingKind.EaseInOut,
                    InterruptionPolicy = CircularInterruptionPolicy.Cancel,
                },
            },
        };
        preset.FullRotations.Add(new PresetFullRotation(AnalogStickId.Left, FullRotationDirection.CounterClockwise, InputKey.Q));
        preset.FullRotations.Add(new PresetFullRotation(AnalogStickId.Right, FullRotationDirection.Clockwise, InputKey.E));
        return preset;
    }

    [Fact]
    public void PresetDataXml_RoundTripsCircularSettingsAndFullRotations()
    {
        using var temp = new TempDirectory();
        var path = temp.File("presets.xml");
        var data = new PresetData();
        data.Presets.Add(MakePreset());
        data.Serialize(path);

        var loaded = PresetData.Deserialize(path);
        var preset = Assert.Single(loaded.Presets, p => p.Name == "circular");

        Assert.True(preset.CircularMotion.LeftStick.Enabled);
        Assert.Equal(CircularDirection.CounterClockwise, preset.CircularMotion.LeftStick.Direction);
        Assert.Equal(CircularDurationMode.AngularSpeed, preset.CircularMotion.LeftStick.DurationMode);
        Assert.Equal(720, preset.CircularMotion.LeftStick.AngularSpeedDegreesPerSecond);
        Assert.Equal(CircularEasingKind.Custom, preset.CircularMotion.LeftStick.Easing);
        Assert.Equal(0.25, preset.CircularMotion.LeftStick.CustomAcceleration);
        Assert.Equal(0.45, preset.CircularMotion.LeftStick.CustomDeceleration);
        Assert.Equal(CircularInterruptionPolicy.Queue, preset.CircularMotion.LeftStick.InterruptionPolicy);
        Assert.Equal(6, preset.CircularMotion.LeftStick.QueueCapacity);
        Assert.Equal(InputKey.LeftAlt, preset.CircularMotion.LeftStick.EnableKey);
        Assert.Equal(CircularEnableMode.Toggle, preset.CircularMotion.LeftStick.EnableKeyMode);

        Assert.True(preset.CircularMotion.RightStick.Enabled);
        Assert.Equal(CircularDirection.Clockwise, preset.CircularMotion.RightStick.Direction);
        Assert.Equal(90, preset.CircularMotion.RightStick.HalfTurnDurationMs);
        Assert.Equal(CircularEasingKind.EaseInOut, preset.CircularMotion.RightStick.Easing);
        Assert.Equal(CircularInterruptionPolicy.Cancel, preset.CircularMotion.RightStick.InterruptionPolicy);
        Assert.Equal(InputKey.None, preset.CircularMotion.RightStick.EnableKey);

        Assert.Equal(2, preset.FullRotations.Count);
        Assert.Contains(preset.FullRotations, r =>
            r.Stick == AnalogStickId.Left && r.Direction == FullRotationDirection.CounterClockwise && r.Key == InputKey.Q);
        Assert.Contains(preset.FullRotations, r =>
            r.Stick == AnalogStickId.Right && r.Direction == FullRotationDirection.Clockwise && r.Key == InputKey.E);
    }

    [Fact]
    public void LegacyXmlWithoutCircularNodes_LoadsOffDefaults()
    {
        using var temp = new TempDirectory();
        var path = temp.File("legacy.xml");
        const string xml = """
            <?xml version="1.0" encoding="utf-16"?>
            <preset_data>
              <preset name="legacy">
                <button id="4096">S</button>
              </preset>
            </preset_data>
            """;
        File.WriteAllText(path, xml, Encoding.Unicode);

        var loaded = PresetData.Deserialize(path);
        var preset = Assert.Single(loaded.Presets, p => p.Name == "legacy");

        Assert.NotNull(preset.CircularMotion);
        Assert.False(preset.CircularMotion.LeftStick.Enabled);
        Assert.False(preset.CircularMotion.RightStick.Enabled);
        Assert.True(preset.CircularMotion.IsDefault);
        Assert.Equal(CircularDirection.ShortestPath, preset.CircularMotion.LeftStick.Direction);
        Assert.Equal(StickCircularMotionSettings.DefaultHalfTurnDurationMs, preset.CircularMotion.LeftStick.HalfTurnDurationMs);
        Assert.Equal(CircularEasingKind.Linear, preset.CircularMotion.LeftStick.Easing);
        Assert.Empty(preset.FullRotations);
    }

    [Fact]
    public void PresetJson_RoundTripsCircularSettingsAndFullRotations()
    {
        var original = MakePreset();
        var json = PresetJsonSerializer.ToJson(original);
        Assert.Contains("\"circularMotion\"", json);
        Assert.Contains("\"fullRotations\"", json);

        var copy = PresetJsonSerializer.FromJson(json);
        Assert.Equal(CircularDirection.CounterClockwise, copy.CircularMotion.LeftStick.Direction);
        Assert.Equal(CircularDurationMode.AngularSpeed, copy.CircularMotion.LeftStick.DurationMode);
        Assert.Equal(CircularEasingKind.Custom, copy.CircularMotion.LeftStick.Easing);
        Assert.Equal(CircularInterruptionPolicy.Queue, copy.CircularMotion.LeftStick.InterruptionPolicy);
        Assert.Equal(6, copy.CircularMotion.LeftStick.QueueCapacity);
        Assert.Equal(InputKey.LeftAlt, copy.CircularMotion.LeftStick.EnableKey);
        Assert.Equal(CircularEnableMode.Toggle, copy.CircularMotion.LeftStick.EnableKeyMode);
        Assert.Equal(CircularDirection.Clockwise, copy.CircularMotion.RightStick.Direction);
        Assert.Equal(2, copy.FullRotations.Count);
        Assert.Contains(copy.FullRotations, r =>
            r.Stick == AnalogStickId.Left && r.Direction == FullRotationDirection.CounterClockwise && r.Key == InputKey.Q);
    }

    [Fact]
    public void FilterByKey_KeepsClonedCircularSettingsAndMatchingFullRotations()
    {
        var preset = MakePreset();

        var filtered = preset.FilterByKey(InputKey.Q);

        Assert.True(filtered.CircularMotion.LeftStick.Enabled);
        Assert.Equal(CircularDirection.CounterClockwise, filtered.CircularMotion.LeftStick.Direction);
        // Filtered profiles receive a clone so runtime editing cannot alias the source preset.
        Assert.NotSame(preset.CircularMotion, filtered.CircularMotion);
        Assert.NotSame(preset.CircularMotion.LeftStick, filtered.CircularMotion.LeftStick);
        var rotation = Assert.Single(filtered.FullRotations);
        Assert.Equal(AnalogStickId.Left, rotation.Stick);
        Assert.Equal(InputKey.Q, rotation.Key);
    }

    [Fact]
    public void Reset_ClearsCircularSettingsAndFullRotationsToDefaults()
    {
        var preset = MakePreset();

        preset.Reset();

        Assert.True(preset.CircularMotion.IsDefault);
        Assert.False(preset.CircularMotion.LeftStick.Enabled);
        Assert.Empty(preset.FullRotations);
    }
}

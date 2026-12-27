namespace Bread.Core.Tests;

using System.Text;
using Bread.Core.Domain;
using Bread.Core.Preset;

public class PresetFeaturesTests
{
    private static Preset CreateFeaturePreset()
    {
        var preset = new Preset
        {
            Name = "features",
            SocdMode = SocdMode.LastInputWins
        };
        preset.Buttons.Add(new PresetButton((uint)XboxButton.A, InputKey.S));
        preset.Chords.Add(new PresetChord((uint)XboxButton.B, InputKey.LeftControl, InputKey.Q));
        preset.Toggles.Add(new PresetToggle((uint)XboxButton.Start, InputKey.Tab));
        var macro = new PresetMacro(InputKey.M, isToggle: true);
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Button_A, holdMilliseconds: 40, delayMilliseconds: 10));
        macro.Steps.Add(new PresetMacroStep(XboxCustomFunction.Left_Trigger, holdMilliseconds: 25));
        preset.Macros.Add(macro);
        return preset;
    }

    [Fact]
    public void Chord_ParseAndFormatKeys_RoundTrips()
    {
        var chord = new PresetChord((uint)XboxButton.X, InputKey.LeftControl, InputKey.Q, InputKey.LeftShift);
        Assert.Equal("LeftControl,Q,LeftShift", chord.Keys);
        Assert.Equal(new[] { InputKey.LeftControl, InputKey.Q, InputKey.LeftShift }, chord.GetKeys());

        Assert.Equal(
            new[] { InputKey.LeftControl, InputKey.Q },
            PresetChord.ParseKeys(" LeftControl ; 16 | leftcontrol "));
        Assert.Empty(PresetChord.ParseKeys("bogus,,None"));
    }

    [Fact]
    public void PresetDataXml_RoundTripsRichPresetFeatures()
    {
        using var temp = new TempDirectory();
        var path = temp.File("presets.xml");
        var data = new PresetData();
        data.Presets.Add(CreateFeaturePreset());
        data.Serialize(path);

        var loaded = PresetData.Deserialize(path);
        var preset = Assert.Single(loaded.Presets, p => p.Name == "features");

        Assert.Equal(SocdMode.LastInputWins, preset.SocdMode);
        Assert.Equal(InputKey.S, Assert.Single(preset.Buttons).Key);
        var chord = Assert.Single(preset.Chords);
        Assert.Equal((uint)XboxButton.B, chord.Button);
        Assert.Equal(new[] { InputKey.LeftControl, InputKey.Q }, chord.GetKeys());
        var toggle = Assert.Single(preset.Toggles);
        Assert.Equal((uint)XboxButton.Start, toggle.Button);
        Assert.Equal(InputKey.Tab, toggle.Key);
        var macro = Assert.Single(preset.Macros);
        Assert.Equal(InputKey.M, macro.Key);
        Assert.True(macro.IsToggle);
        Assert.Collection(
            macro.Steps,
            step =>
            {
                Assert.Equal(XboxCustomFunction.Button_A, step.Function);
                Assert.Equal(40, step.HoldMilliseconds);
                Assert.Equal(10, step.DelayMilliseconds);
            },
            step =>
            {
                Assert.Equal(XboxCustomFunction.Left_Trigger, step.Function);
                Assert.Equal(25, step.HoldMilliseconds);
                Assert.Equal(0, step.DelayMilliseconds);
            });
    }

    [Fact]
    public void LegacyXmlWithoutNewAttributesOrElements_LoadsWithDefaults()
    {
        using var temp = new TempDirectory();
        var path = temp.File("legacy.xml");
        const string xml = """
            <?xml version="1.0" encoding="utf-16"?>
            <preset_data>
              <preset name="legacy">
                <button id="4096">S</button>
                <axis id="1" value="-32768">Left</axis>
                <axis id="1" value="32767">Right</axis>
              </preset>
            </preset_data>
            """;
        File.WriteAllText(path, xml, Encoding.Unicode);

        var loaded = PresetData.Deserialize(path);
        var preset = Assert.Single(loaded.Presets, p => p.Name == "legacy");

        Assert.Equal(SocdMode.None, preset.SocdMode);
        Assert.Empty(preset.Chords);
        Assert.Empty(preset.Toggles);
        Assert.Empty(preset.Macros);
        Assert.Equal(InputKey.S, Assert.Single(preset.Buttons).Key);
        Assert.Equal(2, preset.Axes.Count);
        Assert.Equal("default", loaded.Presets[0].Name);
    }

    [Fact]
    public void InlineRichPreset_ToXml_OmitsDefaultSocdAndIncludesFeatures()
    {
        using var temp = new TempDirectory();
        var path = temp.File("presets.xml");
        var legacy = new Preset { Name = "plain" };
        legacy.Buttons.Add(new PresetButton((uint)XboxButton.A, InputKey.S));
        var data = new PresetData();
        data.Presets.Add(legacy);
        data.Presets.Add(CreateFeaturePreset());
        data.Serialize(path);

        var xml = File.ReadAllText(path, Encoding.Unicode);
        Assert.DoesNotContain("socd=\"None\"", xml);
        Assert.Contains("socd=\"LastInputWins\"", xml);
        Assert.Contains("<chord button=", xml);
        Assert.Contains("<toggle button=", xml);
        Assert.Contains("<macro key=\"M\" toggle=\"true\">", xml);
        Assert.Contains("<step function=\"Button_A\" hold=\"40\" delay=\"10\" />", xml);
    }

    [Fact]
    public void PresetJson_RoundTripsAllFeatures()
    {
        var original = CreateFeaturePreset();
        original.Axes.Add(new PresetAxis((uint)XboxAxis.X, (short)XboxAxisPosition.Min, InputKey.Left));
        original.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Up, InputKey.W));
        original.CustomFunctions.Add(new PresetCustom((uint)XboxCustomFunction.Axis_Y_Max, InputKey.Up));

        var json = PresetJsonSerializer.ToJson(original);
        Assert.Contains("\"socdMode\": \"LastInputWins\"", json);
        Assert.Contains("\"chords\"", json);
        Assert.Contains("\"macros\"", json);

        var copy = PresetJsonSerializer.FromJson(json);
        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(original.SocdMode, copy.SocdMode);
        Assert.Equal(original.Buttons.Count, copy.Buttons.Count);
        Assert.Equal(InputKey.LeftControl, Assert.Single(copy.Chords).GetKeys()[0]);
        Assert.True(Assert.Single(copy.Macros).IsToggle);
        Assert.Equal(2, Assert.Single(copy.Macros).Steps.Count);
        Assert.Equal(InputKey.Up, Assert.Single(copy.CustomFunctions).Key);
    }

    [Fact]
    public void PresetFilterByKey_IncludesReservedFeatureKeys()
    {
        var preset = CreateFeaturePreset();
        preset.Dpads.Add(new PresetDpad((int)XboxDpadDirection.Up, InputKey.Q));

        var filtered = preset.FilterByKey(InputKey.LeftControl);

        Assert.Single(filtered.Chords);
        Assert.Empty(filtered.Toggles);
        Assert.Empty(filtered.Macros);
        Assert.Equal(SocdMode.LastInputWins, filtered.SocdMode);

        var qFiltered = preset.FilterByKey(InputKey.Q);
        Assert.Single(qFiltered.Chords);
        Assert.Single(qFiltered.Dpads);
    }
}

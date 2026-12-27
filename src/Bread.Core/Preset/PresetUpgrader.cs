namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using System.IO;
using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// Imports presets saved in the legacy version 1 format (key names stored as strings,
/// <c>LeftTrigger</c>/<c>RightTrigger</c> attribute names and capitalized XML attribute names).
/// </summary>
public static class PresetUpgrader
{
    public static IReadOnlyList<Preset> GetUpgradedPresets(string versionOneXmlFileLocation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionOneXmlFileLocation);

        var xmlText = File.ReadAllText(versionOneXmlFileLocation);
        var correctedXmlText = xmlText
            .Replace("LeftTrigger", "Left", StringComparison.Ordinal)
            .Replace("RightTrigger", "Right", StringComparison.Ordinal);

        var upgraded = new List<Preset>();
        var oldData = PresetDataVersionOne.Deserialize(correctedXmlText);

        foreach (var oldPreset in oldData.Presets)
        {
            var preset = new Preset
            {
                Name = oldPreset.Name ?? string.Empty
            };

            foreach (var axis in oldPreset.Axes)
            {
                preset.Axes.Add(new PresetAxis(
                    (uint)axis.Axis,
                    (short)axis.Position,
                    ParseKey(axis.KeyboardKey)));
            }

            foreach (var button in oldPreset.Buttons)
            {
                preset.Buttons.Add(new PresetButton(
                    (uint)button.Button,
                    ParseKey(button.KeyboardKey)));
            }

            foreach (var trigger in oldPreset.Triggers)
            {
                preset.Triggers.Add(new PresetTrigger(
                    (uint)trigger.Trigger,
                    ParseKey(trigger.KeyboardKey)));
            }

            foreach (var dpad in oldPreset.Povs)
            {
                preset.Dpads.Add(new PresetDpad(
                    (int)dpad.Direction,
                    ParseKey(dpad.KeyboardKey)));
            }

            foreach (var custom in oldPreset.CustomFunctions)
            {
                preset.CustomFunctions.Add(new PresetCustom(
                    (uint)custom.Function,
                    ParseKey(custom.KeyboardKey)));
            }

            upgraded.Add(preset);
        }

        return upgraded;
    }

    private static InputKey ParseKey(string? key) =>
        string.IsNullOrWhiteSpace(key)
            ? InputKey.None
            : Enum.Parse<InputKey>(key, ignoreCase: false);

    [Serializable]
    [XmlType("preset")]
    public class PresetVersionOne
    {
        public PresetVersionOne()
        {
            Buttons = new List<PresetButtonVersionOne>();
            Triggers = new List<PresetTriggerVersionOne>();
            Axes = new List<PresetAxisVersionOne>();
            Povs = new List<PresetDpadVersionOne>();
            CustomFunctions = new List<PresetCustomVersionOne>();
        }

        [XmlAttribute("Name")]
        public string? Name { get; set; }

        [XmlElement("button")]
        public List<PresetButtonVersionOne> Buttons { get; set; }

        [XmlElement("trigger")]
        public List<PresetTriggerVersionOne> Triggers { get; set; }

        [XmlElement("axis")]
        public List<PresetAxisVersionOne> Axes { get; set; }

        [XmlElement("dpad")]
        public List<PresetDpadVersionOne> Povs { get; set; }

        [XmlElement("custom")]
        public List<PresetCustomVersionOne> CustomFunctions { get; set; }
    }

    [Serializable]
    [XmlType("axis")]
    public class PresetAxisVersionOne
    {
        [XmlAttribute("ID")]
        public XboxAxis Axis { get; set; }

        [XmlAttribute("Position")]
        public XboxAxisPosition Position { get; set; }

        [XmlText]
        public string? KeyboardKey { get; set; }
    }

    [Serializable]
    [XmlType("button")]
    public class PresetButtonVersionOne
    {
        [XmlAttribute("ID")]
        public XboxButton Button { get; set; }

        [XmlText]
        public string? KeyboardKey { get; set; }
    }

    [Serializable]
    [XmlType("custom")]
    public class PresetCustomVersionOne
    {
        [XmlAttribute("ID")]
        public XboxCustomFunction Function { get; set; }

        [XmlText]
        public string? KeyboardKey { get; set; }
    }

    [Serializable]
    [XmlType("dpad")]
    public class PresetDpadVersionOne
    {
        [XmlAttribute("ID")]
        public XboxDpadDirection Direction { get; set; }

        [XmlText]
        public string? KeyboardKey { get; set; }
    }

    [Serializable]
    [XmlType("trigger")]
    public class PresetTriggerVersionOne
    {
        [XmlAttribute("ID")]
        public XboxTrigger Trigger { get; set; }

        [XmlText]
        public string? KeyboardKey { get; set; }
    }

    [Serializable]
    [XmlType("preset_data")]
    public class PresetDataVersionOne
    {
        public PresetDataVersionOne()
        {
            Presets = new ObservableCollection<PresetVersionOne>();
        }

        [XmlElement("preset")]
        public ObservableCollection<PresetVersionOne> Presets { get; set; }

        public static PresetDataVersionOne Deserialize(string xmlText)
        {
            var serializer = new XmlSerializer(typeof(PresetDataVersionOne));
            using var reader = new StringReader(xmlText);
            return (PresetDataVersionOne?)serializer.Deserialize(reader)
                ?? throw new InvalidOperationException("Presets file is empty or invalid.");
        }
    }
}

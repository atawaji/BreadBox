namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// A sequence of timed Xbox function presses triggered by a keyboard key.
/// When <see cref="IsToggle"/> is set, the first key press starts the sequence and the next
/// key press cancels it; otherwise the sequence plays once per key press.
/// </summary>
[XmlType("macro")]
public class PresetMacro
{
    public PresetMacro()
    {
        Steps = new ObservableCollection<PresetMacroStep>();
    }

    public PresetMacro(InputKey key, bool isToggle, params PresetMacroStep[] steps)
    {
        Key = key;
        IsToggle = isToggle;
        Steps = new ObservableCollection<PresetMacroStep>(steps ?? Array.Empty<PresetMacroStep>());
    }

    [XmlAttribute("key")]
    public InputKey Key { get; set; }

    [XmlAttribute("toggle")]
    [DefaultValue(false)]
    public bool IsToggle { get; set; }

    [XmlElement("step")]
    public ObservableCollection<PresetMacroStep> Steps { get; set; }

    public override string ToString() => $"{Key} -> {Steps.Count} step(s)";
}

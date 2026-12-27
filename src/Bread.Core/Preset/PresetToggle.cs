namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// A key that toggles an Xbox button on every press instead of acting as a hold button.
/// </summary>
[XmlType("toggle")]
public class PresetToggle
{
    public PresetToggle()
    {
    }

    public PresetToggle(uint button, InputKey key)
    {
        Button = button;
        Key = key;
    }

    [XmlAttribute("button")]
    public uint Button { get; set; }

    [XmlText]
    public InputKey Key { get; set; }

    public override string ToString() => $"{Button} <-> {Key}";
}

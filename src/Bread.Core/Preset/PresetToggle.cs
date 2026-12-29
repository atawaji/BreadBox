namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// A key that toggles an Xbox button on every press instead of acting as a hold button.
/// </summary>
[XmlType("toggle")]
public class PresetToggle : PresetElementBase
{
    private uint _button;
    private InputKey _key;

    public PresetToggle()
    {
    }

    public PresetToggle(uint button, InputKey key)
    {
        Button = button;
        Key = key;
    }

    [XmlAttribute("button")]
    public uint Button
    {
        get => _button;
        set
        {
            EnsureMutable();
            _button = value;
        }
    }

    [XmlText]
    public InputKey Key
    {
        get => _key;
        set
        {
            EnsureMutable();
            _key = value;
        }
    }

    public override string ToString() => $"{Button} <-> {Key}";
}

namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("dpad")]
public class PresetDpad : IPresetElement
{
    public PresetDpad() { }
    public PresetDpad(int direction, InputKey key)
    {
        Direction = direction;
        Key = key;
    }

    [XmlAttribute("direction")]
    public int Direction { get; set; }

    [XmlText]
    public InputKey Key { get; set; }

    public FunctionType FunctionType => FunctionType.Dpad;

    public override string ToString() => Direction.ToString();
}
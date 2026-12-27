namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("axis")]
public class PresetAxis : IPresetElement
{
    public PresetAxis() { }
    public PresetAxis(uint axis, short value, InputKey key)
    {
        Axis = axis;
        Value = value;
        Key = key;
    }

    [XmlAttribute("id")]
    public uint Axis { get; set; }

    [XmlAttribute("value")]
    public short Value { get; set; }

    [XmlText]
    public InputKey Key { get; set; }

    public FunctionType FunctionType => FunctionType.Axis;

    public override string ToString() => Axis.ToString();
}
namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("axis")]
public class PresetAxis : PresetElementBase, IPresetElement
{
    private uint _axis;
    private short _value;
    private InputKey _key;

    public PresetAxis() { }

    public PresetAxis(uint axis, short value, InputKey key)
    {
        Axis = axis;
        Value = value;
        Key = key;
    }

    [XmlAttribute("id")]
    public uint Axis
    {
        get => _axis;
        set
        {
            EnsureMutable();
            _axis = value;
        }
    }

    [XmlAttribute("value")]
    public short Value
    {
        get => _value;
        set
        {
            EnsureMutable();
            _value = value;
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

    public FunctionType FunctionType => FunctionType.Axis;

    public override string ToString() => Axis.ToString();
}

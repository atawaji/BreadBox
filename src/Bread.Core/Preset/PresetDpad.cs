namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("dpad")]
public class PresetDpad : PresetElementBase, IPresetElement
{
    private int _direction;
    private InputKey _key;

    public PresetDpad() { }

    public PresetDpad(int direction, InputKey key)
    {
        Direction = direction;
        Key = key;
    }

    [XmlAttribute("direction")]
    public int Direction
    {
        get => _direction;
        set
        {
            EnsureMutable();
            _direction = value;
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

    public FunctionType FunctionType => FunctionType.Dpad;

    public override string ToString() => Direction.ToString();
}

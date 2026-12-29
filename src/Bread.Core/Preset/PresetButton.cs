namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("button")]
public class PresetButton : PresetElementBase, IPresetElement
{
    private uint _button;
    private InputKey _key;

    public PresetButton() { }

    public PresetButton(uint button, InputKey key)
    {
        Button = button;
        Key = key;
    }

    [XmlAttribute("id")]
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

    public FunctionType FunctionType => FunctionType.Button;

    public override string ToString() => Button.ToString();
}

namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("button")]
public class PresetButton : IPresetElement
{
    public PresetButton() { }
    public PresetButton(uint button, InputKey key)
    {
        Button = button;
        Key = key;
    }

    [XmlAttribute("id")]
    public uint Button { get; set; }

    [XmlText]
    public InputKey Key { get; set; }

    public FunctionType FunctionType => FunctionType.Button;

    public override string ToString() => Button.ToString();
}
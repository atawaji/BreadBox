namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("custom")]
public class PresetCustom : IPresetElement
{
    public PresetCustom() { }
    public PresetCustom(uint function, InputKey key)
    {
        Function = function;
        Key = key;
    }

    [XmlAttribute("function")]
    public uint Function { get; set; }

    [XmlText]
    public InputKey Key { get; set; }

    public FunctionType FunctionType => FunctionType.Custom;

    public override string ToString() => Function.ToString();
}
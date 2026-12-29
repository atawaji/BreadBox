namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("custom")]
public class PresetCustom : PresetElementBase, IPresetElement
{
    private uint _function;
    private InputKey _key;

    public PresetCustom() { }

    public PresetCustom(uint function, InputKey key)
    {
        Function = function;
        Key = key;
    }

    [XmlAttribute("function")]
    public uint Function
    {
        get => _function;
        set
        {
            EnsureMutable();
            _function = value;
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

    public FunctionType FunctionType => FunctionType.Custom;

    public override string ToString() => Function.ToString();
}

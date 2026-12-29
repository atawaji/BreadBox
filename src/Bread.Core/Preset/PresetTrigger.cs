namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("trigger")]
public class PresetTrigger : PresetElementBase, IPresetElement
{
    private uint _trigger;
    private InputKey _key;

    public PresetTrigger() { }

    public PresetTrigger(uint trigger, InputKey key)
    {
        Trigger = trigger;
        Key = key;
    }

    [XmlAttribute("id")]
    public uint Trigger
    {
        get => _trigger;
        set
        {
            EnsureMutable();
            _trigger = value;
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

    public FunctionType FunctionType => FunctionType.Trigger;

    public override string ToString() => Trigger.ToString();
}

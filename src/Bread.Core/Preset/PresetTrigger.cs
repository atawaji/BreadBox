namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

[XmlType("trigger")]
public class PresetTrigger : IPresetElement
{
    public PresetTrigger() { }
    public PresetTrigger(uint trigger, InputKey key)
    {
        Trigger = trigger;
        Key = key;
    }

    [XmlAttribute("id")]
    public uint Trigger { get; set; }

    [XmlText]
    public InputKey Key { get; set; }

    public FunctionType FunctionType => FunctionType.Trigger;

    public override string ToString() => Trigger.ToString();
}
namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Analog;
using Bread.Core.Domain;

/// <summary>
/// Binds one physical key to an explicit full 360-degree stick rotation action. Full rotation
/// is a separate action from enabling circular motion.
/// </summary>
[XmlType("fullRotation")]
public class PresetFullRotation
{
    public PresetFullRotation() { }

    public PresetFullRotation(AnalogStickId stick, FullRotationDirection direction, InputKey key)
    {
        Stick = stick;
        Direction = direction;
        Key = key;
    }

    [XmlAttribute("stick")]
    public AnalogStickId Stick { get; set; } = AnalogStickId.Left;

    [XmlAttribute("direction")]
    public FullRotationDirection Direction { get; set; } = FullRotationDirection.Clockwise;

    [XmlText]
    public InputKey Key { get; set; } = InputKey.None;

    public override string ToString() => $"{Stick} {Direction} <- {Key}";
}

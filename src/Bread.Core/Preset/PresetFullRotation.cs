namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Analog;
using Bread.Core.Domain;

/// <summary>
/// Binds one physical key to an explicit full 360-degree stick rotation action. Full rotation
/// is a separate action from enabling circular motion.
/// </summary>
[XmlType("fullRotation")]
public class PresetFullRotation : PresetElementBase
{
    private AnalogStickId _stick = AnalogStickId.Left;
    private FullRotationDirection _direction = FullRotationDirection.Clockwise;
    private InputKey _key = InputKey.None;

    public PresetFullRotation() { }

    public PresetFullRotation(AnalogStickId stick, FullRotationDirection direction, InputKey key)
    {
        Stick = stick;
        Direction = direction;
        Key = key;
    }

    [XmlAttribute("stick")]
    public AnalogStickId Stick
    {
        get => _stick;
        set
        {
            EnsureMutable();
            _stick = value;
        }
    }

    [XmlAttribute("direction")]
    public FullRotationDirection Direction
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

    public override string ToString() => $"{Stick} {Direction} <- {Key}";
}

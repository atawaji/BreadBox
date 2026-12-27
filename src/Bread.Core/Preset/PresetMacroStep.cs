namespace Bread.Core.Preset;

using System.ComponentModel;
using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// One step of a <see cref="PresetMacro"/>: presses an Xbox function, holds it for
/// <see cref="HoldMilliseconds"/> and releases it, then waits <see cref="DelayMilliseconds"/>.
/// </summary>
[XmlType("step")]
public class PresetMacroStep
{
    public PresetMacroStep()
    {
    }

    public PresetMacroStep(XboxCustomFunction function, int holdMilliseconds = 50, int delayMilliseconds = 0)
    {
        Function = function;
        HoldMilliseconds = holdMilliseconds;
        DelayMilliseconds = delayMilliseconds;
    }

    /// <summary>
    /// Gets or sets the Xbox function pressed by this step. Numeric values match the
    /// <c>&lt;custom&gt;</c> function ids used by presets.
    /// </summary>
    [XmlAttribute("function")]
    public XboxCustomFunction Function { get; set; }

    [XmlAttribute("hold")]
    [DefaultValue(50)]
    public int HoldMilliseconds { get; set; } = 50;

    [XmlAttribute("delay")]
    [DefaultValue(0)]
    public int DelayMilliseconds { get; set; }

    public override string ToString() => $"{Function} ({HoldMilliseconds}ms +{DelayMilliseconds}ms)";
}

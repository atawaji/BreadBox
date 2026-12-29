namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// A sequence of timed Xbox function presses triggered by a keyboard key.
/// When <see cref="IsToggle"/> is set, the first key press starts the sequence and the next
/// key press cancels it; otherwise the sequence plays once per key press.
/// </summary>
[XmlType("macro")]
public class PresetMacro : PresetElementBase
{
    private InputKey _key;
    private bool _isToggle;
    private ObservableCollection<PresetMacroStep> _steps = new();

    public PresetMacro()
    {
        Steps = new ObservableCollection<PresetMacroStep>();
    }

    public PresetMacro(InputKey key, bool isToggle, params PresetMacroStep[] steps)
    {
        Key = key;
        IsToggle = isToggle;
        Steps = new ObservableCollection<PresetMacroStep>(steps ?? Array.Empty<PresetMacroStep>());
    }

    [XmlAttribute("key")]
    public InputKey Key
    {
        get => _key;
        set
        {
            EnsureMutable();
            _key = value;
        }
    }

    [XmlAttribute("toggle")]
    [DefaultValue(false)]
    public bool IsToggle
    {
        get => _isToggle;
        set
        {
            EnsureMutable();
            _isToggle = value;
        }
    }

    [XmlElement("step")]
    public ObservableCollection<PresetMacroStep> Steps
    {
        get => _steps;
        set
        {
            EnsureMutable();
            _steps = value ?? new ObservableCollection<PresetMacroStep>();
        }
    }

    public override string ToString() => $"{Key} -> {Steps.Count} step(s)";
}

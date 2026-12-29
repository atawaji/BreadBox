namespace Bread.Core.Preset;

using System.Collections.Generic;
using System.Collections.ObjectModel;
using Bread.Core.Analog;
using Bread.Core.Domain;

public interface IPreset
{
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the Simultaneous Opposite Cardinal Direction cleaning mode.
    /// </summary>
    SocdMode SocdMode { get; set; }

    ObservableCollection<PresetButton> Buttons { get; set; }
    ObservableCollection<PresetTrigger> Triggers { get; set; }
    ObservableCollection<PresetAxis> Axes { get; set; }
    ObservableCollection<PresetDpad> Dpads { get; set; }
    ObservableCollection<PresetCustom> CustomFunctions { get; set; }
    ObservableCollection<PresetChord> Chords { get; set; }
    ObservableCollection<PresetToggle> Toggles { get; set; }
    ObservableCollection<PresetMacro> Macros { get; set; }
    AnalogCircularMotionProfile CircularMotion { get; set; }
    ObservableCollection<PresetFullRotation> FullRotations { get; set; }

    IPreset FilterByKey(InputKey key);
    List<InputKey> GetKeys(PresetButton button);
    List<InputKey> GetKeys(PresetTrigger trigger);
    List<InputKey> GetKeys(PresetAxis axis);
    List<InputKey> GetKeys(PresetDpad dpad);
    List<InputKey> GetKeys(PresetCustom custom);
}
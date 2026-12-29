namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using Bread.Core.Analog;
using Bread.Core.Domain;

public partial class Preset
{
    /// <summary>
    /// Returns a deep, independently editable copy of this preset. Every collection and
    /// element is recreated; changing the copy never touches the source.
    /// </summary>
    public Preset DeepClone()
    {
        var clone = new Preset
        {
            Name = Name,
            SocdMode = SocdMode,
            CircularMotion = (CircularMotion ?? new AnalogCircularMotionProfile()).Clone(),
        };

        foreach (var button in Buttons)
        {
            clone.Buttons.Add(new PresetButton(button.Button, button.Key));
        }

        foreach (var trigger in Triggers)
        {
            clone.Triggers.Add(new PresetTrigger(trigger.Trigger, trigger.Key));
        }

        foreach (var axis in Axes)
        {
            clone.Axes.Add(new PresetAxis(axis.Axis, axis.Value, axis.Key));
        }

        foreach (var dpad in Dpads)
        {
            clone.Dpads.Add(new PresetDpad(dpad.Direction, dpad.Key));
        }

        foreach (var custom in CustomFunctions)
        {
            clone.CustomFunctions.Add(new PresetCustom(custom.Function, custom.Key));
        }

        foreach (var chord in Chords)
        {
            clone.Chords.Add(new PresetChord(chord.Button) { Keys = chord.Keys });
        }

        foreach (var toggle in Toggles)
        {
            clone.Toggles.Add(new PresetToggle(toggle.Button, toggle.Key));
        }

        foreach (var macro in Macros)
        {
            var copy = new PresetMacro(macro.Key, macro.IsToggle);
            foreach (var step in macro.Steps)
            {
                copy.Steps.Add(new PresetMacroStep(step.Function, step.HoldMilliseconds, step.DelayMilliseconds));
            }

            clone.Macros.Add(copy);
        }

        foreach (var rotation in FullRotations)
        {
            clone.FullRotations.Add(new PresetFullRotation(rotation.Stick, rotation.Direction, rotation.Key));
        }

        return clone;
    }

    /// <summary>
    /// Replaces this preset's contents in place so object references held elsewhere stay
    /// valid. Pass <paramref name="copyName"/> false to keep the current name.
    /// </summary>
    public void CopyFrom(Preset source, bool copyName = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        EnsureMutable();

        if (copyName)
        {
            Name = source.Name;
        }

        SocdMode = source.SocdMode;
        CircularMotion = (source.CircularMotion ?? new AnalogCircularMotionProfile()).Clone();

        var snapshot = source.DeepClone();
        Buttons = new ObservableCollection<PresetButton>(snapshot.Buttons);
        Triggers = new ObservableCollection<PresetTrigger>(snapshot.Triggers);
        Axes = new ObservableCollection<PresetAxis>(snapshot.Axes);
        Dpads = new ObservableCollection<PresetDpad>(snapshot.Dpads);
        CustomFunctions = new ObservableCollection<PresetCustom>(snapshot.CustomFunctions);
        Chords = new ObservableCollection<PresetChord>(snapshot.Chords);
        Toggles = new ObservableCollection<PresetToggle>(snapshot.Toggles);
        Macros = new ObservableCollection<PresetMacro>(snapshot.Macros);
        FullRotations = new ObservableCollection<PresetFullRotation>(snapshot.FullRotations);
    }
}

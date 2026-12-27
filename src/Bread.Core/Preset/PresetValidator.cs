namespace Bread.Core.Preset;

using System.Collections.Generic;
using System.Linq;
using Bread.Core.Domain;

/// <summary>
/// Validates <see cref="Preset"/> instances for duplicates, invalid control IDs,
/// conflicting chords, and other mapping issues.
/// </summary>
public static class PresetValidator
{
    /// <summary>
    /// Validates a preset and returns a list of human-readable validation messages.
    /// An empty list means the preset is valid.
    /// </summary>
    public static IReadOnlyList<string> Validate(Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            errors.Add("Preset name is required.");
        }

        ValidateButtons(preset, errors);
        ValidateTriggers(preset, errors);
        ValidateAxes(preset, errors);
        ValidateDpads(preset, errors);
        ValidateCustomFunctions(preset, errors);
        ValidateChords(preset, errors);
        ValidateToggles(preset, errors);
        ValidateMacros(preset, errors);

        return errors;
    }

    private static void ValidateButtons(Preset preset, List<string> errors)
    {
        var seen = new HashSet<uint>();
        foreach (var button in preset.Buttons)
        {
            if (!Enum.IsDefined(typeof(XboxButton), button.Button))
            {
                errors.Add($"Button mapping uses invalid control ID {button.Button} for key {button.Key}.");
                continue;
            }

            if (!seen.Add(button.Button))
            {
                errors.Add($"Duplicate button mapping for {(XboxButton)button.Button} (key {button.Key}).");
            }
        }
    }

    private static void ValidateTriggers(Preset preset, List<string> errors)
    {
        var seen = new HashSet<uint>();
        foreach (var trigger in preset.Triggers)
        {
            if (!Enum.IsDefined(typeof(XboxTrigger), trigger.Trigger))
            {
                errors.Add($"Trigger mapping uses invalid control ID {trigger.Trigger} for key {trigger.Key}.");
                continue;
            }

            if (!seen.Add(trigger.Trigger))
            {
                errors.Add($"Duplicate trigger mapping for {(XboxTrigger)trigger.Trigger} (key {trigger.Key}).");
            }
        }
    }

    private static void ValidateAxes(Preset preset, List<string> errors)
    {
        var seen = new HashSet<(uint, short)>();
        foreach (var axis in preset.Axes)
        {
            if (!Enum.IsDefined(typeof(XboxAxis), axis.Axis))
            {
                errors.Add($"Axis mapping uses invalid control ID {axis.Axis} for key {axis.Key}.");
                continue;
            }

            if (!Enum.IsDefined(typeof(XboxAxisPosition), axis.Value))
            {
                errors.Add($"Axis mapping uses invalid position {axis.Value} for axis {(XboxAxis)axis.Axis} (key {axis.Key}).");
                continue;
            }

            var key = (axis.Axis, axis.Value);
            if (!seen.Add(key))
            {
                errors.Add($"Duplicate axis mapping for {(XboxAxis)axis.Axis} {(XboxAxisPosition)axis.Value} (key {axis.Key}).");
            }
        }
    }

    private static void ValidateDpads(Preset preset, List<string> errors)
    {
        var seen = new HashSet<int>();
        foreach (var dpad in preset.Dpads)
        {
            if (!Enum.IsDefined(typeof(XboxDpadDirection), dpad.Direction))
            {
                errors.Add($"D-pad mapping uses invalid direction {dpad.Direction} for key {dpad.Key}.");
                continue;
            }

            if (!seen.Add(dpad.Direction))
            {
                errors.Add($"Duplicate D-pad mapping for {(XboxDpadDirection)dpad.Direction} (key {dpad.Key}).");
            }
        }
    }

    private static void ValidateCustomFunctions(Preset preset, List<string> errors)
    {
        var seen = new HashSet<uint>();
        foreach (var custom in preset.CustomFunctions)
        {
            if (!Enum.IsDefined(typeof(XboxCustomFunction), custom.Function))
            {
                errors.Add($"Custom function mapping uses invalid function ID {custom.Function} for key {custom.Key}.");
                continue;
            }

            if (!seen.Add(custom.Function))
            {
                errors.Add($"Duplicate custom function mapping for {custom.Function} (key {custom.Key}).");
            }
        }
    }

    private static void ValidateChords(Preset preset, List<string> errors)
    {
        var seen = new HashSet<uint>();
        foreach (var chord in preset.Chords)
        {
            var keys = chord.GetKeys().ToList();
            if (keys.Count == 0)
            {
                errors.Add($"Chord for {(XboxButton)chord.Button} has no keys assigned.");
                continue;
            }

            if (!Enum.IsDefined(typeof(XboxButton), chord.Button))
            {
                errors.Add($"Chord uses invalid button ID {chord.Button}.");
                continue;
            }

            if (!seen.Add(chord.Button))
            {
                errors.Add($"Duplicate chord mapping for {(XboxButton)chord.Button}.");
            }

            // Chord keys should not overlap with regular button bindings for the same button.
            foreach (var key in keys)
            {
                var buttonMappings = preset.GetKeys(new PresetButton(chord.Button, InputKey.None));
                if (buttonMappings.Contains(key))
                {
                    errors.Add($"Chord key {key} overlaps with a direct button mapping for {(XboxButton)chord.Button}.");
                }
            }
        }
    }

    private static void ValidateToggles(Preset preset, List<string> errors)
    {
        var seen = new HashSet<InputKey>();
        foreach (var toggle in preset.Toggles)
        {
            if (!Enum.IsDefined(typeof(XboxButton), toggle.Button))
            {
                errors.Add($"Toggle uses invalid button ID {toggle.Button} for key {toggle.Key}.");
                continue;
            }

            if (!seen.Add(toggle.Key))
            {
                errors.Add($"Duplicate toggle key {toggle.Key}.");
            }
        }
    }

    private static void ValidateMacros(Preset preset, List<string> errors)
    {
        var seen = new HashSet<InputKey>();
        foreach (var macro in preset.Macros)
        {
            if (macro.Steps.Count == 0)
            {
                errors.Add($"Macro for key {macro.Key} has no steps.");
                continue;
            }

            if (!seen.Add(macro.Key))
            {
                errors.Add($"Duplicate macro key {macro.Key}.");
            }

            for (var i = 0; i < macro.Steps.Count; i++)
            {
                var step = macro.Steps[i];
                if (!Enum.IsDefined(typeof(XboxCustomFunction), step.Function))
                {
                    errors.Add($"Macro step {i + 1} uses invalid custom function {step.Function}.");
                }
            }
        }
    }
}

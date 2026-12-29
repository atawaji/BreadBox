namespace Bread.Core.Preset;

using System.Collections.Generic;
using System.Linq;
using Bread.Core.Domain;

/// <summary>Validation result split into blocking errors and advisory warnings.</summary>
public sealed class PresetValidationResult
{
    public PresetValidationResult(IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IReadOnlyList<string> Errors { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool IsValid => Errors.Count == 0;

    public bool HasWarnings => Warnings.Count > 0;
}

/// <summary>
/// Validates <see cref="Preset"/> instances for duplicates, invalid control IDs,
/// invalid macros, conflicting chords, and unused mappings. Duplicate/invalid data are
/// errors that block saving; unused mappings and questionable shortcuts are warnings.
/// </summary>
public static class PresetValidator
{
    /// <summary>
    /// Validates a preset and returns the blocking errors. An empty list means the preset
    /// can be saved. Use <see cref="ValidateDetailed"/> to also collect warnings.
    /// </summary>
    public static IReadOnlyList<string> Validate(Preset preset) => ValidateDetailed(preset).Errors;

    /// <summary>Validates a preset and returns both errors and non-blocking warnings.</summary>
    public static PresetValidationResult ValidateDetailed(Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            errors.Add("Preset name is required.");
        }

        ValidateButtons(preset, errors, warnings);
        ValidateTriggers(preset, errors, warnings);
        ValidateAxes(preset, errors, warnings);
        ValidateDpads(preset, errors, warnings);
        ValidateCustomFunctions(preset, errors, warnings);
        ValidateChords(preset, errors, warnings);
        ValidateToggles(preset, errors, warnings);
        ValidateMacros(preset, errors, warnings);
        ValidateCircularMotion(preset, errors);

        return new PresetValidationResult(errors, warnings);
    }

    private static void ValidateButtons(Preset preset, List<string> errors, List<string> warnings)
    {
        var seen = new HashSet<uint>();
        foreach (var button in preset.Buttons)
        {
            if (!Enum.IsDefined(typeof(XboxButton), button.Button))
            {
                errors.Add($"Button mapping uses invalid control ID {button.Button} for key {button.Key}.");
                continue;
            }

            if (!ValidateKey(button.Key, "Button mapping", warnings, errors))
            {
                continue;
            }

            if (!seen.Add(button.Button))
            {
                errors.Add($"Duplicate button mapping for {(XboxButton)button.Button} (key {button.Key}).");
            }
        }
    }

    private static void ValidateTriggers(Preset preset, List<string> errors, List<string> warnings)
    {
        var seen = new HashSet<uint>();
        foreach (var trigger in preset.Triggers)
        {
            if (!Enum.IsDefined(typeof(XboxTrigger), trigger.Trigger))
            {
                errors.Add($"Trigger mapping uses invalid control ID {trigger.Trigger} for key {trigger.Key}.");
                continue;
            }

            if (!ValidateKey(trigger.Key, "Trigger mapping", warnings, errors))
            {
                continue;
            }

            if (!seen.Add(trigger.Trigger))
            {
                errors.Add($"Duplicate trigger mapping for {(XboxTrigger)trigger.Trigger} (key {trigger.Key}).");
            }
        }
    }

    private static void ValidateAxes(Preset preset, List<string> errors, List<string> warnings)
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

            if (!ValidateKey(axis.Key, "Axis mapping", warnings, errors))
            {
                continue;
            }

            var key = (axis.Axis, axis.Value);
            if (!seen.Add(key))
            {
                errors.Add($"Duplicate axis mapping for {(XboxAxis)axis.Axis} {(XboxAxisPosition)axis.Value} (key {axis.Key}).");
            }
        }
    }

    private static void ValidateDpads(Preset preset, List<string> errors, List<string> warnings)
    {
        var seen = new HashSet<int>();
        foreach (var dpad in preset.Dpads)
        {
            if (!Enum.IsDefined(typeof(XboxDpadDirection), dpad.Direction))
            {
                errors.Add($"D-pad mapping uses invalid direction {dpad.Direction} for key {dpad.Key}.");
                continue;
            }

            if (!ValidateKey(dpad.Key, "D-pad mapping", warnings, errors))
            {
                continue;
            }

            if (!seen.Add(dpad.Direction))
            {
                errors.Add($"Duplicate D-pad mapping for {(XboxDpadDirection)dpad.Direction} (key {dpad.Key}).");
            }
        }
    }

    private static void ValidateCustomFunctions(Preset preset, List<string> errors, List<string> warnings)
    {
        var seen = new HashSet<uint>();
        foreach (var custom in preset.CustomFunctions)
        {
            if (!Enum.IsDefined(typeof(XboxCustomFunction), custom.Function))
            {
                errors.Add($"Custom function mapping uses invalid function ID {custom.Function} for key {custom.Key}.");
                continue;
            }

            if (!ValidateKey(custom.Key, "Custom function mapping", warnings, errors))
            {
                continue;
            }

            if (!seen.Add(custom.Function))
            {
                errors.Add($"Duplicate custom function mapping for {custom.Function} (key {custom.Key}).");
            }
        }
    }

    private static void ValidateChords(Preset preset, List<string> errors, List<string> warnings)
    {
        var seenButtons = new HashSet<uint>();
        var seenKeySets = new Dictionary<string, uint>(StringComparer.Ordinal);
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

            foreach (var key in keys)
            {
                EnsureValidKey(key, "Chord", errors);
            }

            if (!seenButtons.Add(chord.Button))
            {
                errors.Add($"Duplicate chord mapping for {(XboxButton)chord.Button}.");
            }

            var normalized = string.Join("+", keys.Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal));
            if (seenKeySets.TryGetValue(normalized, out var existingButton) && existingButton != chord.Button)
            {
                errors.Add(
                    $"Chord key combination {string.Join(" + ", keys)} conflicts with chord for {(XboxButton)existingButton}.");
            }
            else
            {
                seenKeySets[normalized] = chord.Button;
            }

            if (keys.Count < 2)
            {
                warnings.Add($"Chord for {(XboxButton)chord.Button} only has one key; use a direct button binding instead.");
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

    private static void ValidateToggles(Preset preset, List<string> errors, List<string> warnings)
    {
        var seen = new HashSet<InputKey>();
        foreach (var toggle in preset.Toggles)
        {
            if (!Enum.IsDefined(typeof(XboxButton), toggle.Button))
            {
                errors.Add($"Toggle uses invalid button ID {toggle.Button} for key {toggle.Key}.");
                continue;
            }

            if (!ValidateKey(toggle.Key, "Toggle", warnings, errors))
            {
                continue;
            }

            if (!seen.Add(toggle.Key))
            {
                errors.Add($"Duplicate toggle key {toggle.Key}.");
            }
        }
    }

    private static void ValidateMacros(Preset preset, List<string> errors, List<string> warnings)
    {
        var seen = new HashSet<InputKey>();
        foreach (var macro in preset.Macros)
        {
            if (macro.Steps.Count == 0)
            {
                errors.Add($"Macro for key {macro.Key} has no steps.");
                continue;
            }

            if (!ValidateKey(macro.Key, "Macro", warnings, errors))
            {
                continue;
            }

            if (!seen.Add(macro.Key))
            {
                errors.Add($"Duplicate macro key {macro.Key}.");
            }

            long totalDelay = 0;
            for (var i = 0; i < macro.Steps.Count; i++)
            {
                var step = macro.Steps[i];
                if (!Enum.IsDefined(typeof(XboxCustomFunction), step.Function))
                {
                    errors.Add($"Macro step {i + 1} uses invalid custom function {step.Function}.");
                }

                if (step.HoldMilliseconds <= 0)
                {
                    errors.Add($"Macro step {i + 1} for key {macro.Key} has non-positive hold time {step.HoldMilliseconds} ms.");
                }

                if (step.DelayMilliseconds < 0)
                {
                    errors.Add($"Macro step {i + 1} for key {macro.Key} has negative delay {step.DelayMilliseconds} ms.");
                }

                totalDelay += Math.Max(0, step.HoldMilliseconds) + Math.Max(0, step.DelayMilliseconds);
            }

            if (totalDelay > 60000)
            {
                warnings.Add($"Macro for key {macro.Key} runs for {totalDelay} ms; long macros can block other bindings.");
            }
        }
    }

    private static void ValidateCircularMotion(Preset preset, List<string> errors)
    {
        if (preset.CircularMotion is { } circular)
        {
            errors.AddRange(circular.Validate());
        }
    }

    private static bool ValidateKey(InputKey key, string context, List<string> warnings, List<string> errors)
    {
        if (key == InputKey.None)
        {
            warnings.Add($"{context} is unused (no key assigned).");
            return false;
        }

        EnsureValidKey(key, context, errors);
        return Enum.IsDefined(typeof(InputKey), key);
    }

    private static void EnsureValidKey(InputKey key, string context, List<string> errors)
    {
        if (key != InputKey.None && !Enum.IsDefined(typeof(InputKey), key))
        {
            errors.Add($"{context} uses invalid key value {(int)key}.");
        }
    }
}

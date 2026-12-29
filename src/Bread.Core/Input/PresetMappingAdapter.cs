namespace Bread.Core.Input;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// Converts bindings between the legacy XML <see cref="Preset"/> model and the shared
/// <see cref="MappingProfile"/> model. Legacy preset files stay untouched on disk; the
/// conversion powers Visual Mapper editing of presets, migration and copy-bindings.
/// Chords, toggles, macros and custom functions are preset-only and are never discarded by
/// a conversion.
/// </summary>
public static class PresetMappingAdapter
{
    public const string KeyboardDeviceId = "keyboard";

    private static readonly IReadOnlyDictionary<ResolvedTargetKind, IReadOnlyDictionary<uint, string>> SemanticByControl =
        BuildSemanticIndex();

    /// <summary>Builds keyboard-to-gamepad mappings for every bound preset element.</summary>
    public static IReadOnlyList<InputMapping> ToMappings(Preset preset, string deviceId = KeyboardDeviceId)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var mappings = new List<InputMapping>();
        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targetIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        void Add(InputKey key, TargetAction action, string idPrefix)
        {
            if (key == InputKey.None || !Enum.IsDefined(typeof(InputKey), key))
            {
                return;
            }

            var source = CreateKeyboardSource(key, deviceId);
            if (!seenSources.Add(source.SemanticId ?? $"Key.{key}"))
            {
                return;
            }

            var mappingId = $"{idPrefix}:{key}";
            var suffix = 1;
            while (targetIndex.ContainsKey(mappingId))
            {
                mappingId = $"{idPrefix}:{key}:{suffix++}";
            }

            targetIndex[mappingId] = 1;
            mappings.Add(new InputMapping(
                mappingId,
                source,
                action,
                MappingDirection.KeyboardToGamepad));
        }

        foreach (var button in preset.Buttons ?? new())
        {
            if (button is null || button.Key == InputKey.None)
            {
                continue;
            }

            if (!SemanticByControl.TryGetValue(ResolvedTargetKind.Button, out var buttons)
                || !buttons.TryGetValue(button.Button, out var semantic))
            {
                continue;
            }

            Add(
                button.Key,
                new TargetAction(TargetActionType.VirtualGamepadButton, button.Button, LabelFor(semantic))
                {
                    SemanticId = semantic,
                },
                $"preset:button:{button.Button}");
        }

        foreach (var trigger in preset.Triggers ?? new())
        {
            if (trigger is null || trigger.Key == InputKey.None)
            {
                continue;
            }

            if (!SemanticByControl.TryGetValue(ResolvedTargetKind.Trigger, out var triggers)
                || !triggers.TryGetValue(trigger.Trigger, out var semantic))
            {
                continue;
            }

            Add(
                trigger.Key,
                new TargetAction(TargetActionType.VirtualGamepadTrigger, trigger.Trigger, LabelFor(semantic))
                {
                    SemanticId = semantic,
                },
                $"preset:trigger:{trigger.Trigger}");
        }

        foreach (var axis in preset.Axes ?? new())
        {
            if (axis is null || axis.Key == InputKey.None || axis.Value == (short)XboxAxisPosition.Center)
            {
                continue;
            }

            if (!SemanticByControl.TryGetValue(ResolvedTargetKind.Axis, out var axes)
                || !axes.TryGetValue(axis.Axis, out var semantic))
            {
                continue;
            }

            Add(
                axis.Key,
                new TargetAction(TargetActionType.VirtualGamepadAxis, axis.Axis, LabelFor(semantic))
                {
                    SemanticId = semantic,
                    AxisInversion = axis.Value < 0,
                },
                $"preset:axis:{axis.Axis}:{(axis.Value < 0 ? "min" : "max")}");
        }

        foreach (var dpad in preset.Dpads ?? new())
        {
            if (dpad is null || dpad.Key == InputKey.None || dpad.Direction == (int)XboxDpadDirection.Off)
            {
                continue;
            }

            var control = (uint)dpad.Direction;
            if (!SemanticByControl.TryGetValue(ResolvedTargetKind.Dpad, out var dpads)
                || !dpads.TryGetValue(control, out var semantic))
            {
                continue;
            }

            Add(
                dpad.Key,
                new TargetAction(TargetActionType.VirtualGamepadDpad, control, LabelFor(semantic))
                {
                    SemanticId = semantic,
                },
                $"preset:dpad:{dpad.Direction}");
        }

        foreach (var rotation in preset.FullRotations ?? new())
        {
            if (rotation is null || rotation.Key == InputKey.None)
            {
                continue;
            }

            var control = MappingTargetSemantics.GetRotationControlId(rotation.Stick, rotation.Direction);
            if (!SemanticByControl.TryGetValue(ResolvedTargetKind.Rotation, out var rotations)
                || !rotations.TryGetValue(control, out var semantic))
            {
                continue;
            }

            Add(
                rotation.Key,
                new TargetAction(TargetActionType.VirtualGamepadFullRotation, control, LabelFor(semantic))
                {
                    SemanticId = semantic,
                },
                $"preset:rotation:{rotation.Stick}:{rotation.Direction}");
        }

        return mappings;
    }

    /// <summary>Creates a new visual mapping profile populated from a legacy preset.</summary>
    public static MappingProfile ToProfile(
        Preset preset,
        string profileId,
        string name,
        string keyboardLayoutId = AnsiKeyboardLayout.LayoutId,
        string controllerLayoutId = XboxControllerLayout.LayoutId)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var profile = new MappingProfile(profileId, name, keyboardLayoutId, controllerLayoutId);
        foreach (var mapping in ToMappings(preset))
        {
            profile.AddOrUpdate(mapping);
        }

        return profile;
    }

    /// <summary>
    /// Replaces the keyboard-to-gamepad mappings of <paramref name="profile"/> with the
    /// bindings in <paramref name="preset"/>. Mouse mappings and other profile configuration
    /// stay untouched. Returns the number of mappings imported.
    /// </summary>
    public static int ApplyPresetToProfile(Preset preset, MappingProfile profile, string? deviceId = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(profile);

        var imported = deviceId is null ? ToMappings(preset) : ToMappings(preset, deviceId);
        var keyboardIds = profile.Mappings
            .Where(mapping => mapping.Direction == MappingDirection.KeyboardToGamepad
                && !MouseControls.IsMouseDevice(mapping.SourceInputId.DeviceId))
            .Select(mapping => mapping.MappingId)
            .ToList();
        foreach (var id in keyboardIds)
        {
            profile.Remove(id);
        }

        foreach (var mapping in imported)
        {
            profile.Remove(mapping.MappingId);
            profile.AddOrUpdate(mapping);
        }

        return imported.Count;
    }

    /// <summary>
    /// Replaces the keyboard bindings of <paramref name="preset"/> (buttons, triggers, axes,
    /// D-pad directions and full rotations) with the keyboard-to-gamepad mappings of
    /// <paramref name="profile"/>. Chords, toggles, macros, custom functions, circular motion
    /// settings and mouse mappings are preserved. Returns the number of bindings written.
    /// </summary>
    public static int ApplyProfileToPreset(MappingProfile profile, Preset preset)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(preset);

        var buttons = new List<PresetButton>();
        var triggers = new List<PresetTrigger>();
        var axes = new List<PresetAxis>();
        var dpads = new List<PresetDpad>();
        var rotations = new List<PresetFullRotation>();
        var count = 0;

        foreach (var mapping in profile.Mappings)
        {
            if (!mapping.Enabled
                || mapping.Direction != MappingDirection.KeyboardToGamepad
                || MouseControls.IsMouseDevice(mapping.SourceInputId.DeviceId))
            {
                continue;
            }

            var key = ResolveKeyboardKey(mapping.SourceInputId);
            if (key == InputKey.None)
            {
                continue;
            }

            if (!MappingTargetSemantics.TryResolve(mapping.TargetAction, out var target))
            {
                continue;
            }

            switch (target.Kind)
            {
                case ResolvedTargetKind.Button:
                    buttons.Add(new PresetButton(target.ControlId, key));
                    break;

                case ResolvedTargetKind.Trigger:
                    triggers.Add(new PresetTrigger(target.ControlId, key));
                    break;

                case ResolvedTargetKind.Axis:
                    axes.Add(new PresetAxis(
                        target.ControlId,
                        (short)(mapping.TargetAction.AxisInversion ? XboxAxisPosition.Min : XboxAxisPosition.Max),
                        key));
                    break;

                case ResolvedTargetKind.Dpad:
                    dpads.Add(new PresetDpad((int)target.ControlId, key));
                    break;

                case ResolvedTargetKind.Rotation:
                    if (MappingTargetSemantics.TryDecodeRotation(target.ControlId, out var stick, out var direction))
                    {
                        rotations.Add(new PresetFullRotation(stick, direction, key));
                    }
                    else
                    {
                        continue;
                    }

                    break;

                default:
                    continue;
            }

            count++;
        }

        preset.Buttons = new System.Collections.ObjectModel.ObservableCollection<PresetButton>(buttons);
        preset.Triggers = new System.Collections.ObjectModel.ObservableCollection<PresetTrigger>(triggers);
        preset.Axes = new System.Collections.ObjectModel.ObservableCollection<PresetAxis>(axes);
        preset.Dpads = new System.Collections.ObjectModel.ObservableCollection<PresetDpad>(dpads);
        preset.FullRotations = new System.Collections.ObjectModel.ObservableCollection<PresetFullRotation>(rotations);
        return count;
    }

    /// <summary>Resolves the keyboard key carried by a mapping source, or <see cref="InputKey.None"/>.</summary>
    public static InputKey ResolveKeyboardKey(PhysicalInputId source)
    {
        const string prefix = "Key.";
        if (source.SemanticId is { } semantic && semantic.StartsWith(prefix, StringComparison.Ordinal))
        {
            if (Enum.TryParse<InputKey>(semantic[prefix.Length..], ignoreCase: true, out var parsed))
            {
                return parsed;
            }
        }

        if (source.NativeCode is > 0 and <= ushort.MaxValue
            && Enum.IsDefined(typeof(InputKey), (ushort)source.NativeCode))
        {
            return (InputKey)(ushort)source.NativeCode;
        }

        return InputKey.None;
    }

    private static PhysicalInputId CreateKeyboardSource(InputKey key, string deviceId)
    {
        var id = string.IsNullOrWhiteSpace(deviceId) ? KeyboardDeviceId : deviceId;
        return new PhysicalInputId(id, InputKind.Key, (int)key, $"Key.{key}");
    }

    private static IReadOnlyDictionary<ResolvedTargetKind, IReadOnlyDictionary<uint, string>> BuildSemanticIndex()
    {
        var index = new Dictionary<ResolvedTargetKind, IReadOnlyDictionary<uint, string>>();
        foreach (var kind in new[]
                 {
                     ResolvedTargetKind.Button,
                     ResolvedTargetKind.Dpad,
                     ResolvedTargetKind.Trigger,
                     ResolvedTargetKind.Axis,
                     ResolvedTargetKind.Rotation,
                 })
        {
            var byControl = new Dictionary<uint, string>();
            foreach (var semantic in MappingTargetSemantics.GetSemanticIds(kind))
            {
                var action = new TargetAction(
                    MappingTargetSemantics.ToActionType(kind),
                    0,
                    null)
                {
                    SemanticId = semantic,
                };
                if (MappingTargetSemantics.TryResolve(action, out var resolved))
                {
                    byControl[resolved.ControlId] = semantic;
                }
            }

            index[kind] = byControl;
        }

        return index;
    }

    private static string LabelFor(string semantic)
    {
        var lastDot = semantic.LastIndexOf('.');
        return lastDot >= 0 ? semantic[(lastDot + 1)..] : semantic;
    }
}

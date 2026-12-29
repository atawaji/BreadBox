namespace Bread.Core.Testing;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;

/// <summary>
/// Reads live physical snapshots and virtual output state into the immutable tester models.
/// </summary>
public static class ControllerTestStateReader
{
    public const int MaxPhysicalReadings = 128;

    /// <summary>Captures the merged virtual controller state from an output service.</summary>
    public static ControllerVirtualState ReadVirtual(ControllerOutputService? output)
    {
        if (output is null)
        {
            return ControllerVirtualState.Neutral;
        }

        uint buttons = 0;
        foreach (var button in Enum.GetValues<XboxButton>())
        {
            if (output.GetButtonState((uint)button))
            {
                buttons |= (uint)button;
            }
        }

        return new ControllerVirtualState(
            buttons,
            output.GetDpadState(),
            output.GetTriggerState((uint)XboxTrigger.Left),
            output.GetTriggerState((uint)XboxTrigger.Right),
            output.GetAxisState((uint)XboxAxis.X),
            output.GetAxisState((uint)XboxAxis.Y),
            output.GetAxisState((uint)XboxAxis.Rx),
            output.GetAxisState((uint)XboxAxis.Ry));
    }

    /// <summary>Captures physical input readings from one already slot-filtered snapshot.</summary>
    public static ControllerPhysicalState ReadPhysical(InputSnapshot snapshot)
    {
        var readings = new List<PhysicalInputReading>();
        var gamepadId = snapshot.GamepadState.Keys
            .Select(key => key.DeviceId)
            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id))
            ?? string.Empty;

        AddReadings(readings, snapshot.KeyboardState);
        AddReadings(readings, snapshot.MouseState);
        AddReadings(readings, snapshot.GamepadState);

        readings.Sort(static (left, right) =>
        {
            var compare = string.CompareOrdinal(left.DeviceId, right.DeviceId);
            if (compare != 0)
            {
                return compare;
            }

            compare = string.CompareOrdinal(left.SemanticId, right.SemanticId);
            return compare != 0 ? compare : string.CompareOrdinal(left.InputId, right.InputId);
        });

        if (readings.Count > MaxPhysicalReadings)
        {
            readings.RemoveRange(MaxPhysicalReadings, readings.Count - MaxPhysicalReadings);
        }

        return new ControllerPhysicalState(gamepadId, readings);
    }

    private static void AddReadings(
        List<PhysicalInputReading> readings,
        IReadOnlyDictionary<PhysicalInputId, InputValue> state)
    {
        foreach (var pair in state)
        {
            var value = pair.Value;
            var isAnalog = pair.Key.IsAnalog;
            if (!value.IsPressed && !(isAnalog && value.AnalogValue != 0))
            {
                continue;
            }

            readings.Add(new PhysicalInputReading(
                pair.Key.ToString(),
                pair.Key.DeviceId,
                pair.Key.SemanticId ?? string.Empty,
                value.IsPressed,
                value.AnalogValue,
                isAnalog));
        }
    }
}

/// <summary>
/// Converts executor results into per-control physical-input attribution entries. Device
/// layers use the same builder as the base profile so every contributor is visible.
/// </summary>
public static class ControllerTestAttributionBuilder
{
    public static void AddMappingAttributions(
        List<ControllerInputAttribution> target,
        MappingExecutionResult? result,
        IEnumerable<InputMapping>? mappings,
        string source,
        string sourceId,
        string? deviceKey = null,
        IReadOnlyList<PhysicalInputReading>? physicalReadings = null)
    {
        if (result is null || mappings is null || result.ActivatedMappingIds.Count == 0)
        {
            return;
        }

        var byId = new Dictionary<string, InputMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            byId[mapping.MappingId] = mapping;
        }

        foreach (var mappingId in result.ActivatedMappingIds)
        {
            if (!byId.TryGetValue(mappingId, out var mapping))
            {
                continue;
            }

            if (mapping.TargetAction.Type is TargetActionType.KeyboardKey
                or TargetActionType.VirtualGamepadFullRotation)
            {
                continue;
            }

            var controlId = VirtualControlCatalog.FromTargetAction(mapping.TargetAction);
            var label = VirtualControlCatalog.LabelFor(controlId, mapping.TargetAction.Label);
            var semantic = mapping.SourceInputId.SemanticId;
            var readings = physicalReadings is null || string.IsNullOrWhiteSpace(semantic)
                ? new List<PhysicalInputReading>()
                : physicalReadings
                    .Where(reading =>
                        string.Equals(reading.SemanticId, semantic, StringComparison.OrdinalIgnoreCase))
                    .ToList();

            if (deviceKey is not null)
            {
                var bound = readings
                    .Where(reading => string.Equals(reading.DeviceId, deviceKey, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (bound.Count > 0)
                {
                    readings = bound;
                }
                else if (readings.Count > 1)
                {
                    readings = readings.Take(1).ToList();
                }
            }

            if (readings.Count == 0)
            {
                target.Add(new ControllerInputAttribution(
                    controlId,
                    label,
                    source,
                    sourceId,
                    deviceKey ?? mapping.SourceInputId.DeviceId,
                    VirtualControlCatalog.PhysicalInputIdForSource(mapping.SourceInputId),
                    ControllerTestFormatting.DescribeSourceLabel(mapping.SourceInputId)));
                continue;
            }

            foreach (var reading in readings)
            {
                target.Add(new ControllerInputAttribution(
                    controlId,
                    label,
                    source,
                    sourceId,
                    deviceKey ?? reading.DeviceId,
                    $"{semantic} @ {reading.DeviceId}",
                    reading.DisplayName));
            }
        }
    }
}

/// <summary>
/// Derives preset attribution by matching active legacy preset bindings, chords and toggles
/// against the routed physical snapshot for the slot.
/// </summary>
public static class PresetInputAttributionResolver
{
    public static IReadOnlyList<ControllerInputAttribution> Resolve(
        IPreset? preset,
        InputSnapshot snapshot,
        ControllerVirtualState state)
    {
        if (preset is null)
        {
            return Array.Empty<ControllerInputAttribution>();
        }

        var results = new List<ControllerInputAttribution>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string controlId, string label, string physicalId)
        {
            var key = $"{controlId}|{physicalId}";
            if (!seen.Add(key))
            {
                return;
            }

            results.Add(new ControllerInputAttribution(
                controlId,
                label,
                "Preset",
                string.IsNullOrWhiteSpace(preset.Name) ? "Preset" : preset.Name,
                string.Empty,
                physicalId,
                DescribePresetInput(physicalId)));
        }

        foreach (var button in Enum.GetValues<XboxButton>())
        {
            if (!state.IsButtonPressed(button))
            {
                continue;
            }

            var controlId = VirtualControlCatalog.FromButton(button);
            if (controlId is null)
            {
                continue;
            }

            var label = ControllerTestFormatting.DescribeVirtualControl(controlId);
            foreach (var key in preset.GetKeys(new PresetButton((uint)button, InputKey.None)))
            {
                if (IsKeyActive(snapshot, key))
                {
                    Add(controlId, label, VirtualControlCatalog.PhysicalInputIdForKey(key));
                }
            }

            foreach (var chord in preset.Chords)
            {
                if (chord.Button != (uint)button)
                {
                    continue;
                }

                var keys = chord.GetKeys();
                if (keys.Count > 0 && keys.All(key => IsKeyActive(snapshot, key)))
                {
                    Add(
                        controlId,
                        label,
                        string.Join("+", keys.Select(VirtualControlCatalog.PhysicalInputIdForKey)));
                }
            }

            foreach (var toggle in preset.Toggles)
            {
                if (toggle.Button == (uint)button && IsKeyActive(snapshot, toggle.Key))
                {
                    Add(controlId, label, VirtualControlCatalog.PhysicalInputIdForKey(toggle.Key));
                }
            }
        }

        foreach (var trigger in new[] { XboxTrigger.Left, XboxTrigger.Right })
        {
            var active = trigger == XboxTrigger.Left ? state.LeftTrigger != 0 : state.RightTrigger != 0;
            if (!active)
            {
                continue;
            }

            var controlId = VirtualControlCatalog.FromTrigger(trigger);
            var label = ControllerTestFormatting.DescribeVirtualControl(controlId);
            foreach (var key in preset.GetKeys(new PresetTrigger((uint)trigger, InputKey.None)))
            {
                if (IsKeyActive(snapshot, key))
                {
                    Add(controlId, label, VirtualControlCatalog.PhysicalInputIdForKey(key));
                }
            }
        }

        foreach (var direction in new[]
                 {
                     XboxDpadDirection.Up,
                     XboxDpadDirection.Down,
                     XboxDpadDirection.Left,
                     XboxDpadDirection.Right,
                 })
        {
            if (!state.IsDpadPressed(direction))
            {
                continue;
            }

            var controlId = VirtualControlCatalog.FromDpad(direction);
            var label = ControllerTestFormatting.DescribeVirtualControl(controlId);
            foreach (var key in preset.GetKeys(new PresetDpad((int)direction, InputKey.None)))
            {
                if (IsKeyActive(snapshot, key))
                {
                    Add(controlId, label, VirtualControlCatalog.PhysicalInputIdForKey(key));
                }
            }
        }

        AddAxis(preset, snapshot, state, XboxAxis.X, state.LeftStickX, Add);
        AddAxis(preset, snapshot, state, XboxAxis.Y, state.LeftStickY, Add);
        AddAxis(preset, snapshot, state, XboxAxis.Rx, state.RightStickX, Add);
        AddAxis(preset, snapshot, state, XboxAxis.Ry, state.RightStickY, Add);

        return results;
    }

    private static void AddAxis(
        IPreset preset,
        InputSnapshot snapshot,
        ControllerVirtualState state,
        XboxAxis axis,
        short value,
        Action<string, string, string> add)
    {
        if (value == 0)
        {
            return;
        }

        var controlId = VirtualControlCatalog.FromAxis(axis);
        var label = ControllerTestFormatting.DescribeVirtualControl(controlId);
        var targetValue = value < 0 ? (short)XboxAxisPosition.Min : (short)XboxAxisPosition.Max;
        foreach (var key in preset.GetKeys(new PresetAxis((uint)axis, targetValue, InputKey.None)))
        {
            if (IsKeyActive(snapshot, key))
            {
                add(controlId, label, VirtualControlCatalog.PhysicalInputIdForKey(key));
            }
        }
    }

    private static string DescribePresetInput(string physicalId)
    {
        if (physicalId.Contains('+', StringComparison.Ordinal))
        {
            return string.Join(
                " + ",
                physicalId.Split('+').Select(DescribePresetInput));
        }

        return ControllerTestFormatting.DescribePhysicalInput(physicalId, physicalId);
    }

    internal static bool IsKeyActive(InputSnapshot snapshot, InputKey key)
    {
        if (key == InputKey.None)
        {
            return false;
        }

        var mouseSemantic = MouseControls.SemanticFromInputKey(key);
        if (!string.IsNullOrEmpty(mouseSemantic))
        {
            foreach (var pair in snapshot.MouseState)
            {
                if (pair.Value.IsPressed
                    && string.Equals(pair.Key.SemanticId, mouseSemantic, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        var semanticId = VirtualControlCatalog.PhysicalInputIdForKey(key);
        if (snapshot.TryGetKeyboardValue(semanticId, out var value) && value.IsPressed)
        {
            return true;
        }

        foreach (var pair in snapshot.KeyboardState)
        {
            if (pair.Value.IsPressed && pair.Key.NativeCode == (int)key)
            {
                return true;
            }
        }

        return false;
    }
}

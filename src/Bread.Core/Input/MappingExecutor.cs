namespace Bread.Core.Input;

using System.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Emulation;

/// <summary>
/// The active outputs produced by <see cref="MappingExecutor"/> for one input snapshot.
/// </summary>
public sealed class MappingExecutionResult
{
    public MappingExecutionResult(
        IReadOnlyCollection<uint> buttons,
        int dpad,
        IReadOnlyDictionary<uint, byte> triggers,
        IReadOnlyCollection<InputKey> keyboardKeys,
        IReadOnlyCollection<string> activatedMappingIds)
    {
        Buttons = buttons;
        Dpad = dpad;
        Triggers = triggers;
        KeyboardKeys = keyboardKeys;
        ActivatedMappingIds = activatedMappingIds;
    }

    public IReadOnlyCollection<uint> Buttons { get; }

    public int Dpad { get; }

    public IReadOnlyDictionary<uint, byte> Triggers { get; }

    public IReadOnlyCollection<InputKey> KeyboardKeys { get; }

    public IReadOnlyCollection<string> ActivatedMappingIds { get; }
}

/// <summary>
/// Executes a <see cref="MappingProfile"/> against normalized physical input snapshots,
/// driving a virtual gamepad (keyboard-to-gamepad mappings) and a keyboard output sink
/// (gamepad-to-keyboard mappings).
/// </summary>
/// <remarks>
/// Pure with respect to the outside world: outputs are only written through the supplied
/// <see cref="IVirtualGamepad"/> and <see cref="IKeyboardOutput"/> abstractions, so the
/// engine is fully testable without hardware or UI.
/// </remarks>
public sealed class MappingExecutor
{
    private static readonly Dictionary<string, XboxButton> ButtonBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.FaceSouth"] = XboxButton.A,
        ["Pad.FaceEast"] = XboxButton.B,
        ["Pad.FaceWest"] = XboxButton.X,
        ["Pad.FaceNorth"] = XboxButton.Y,
        ["Pad.LeftShoulder"] = XboxButton.LeftBumper,
        ["Pad.RightShoulder"] = XboxButton.RightBumper,
        ["Pad.MenuBack"] = XboxButton.Back,
        ["Pad.MenuStart"] = XboxButton.Start,
        ["Pad.SystemGuide"] = XboxButton.Guide,
        ["Pad.LeftStickClick"] = XboxButton.LeftThumb,
        ["Pad.RightStickClick"] = XboxButton.RightThumb,
    };

    private static readonly Dictionary<string, XboxDpadDirection> DpadBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.DPadUp"] = XboxDpadDirection.Up,
        ["Pad.DPadDown"] = XboxDpadDirection.Down,
        ["Pad.DPadLeft"] = XboxDpadDirection.Left,
        ["Pad.DPadRight"] = XboxDpadDirection.Right,
    };

    private static readonly Dictionary<string, XboxTrigger> TriggerBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.LeftTrigger"] = XboxTrigger.Left,
        ["Pad.RightTrigger"] = XboxTrigger.Right,
    };

    private static readonly Dictionary<string, string> SemanticByLabel = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = "Pad.FaceSouth",
        ["×"] = "Pad.FaceSouth",
        ["B"] = "Pad.FaceEast",
        ["○"] = "Pad.FaceEast",
        ["X"] = "Pad.FaceWest",
        ["□"] = "Pad.FaceWest",
        ["Y"] = "Pad.FaceNorth",
        ["△"] = "Pad.FaceNorth",
        ["LB"] = "Pad.LeftShoulder",
        ["L1"] = "Pad.LeftShoulder",
        ["RB"] = "Pad.RightShoulder",
        ["R1"] = "Pad.RightShoulder",
        ["LT"] = "Pad.LeftTrigger",
        ["L2"] = "Pad.LeftTrigger",
        ["RT"] = "Pad.RightTrigger",
        ["R2"] = "Pad.RightTrigger",
        ["View"] = "Pad.MenuBack",
        ["Create"] = "Pad.MenuBack",
        ["Menu"] = "Pad.MenuStart",
        ["Options"] = "Pad.MenuStart",
        ["Xbox"] = "Pad.SystemGuide",
        ["PS"] = "Pad.SystemGuide",
        ["LS"] = "Pad.LeftStickClick",
        ["L3 Click"] = "Pad.LeftStickClick",
        ["RS"] = "Pad.RightStickClick",
        ["R3 Click"] = "Pad.RightStickClick",
        ["D-pad Up"] = "Pad.DPadUp",
        ["▲"] = "Pad.DPadUp",
        ["D-pad Down"] = "Pad.DPadDown",
        ["▼"] = "Pad.DPadDown",
        ["D-pad Left"] = "Pad.DPadLeft",
        ["◀"] = "Pad.DPadLeft",
        ["D-pad Right"] = "Pad.DPadRight",
        ["▶"] = "Pad.DPadRight",
    };

    private readonly MappingProfile _profile;
    private readonly HashSet<uint> _activeButtons = new();
    private readonly Dictionary<uint, byte> _activeTriggers = new();
    private readonly HashSet<InputKey> _activeKeys = new();
    private int _activeDpad;

    public MappingExecutor(MappingProfile profile)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
    }

    /// <summary>
    /// Evaluates all enabled mappings against <paramref name="snapshot"/>, applies changed
    /// outputs to the sinks and returns the active output state.
    /// </summary>
    public MappingExecutionResult Apply(
        InputSnapshot snapshot,
        IVirtualGamepad? gamepad = null,
        IKeyboardOutput? keyboardOutput = null)
    {
        var buttons = new HashSet<uint>();
        var triggers = new Dictionary<uint, byte>();
        var keys = new HashSet<InputKey>();
        var activated = new HashSet<string>(StringComparer.Ordinal);
        var dpad = 0;

        foreach (var mapping in _profile.Mappings)
        {
            if (!mapping.Enabled)
            {
                continue;
            }

            if (!IsSourceActive(mapping.SourceInputId, snapshot, out var analogValue))
            {
                continue;
            }

            if (mapping.Direction == MappingDirection.KeyboardToGamepad)
            {
                var semanticId = ResolveTargetSemantic(mapping.TargetAction);
                if (semanticId is null)
                {
                    continue;
                }

                if (ButtonBySemantic.TryGetValue(semanticId, out var button))
                {
                    buttons.Add((uint)button);
                    activated.Add(mapping.MappingId);
                }
                else if (DpadBySemantic.TryGetValue(semanticId, out var direction))
                {
                    dpad |= (int)direction;
                    activated.Add(mapping.MappingId);
                }
                else if (TriggerBySemantic.TryGetValue(semanticId, out var trigger))
                {
                    var triggerValue = ResolveTriggerValue(mapping.SourceInputId, analogValue);
                    var triggerId = (uint)trigger;
                    if (!triggers.TryGetValue(triggerId, out var existing) || triggerValue > existing)
                    {
                        triggers[triggerId] = triggerValue;
                    }

                    activated.Add(mapping.MappingId);
                }
            }
            else
            {
                if (mapping.TargetAction.Type == TargetActionType.KeyboardKey
                    && mapping.TargetAction.ControlId is > 0 and <= ushort.MaxValue)
                {
                    keys.Add((InputKey)(ushort)mapping.TargetAction.ControlId);
                    activated.Add(mapping.MappingId);
                }
            }

            mapping.LastActivatedAt = Stopwatch.GetTimestamp();
        }

        if (gamepad is not null)
        {
            ApplyGamepadDiff(gamepad, buttons, dpad, triggers);
        }

        if (keyboardOutput is not null)
        {
            ApplyKeyboardDiff(keyboardOutput, keys);
        }

        _activeButtons.Clear();
        _activeButtons.UnionWith(buttons);
        _activeTriggers.Clear();
        foreach (var pair in triggers)
        {
            _activeTriggers[pair.Key] = pair.Value;
        }

        _activeDpad = dpad;
        _activeKeys.Clear();
        _activeKeys.UnionWith(keys);

        return new MappingExecutionResult(
            buttons.ToList(),
            dpad,
            new Dictionary<uint, byte>(triggers),
            keys.ToList(),
            activated.ToList());
    }

    /// <summary>
    /// Releases every output previously produced by this executor.
    /// </summary>
    public void Reset(IVirtualGamepad? gamepad = null, IKeyboardOutput? keyboardOutput = null)
    {
        if (gamepad is not null)
        {
            ApplyGamepadDiff(gamepad, new HashSet<uint>(), 0, new Dictionary<uint, byte>());
        }

        if (keyboardOutput is not null)
        {
            ApplyKeyboardDiff(keyboardOutput, new HashSet<InputKey>());
        }

        _activeButtons.Clear();
        _activeTriggers.Clear();
        _activeDpad = 0;
        _activeKeys.Clear();
    }

    private void ApplyGamepadDiff(
        IVirtualGamepad gamepad,
        HashSet<uint> buttons,
        int dpad,
        Dictionary<uint, byte> triggers)
    {
        foreach (var oldButton in _activeButtons)
        {
            if (!buttons.Contains(oldButton))
            {
                gamepad.SetButtonState(oldButton, false);
            }
        }

        foreach (var button in buttons)
        {
            if (!_activeButtons.Contains(button))
            {
                gamepad.SetButtonState(button, true);
            }
        }

        foreach (var oldTrigger in _activeTriggers)
        {
            if (!triggers.TryGetValue(oldTrigger.Key, out var value))
            {
                gamepad.SetTriggerState(oldTrigger.Key, 0);
            }
            else if (oldTrigger.Value != value)
            {
                gamepad.SetTriggerState(oldTrigger.Key, value);
            }
        }

        foreach (var trigger in triggers)
        {
            if (!_activeTriggers.TryGetValue(trigger.Key, out var oldValue))
            {
                gamepad.SetTriggerState(trigger.Key, trigger.Value);
            }
            else if (oldValue != trigger.Value)
            {
                gamepad.SetTriggerState(trigger.Key, trigger.Value);
            }
        }

        if (_activeDpad != dpad)
        {
            gamepad.SetDpadState(dpad);
        }
    }

    private void ApplyKeyboardDiff(IKeyboardOutput keyboardOutput, HashSet<InputKey> keys)
    {
        foreach (var oldKey in _activeKeys)
        {
            if (!keys.Contains(oldKey))
            {
                keyboardOutput.SetKeyState(oldKey, false);
            }
        }

        foreach (var key in keys)
        {
            if (!_activeKeys.Contains(key))
            {
                keyboardOutput.SetKeyState(key, true);
            }
        }
    }

    private static bool IsSourceActive(PhysicalInputId source, InputSnapshot snapshot, out double analogValue)
    {
        analogValue = 0;
        if (source.InputKind == InputKind.Key)
        {
            var key = ResolveSourceKey(source);
            foreach (var pair in snapshot.KeyboardState)
            {
                if (!pair.Value.IsPressed)
                {
                    continue;
                }

                var matchesSemantic = !string.IsNullOrEmpty(source.SemanticId)
                    && string.Equals(pair.Key.SemanticId, source.SemanticId, StringComparison.OrdinalIgnoreCase);
                var matchesKeySemantic = key != InputKey.None
                    && string.Equals(pair.Key.SemanticId, $"Key.{key}", StringComparison.OrdinalIgnoreCase);
                var matchesNative = key != InputKey.None
                    && pair.Key.NativeCode == (int)key
                    && string.Equals(pair.Key.DeviceId, source.DeviceId, StringComparison.OrdinalIgnoreCase);

                if (matchesSemantic || matchesKeySemantic || matchesNative)
                {
                    analogValue = pair.Value.AnalogValue;
                    return true;
                }
            }

            if (key != InputKey.None)
            {
                var direct = new PhysicalInputId(source.DeviceId, InputKind.Key, (int)key, $"Key.{key}");
                if (snapshot.KeyboardState.TryGetValue(direct, out var directValue) && directValue.IsPressed)
                {
                    analogValue = directValue.AnalogValue;
                    return true;
                }
            }

            return false;
        }

        if (!string.IsNullOrEmpty(source.SemanticId)
            && snapshot.TryGetGamepadValue(source.SemanticId, out var gamepadValue)
            && gamepadValue.IsPressed)
        {
            analogValue = gamepadValue.AnalogValue;
            return true;
        }

        if (snapshot.GamepadState.TryGetValue(source, out var exactValue) && exactValue.IsPressed)
        {
            analogValue = exactValue.AnalogValue;
            return true;
        }

        foreach (var pair in snapshot.GamepadState)
        {
            if (pair.Value.IsPressed && pair.Key.NativeCode == source.NativeCode)
            {
                analogValue = pair.Value.AnalogValue;
                return true;
            }
        }

        return false;
    }

    private static InputKey ResolveSourceKey(PhysicalInputId source)
    {
        const string prefix = "Key.";
        if (source.SemanticId is { } semantic && semantic.StartsWith(prefix, StringComparison.Ordinal))
        {
            if (Enum.TryParse<InputKey>(semantic[prefix.Length..], ignoreCase: true, out var parsed))
            {
                return parsed;
            }
        }

        if (source.NativeCode is > 0 and <= ushort.MaxValue)
        {
            return (InputKey)(ushort)source.NativeCode;
        }

        return InputKey.None;
    }

    private static string? ResolveTargetSemantic(TargetAction action)
    {
        if (!string.IsNullOrWhiteSpace(action.SemanticId))
        {
            return action.SemanticId;
        }

        if (!string.IsNullOrWhiteSpace(action.Label)
            && SemanticByLabel.TryGetValue(action.Label.Trim(), out var semantic))
        {
            return semantic;
        }

        return null;
    }

    private static byte ResolveTriggerValue(PhysicalInputId source, double analogValue)
    {
        if (source.InputKind == InputKind.Key)
        {
            return byte.MaxValue;
        }

        if (analogValue <= 0)
        {
            return byte.MaxValue;
        }

        return (byte)Math.Clamp(Math.Round(analogValue * byte.MaxValue), 0, byte.MaxValue);
    }
}

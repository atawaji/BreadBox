namespace Bread.Core.Input;

using System.Diagnostics;
using Bread.Core.Analog;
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
        IReadOnlyCollection<string> activatedMappingIds,
        IReadOnlyDictionary<uint, short>? axes = null)
    {
        Buttons = buttons;
        Dpad = dpad;
        Triggers = triggers;
        KeyboardKeys = keyboardKeys;
        ActivatedMappingIds = activatedMappingIds;
        Axes = axes ?? new Dictionary<uint, short>();
    }

    public IReadOnlyCollection<uint> Buttons { get; }

    public int Dpad { get; }

    public IReadOnlyDictionary<uint, byte> Triggers { get; }

    public IReadOnlyDictionary<uint, short> Axes { get; }

    public IReadOnlyCollection<InputKey> KeyboardKeys { get; }

    public IReadOnlyCollection<string> ActivatedMappingIds { get; }
}

/// <summary>
/// Executes a <see cref="MappingProfile"/> against normalized physical input snapshots,
/// driving a virtual gamepad (keyboard-to-gamepad mappings) and a keyboard output sink
/// (gamepad-to-keyboard mappings).
/// </summary>
/// <remarks>
/// Pure with respect to the outside world: outputs are only written through a supplied
/// <see cref="ControllerOutputService"/> (or the <see cref="IVirtualGamepad"/> test
/// overload) and <see cref="IKeyboardOutput"/> abstraction, so the engine is fully
/// testable without hardware or UI. All public operations are thread-safe.
/// </remarks>
public sealed class MappingExecutor
{
    private MappingProfile _profile;
    private IReadOnlyList<InputMapping>? _contextMappings;
    private string _activeContextId = MappingContextResolution.BaseContextId;
    private readonly object _sync = new();
    private readonly Dictionary<IVirtualGamepad, ControllerOutputService> _implicitOutputs =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<uint> _activeButtons = new();
    private readonly Dictionary<uint, byte> _activeTriggers = new();
    private readonly Dictionary<uint, short> _activeAxes = new();
    private readonly HashSet<InputKey> _activeKeys = new();
    private readonly HashSet<string> _activeRotations = new(StringComparer.Ordinal);
    private int _activeDpad;

    public MappingExecutor(MappingProfile profile)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
    }

    /// <summary>Gets the profile currently evaluated by this executor.</summary>
    public MappingProfile Profile
    {
        get
        {
            lock (_sync)
            {
                return _profile;
            }
        }
    }

    /// <summary>
    /// Swaps the evaluated profile for a new editing target. Active output state is tracked
    /// against the previous profile, so callers must reset the sink before or after swapping.
    /// </summary>
    public void SetProfile(MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_sync)
        {
            _profile = profile;
            _contextMappings = null;
            _activeContextId = MappingContextResolution.BaseContextId;
            _activeRotations.Clear();
        }
    }

    /// <summary>Gets the active mapping context id (or <c>base</c>).</summary>
    public string ActiveContextId
    {
        get
        {
            lock (_sync)
            {
                return _activeContextId;
            }
        }
    }

    /// <summary>
    /// Applies a resolved context layer. The mapping set replaces the base mappings for the
    /// next evaluation; the output diff releases any button, trigger, axis, key or rotation
    /// that the new context no longer produces, so switching contexts cannot leave stale
    /// controller state behind. Rejects duplicate sources to keep controller state unambiguous.
    /// </summary>
    public void ApplyContext(MappingContextResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        lock (_sync)
        {
            var seen = new HashSet<InputMappingSource>();
            foreach (var mapping in resolution.EffectiveMappings)
            {
                if (!seen.Add(new InputMappingSource(mapping.SourceInputId)))
                {
                    throw new InvalidOperationException(
                        $"Context resolution for '{resolution.ActiveContextId}' contains duplicate source {mapping.SourceInputId}.");
                }
            }

            _activeContextId = resolution.ActiveContextId;
            _contextMappings = resolution.IsBaseContext ? null : resolution.EffectiveMappings.ToList();
            _activeRotations.Clear();
        }
    }

    /// <summary>Restores the profile's base mapping set as the evaluated context.</summary>
    public void RestoreBaseContext()
    {
        lock (_sync)
        {
            _activeContextId = MappingContextResolution.BaseContextId;
            _contextMappings = null;
            _activeRotations.Clear();
        }
    }

    /// <summary>
    /// Evaluates all enabled mappings against <paramref name="snapshot"/>, applies changed
    /// outputs to the sinks and returns the active output state.
    /// </summary>
    public MappingExecutionResult Apply(
        InputSnapshot snapshot,
        IVirtualGamepad? gamepad = null,
        IKeyboardOutput? keyboardOutput = null,
        IAnalogOutputSink? analogSink = null,
        Func<bool, byte, byte>? triggerCalibration = null,
        IFullRotationSink? fullRotationSink = null,
        long timestampTicks = 0)
    {
        lock (_sync)
        {
            var timestamp = ResolveTimestamp(snapshot, timestampTicks);
            var evaluation = Evaluate(snapshot, timestamp);
            ApplyTriggerCalibration(evaluation, triggerCalibration);
            var result = evaluation.ToResult();
            if (gamepad is not null)
            {
                var output = GetOrCreateImplicitOutput(gamepad);
                ApplyServiceDiff(output, evaluation, skipAxes: analogSink is not null);
            }

            if (keyboardOutput is not null)
            {
                ApplyKeyboardDiff(keyboardOutput, evaluation.Keys);
            }

            if (analogSink is not null)
            {
                SubmitAnalogSources(analogSink, result, timestamp);
            }

            ApplyRotationEdges(evaluation, fullRotationSink, timestamp);
            CommitActiveState(evaluation);
            return result;
        }
    }

    /// <summary>
    /// Evaluates all enabled mappings against <paramref name="snapshot"/> and publishes the
    /// result as the visual-profile contribution to <paramref name="output"/>.
    /// </summary>
    public MappingExecutionResult Apply(
        InputSnapshot snapshot,
        ControllerOutputService output,
        IKeyboardOutput? keyboardOutput = null,
        IAnalogOutputSink? analogSink = null,
        Func<bool, byte, byte>? triggerCalibration = null,
        IFullRotationSink? fullRotationSink = null,
        long timestampTicks = 0,
        string contributor = ControllerOutputService.VisualProfileContributor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            var timestamp = ResolveTimestamp(snapshot, timestampTicks);
            var evaluation = Evaluate(snapshot, timestamp);
            ApplyTriggerCalibration(evaluation, triggerCalibration);
            var result = evaluation.ToResult();
            ApplyServiceDiff(output, evaluation, skipAxes: analogSink is not null, contributor: contributor);
            if (keyboardOutput is not null)
            {
                ApplyKeyboardDiff(keyboardOutput, evaluation.Keys);
            }

            if (analogSink is not null)
            {
                SubmitAnalogSources(analogSink, result, timestamp);
            }

            ApplyRotationEdges(evaluation, fullRotationSink, timestamp);
            CommitActiveState(evaluation);
            return result;
        }
    }

    /// <summary>
    /// Releases every output previously produced by this executor.
    /// </summary>
    public void Reset(IVirtualGamepad? gamepad = null, IKeyboardOutput? keyboardOutput = null)
    {
        lock (_sync)
        {
            if (gamepad is not null)
            {
                if (_implicitOutputs.TryGetValue(gamepad, out var output))
                {
                    ApplyServiceDiff(output, Evaluation.Empty);
                }
                else
                {
                    ApplyGamepadDiff(
                        gamepad,
                        new HashSet<uint>(),
                        0,
                        new Dictionary<uint, byte>(),
                        new Dictionary<uint, short>());
                }
            }

            if (keyboardOutput is not null)
            {
                ApplyKeyboardDiff(keyboardOutput, new HashSet<InputKey>());
            }

            ClearActiveState();
            _contextMappings = null;
            _activeContextId = MappingContextResolution.BaseContextId;
        }
    }

    /// <summary>
    /// Releases the visual-profile contribution previously published to
    /// <paramref name="output"/>.
    /// </summary>
    public void Reset(
        ControllerOutputService output,
        IKeyboardOutput? keyboardOutput = null,
        string contributor = ControllerOutputService.VisualProfileContributor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            ApplyServiceDiff(output, Evaluation.Empty, contributor: contributor);
            if (keyboardOutput is not null)
            {
                ApplyKeyboardDiff(keyboardOutput, new HashSet<InputKey>());
            }

            ClearActiveState();
            _contextMappings = null;
            _activeContextId = MappingContextResolution.BaseContextId;
        }
    }

    private Evaluation Evaluate(InputSnapshot snapshot, long timestampTicks)
    {
        var evaluation = new Evaluation();
        var timestamp = timestampTicks;
        var mappings = _contextMappings ?? _profile.Mappings;

        foreach (var mapping in mappings)
        {
            if (!mapping.Enabled)
            {
                continue;
            }

            // Relative mouse movement is owned by AnalogControlRuntime so the single stick
            // writer is not contended by both the executor and the mouse-to-stick processor.
            if (mapping.Direction == MappingDirection.MouseToGamepad
                && MouseControls.IsMovementSource(mapping.SourceInputId))
            {
                continue;
            }

            if (!IsSourceActive(mapping.SourceInputId, snapshot, out var analogValue))
            {
                continue;
            }

            if (mapping.Direction is MappingDirection.KeyboardToGamepad or MappingDirection.MouseToGamepad)
            {
                if (!MappingTargetSemantics.TryResolve(mapping.TargetAction, out var target))
                {
                    continue;
                }

                switch (target.Kind)
                {
                    case ResolvedTargetKind.Button:
                        evaluation.Buttons.Add(target.ControlId);
                        break;

                    case ResolvedTargetKind.Dpad:
                        evaluation.Dpad |= (int)target.ControlId;
                        break;

                    case ResolvedTargetKind.Trigger:
                    {
                        var triggerValue = ResolveTriggerValue(mapping.SourceInputId, analogValue);
                        evaluation.SelectTrigger(
                            target.ControlId,
                            triggerValue,
                            mapping.Priority,
                            mapping.MappingId);
                        break;
                    }

                    case ResolvedTargetKind.Axis:
                    {
                        var axisValue = ResolveAxisValue(mapping.SourceInputId, analogValue);
                        if (mapping.TargetAction.AxisInversion)
                        {
                            axisValue = (short)Math.Clamp(-(int)axisValue, short.MinValue, short.MaxValue);
                        }

                        evaluation.SelectAxis(
                            target.ControlId,
                            axisValue,
                            mapping.Priority,
                            mapping.MappingId);
                        break;
                    }

                    case ResolvedTargetKind.Rotation:
                        evaluation.Rotations[mapping.MappingId] = target.ControlId;
                        break;

                    default:
                        continue;
                }

                evaluation.Activated.Add(mapping.MappingId);
            }
            else
            {
                if (mapping.TargetAction.Type == TargetActionType.KeyboardKey
                    && mapping.TargetAction.ControlId is > 0 and <= ushort.MaxValue)
                {
                    evaluation.Keys.Add((InputKey)(ushort)mapping.TargetAction.ControlId);
                    evaluation.Activated.Add(mapping.MappingId);
                }
            }

            mapping.MarkActivated(timestamp);
        }

        evaluation.Seal();
        return evaluation;
    }

    private static long ResolveTimestamp(InputSnapshot snapshot, long explicitTimestampTicks)
    {
        if (explicitTimestampTicks > 0)
        {
            return explicitTimestampTicks;
        }

        return snapshot.TimestampTicks > 0 ? snapshot.TimestampTicks : Stopwatch.GetTimestamp();
    }

    private static void ApplyTriggerCalibration(Evaluation evaluation, Func<bool, byte, byte>? triggerCalibration)
    {
        if (triggerCalibration is null || evaluation.Triggers.Count == 0)
        {
            return;
        }

        foreach (var key in evaluation.Triggers.Keys.ToList())
        {
            evaluation.Triggers[key] = triggerCalibration(key == (uint)XboxTrigger.Right, evaluation.Triggers[key]);
        }
    }

    private static void SubmitAnalogSources(IAnalogOutputSink sink, MappingExecutionResult result, long timestampTicks)
    {
        double leftX = NormalizeAxis(result.Axes, XboxAxis.X);
        double leftY = NormalizeAxis(result.Axes, XboxAxis.Y);
        double rightX = NormalizeAxis(result.Axes, XboxAxis.Rx);
        double rightY = NormalizeAxis(result.Axes, XboxAxis.Ry);

        sink.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, leftX, leftY, leftX != 0 || leftY != 0, timestampTicks);
        sink.SubmitSource(AnalogStickId.Right, AnalogSourceKind.Keyboard, rightX, rightY, rightX != 0 || rightY != 0, timestampTicks);
    }

    private static double NormalizeAxis(IReadOnlyDictionary<uint, short> axes, XboxAxis axis)
    {
        if (!axes.TryGetValue((uint)axis, out var raw) || raw == 0)
        {
            return 0;
        }

        return raw > 0 ? raw / (double)short.MaxValue : raw / (double)-short.MinValue;
    }

    private void ApplyServiceDiff(ControllerOutputService output, Evaluation evaluation, bool skipAxes = false, string contributor = ControllerOutputService.VisualProfileContributor)
    {
        foreach (var oldButton in _activeButtons)
        {
            if (!evaluation.Buttons.Contains(oldButton))
            {
                output.SetButton(contributor, oldButton, false);
            }
        }

        foreach (var button in evaluation.Buttons)
        {
            if (!_activeButtons.Contains(button))
            {
                output.SetButton(contributor, button, true);
            }
        }

        foreach (var oldTrigger in _activeTriggers)
        {
            if (!evaluation.Triggers.TryGetValue(oldTrigger.Key, out var value))
            {
                output.SetTrigger(contributor, oldTrigger.Key, 0);
            }
            else if (oldTrigger.Value != value)
            {
                output.SetTrigger(contributor, oldTrigger.Key, value);
            }
        }

        foreach (var trigger in evaluation.Triggers)
        {
            if (!_activeTriggers.TryGetValue(trigger.Key, out var oldValue))
            {
                output.SetTrigger(contributor, trigger.Key, trigger.Value);
            }
            else if (oldValue != trigger.Value)
            {
                output.SetTrigger(contributor, trigger.Key, trigger.Value);
            }
        }

        if (!skipAxes)
        {
            foreach (var oldAxis in _activeAxes)
            {
                if (!evaluation.Axes.TryGetValue(oldAxis.Key, out var value))
                {
                    output.SetAxis(contributor, oldAxis.Key, 0);
                }
                else if (oldAxis.Value != value)
                {
                    output.SetAxis(contributor, oldAxis.Key, value);
                }
            }

            foreach (var axis in evaluation.Axes)
            {
                if (!_activeAxes.TryGetValue(axis.Key, out var oldValue))
                {
                    output.SetAxis(contributor, axis.Key, axis.Value);
                }
                else if (oldValue != axis.Value)
                {
                    output.SetAxis(contributor, axis.Key, axis.Value);
                }
            }
        }

        if (_activeDpad != evaluation.Dpad)
        {
            output.SetDpadMask(contributor, evaluation.Dpad);
        }
    }

    private void ApplyGamepadDiff(
        IVirtualGamepad gamepad,
        HashSet<uint> buttons,
        int dpad,
        Dictionary<uint, byte> triggers,
        Dictionary<uint, short> axes)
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

        foreach (var oldAxis in _activeAxes)
        {
            if (!axes.TryGetValue(oldAxis.Key, out var value))
            {
                gamepad.SetAxisState(oldAxis.Key, (short)XboxAxisPosition.Center);
            }
            else if (oldAxis.Value != value)
            {
                gamepad.SetAxisState(oldAxis.Key, value);
            }
        }

        foreach (var axis in axes)
        {
            if (!_activeAxes.TryGetValue(axis.Key, out var oldValue))
            {
                gamepad.SetAxisState(axis.Key, axis.Value);
            }
            else if (oldValue != axis.Value)
            {
                gamepad.SetAxisState(axis.Key, axis.Value);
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

    private void ApplyRotationEdges(Evaluation evaluation, IFullRotationSink? sink, long timestampTicks)
    {
        if (sink is not null && evaluation.Rotations.Count > 0)
        {
            HashSet<uint>? triggered = null;
            foreach (var pair in evaluation.Rotations)
            {
                if (_activeRotations.Contains(pair.Key))
                {
                    continue;
                }

                triggered ??= new HashSet<uint>();
                if (!triggered.Add(pair.Value))
                {
                    continue;
                }

                if (MappingTargetSemantics.TryDecodeRotation(pair.Value, out var stick, out var direction))
                {
                    sink.TriggerFullRotation(stick, direction, timestampTicks);
                }
            }
        }

        _activeRotations.Clear();
        foreach (var mappingId in evaluation.Rotations.Keys)
        {
            _activeRotations.Add(mappingId);
        }
    }

    private void CommitActiveState(Evaluation evaluation)
    {
        _activeButtons.Clear();
        _activeButtons.UnionWith(evaluation.Buttons);
        _activeTriggers.Clear();
        foreach (var pair in evaluation.Triggers)
        {
            _activeTriggers[pair.Key] = pair.Value;
        }

        _activeAxes.Clear();
        foreach (var pair in evaluation.Axes)
        {
            _activeAxes[pair.Key] = pair.Value;
        }

        _activeDpad = evaluation.Dpad;
        _activeKeys.Clear();
        _activeKeys.UnionWith(evaluation.Keys);
    }

    private void ClearActiveState()
    {
        _activeButtons.Clear();
        _activeTriggers.Clear();
        _activeAxes.Clear();
        _activeDpad = 0;
        _activeKeys.Clear();
        _activeRotations.Clear();
    }

    private ControllerOutputService GetOrCreateImplicitOutput(IVirtualGamepad gamepad)
    {
        if (!_implicitOutputs.TryGetValue(gamepad, out var output))
        {
            output = new ControllerOutputService(gamepad);
            _implicitOutputs[gamepad] = output;
        }

        return output;
    }

    private static bool IsSourceActive(PhysicalInputId source, InputSnapshot snapshot, out double analogValue)
    {
        analogValue = 0;
        if (MouseControls.IsMouseDevice(source.DeviceId))
        {
            if (snapshot.TryGetMouseValue(source.DeviceId, source.SemanticId, out var mouseValue)
                && mouseValue.IsPressed)
            {
                analogValue = mouseValue.AnalogValue;
                return true;
            }

            if (snapshot.MouseState.TryGetValue(source, out var exactMouse) && exactMouse.IsPressed)
            {
                analogValue = exactMouse.AnalogValue;
                return true;
            }

            return false;
        }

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

    private static bool IsDiscreteMouseSource(PhysicalInputId source) =>
        MouseControls.IsMouseDevice(source.DeviceId) && !MouseControls.IsMovementSource(source);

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

    private static byte ResolveTriggerValue(PhysicalInputId source, double analogValue)
    {
        if (source.InputKind == InputKind.Key || IsDiscreteMouseSource(source))
        {
            return byte.MaxValue;
        }

        if (analogValue <= 0)
        {
            return byte.MaxValue;
        }

        return (byte)Math.Clamp(Math.Round(analogValue * byte.MaxValue), 0, byte.MaxValue);
    }

    private static short ResolveAxisValue(PhysicalInputId source, double analogValue)
    {
        if (source.InputKind == InputKind.Key || IsDiscreteMouseSource(source))
        {
            return (short)XboxAxisPosition.Max;
        }

        var clamped = Math.Clamp(analogValue, -1.0, 1.0);
        return (short)Math.Clamp(
            Math.Round(clamped * (clamped < 0 ? -short.MinValue : short.MaxValue)),
            short.MinValue,
            short.MaxValue);
    }

    private readonly record struct InputMappingSource(PhysicalInputId Source)
    {
        public bool Equals(InputMappingSource other) =>
            string.Equals(Source.DeviceId, other.Source.DeviceId, StringComparison.OrdinalIgnoreCase)
            && Source.InputKind == other.Source.InputKind
            && Source.NativeCode == other.Source.NativeCode
            && Source.SubIndex == other.Source.SubIndex
            && string.Equals(Source.SemanticId ?? string.Empty, other.Source.SemanticId ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        public override int GetHashCode() => HashCode.Combine(
            (Source.DeviceId ?? string.Empty).ToLowerInvariant(),
            Source.InputKind,
            Source.NativeCode,
            (Source.SemanticId ?? string.Empty).ToLowerInvariant(),
            Source.SubIndex);
    }

    private sealed class Evaluation
    {
        public static readonly Evaluation Empty = CreateEmpty();

        private readonly Dictionary<uint, Candidate<byte>> _triggerCandidates = new();
        private readonly Dictionary<uint, Candidate<short>> _axisCandidates = new();

        public HashSet<uint> Buttons { get; } = new();

        public Dictionary<uint, byte> Triggers { get; private set; } = new();

        public Dictionary<uint, short> Axes { get; private set; } = new();

        public HashSet<InputKey> Keys { get; } = new();

        public Dictionary<string, uint> Rotations { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Activated { get; } = new(StringComparer.Ordinal);

        public int Dpad { get; set; }

        public void SelectTrigger(uint controlId, byte value, int priority, string mappingId)
        {
            if (!_triggerCandidates.TryGetValue(controlId, out var current)
                || IsBetter(priority, value, mappingId, current))
            {
                _triggerCandidates[controlId] = new Candidate<byte>(value, priority, mappingId);
            }
        }

        public void SelectAxis(uint controlId, short value, int priority, string mappingId)
        {
            if (!_axisCandidates.TryGetValue(controlId, out var current)
                || IsBetter(priority, Math.Abs((int)value), mappingId, current))
            {
                _axisCandidates[controlId] = new Candidate<short>(value, priority, mappingId);
            }
        }

        public void Seal()
        {
            Triggers = _triggerCandidates.ToDictionary(pair => pair.Key, pair => pair.Value.Value);
            Axes = _axisCandidates.ToDictionary(pair => pair.Key, pair => pair.Value.Value);
        }

        public MappingExecutionResult ToResult() =>
            new(
                Buttons.ToList(),
                Dpad,
                new Dictionary<uint, byte>(Triggers),
                Keys.ToList(),
                Activated.ToList(),
                new Dictionary<uint, short>(Axes));

        private static Evaluation CreateEmpty()
        {
            var empty = new Evaluation();
            empty.Seal();
            return empty;
        }

        private static bool IsBetter<TCandidate>(
            int priority,
            int magnitude,
            string mappingId,
            Candidate<TCandidate> current)
        {
            if (priority != current.Priority)
            {
                return priority > current.Priority;
            }

            var currentMagnitude = Math.Abs(Convert.ToInt32(current.Value));
            if (magnitude != currentMagnitude)
            {
                return magnitude > currentMagnitude;
            }

            return string.CompareOrdinal(mappingId, current.MappingId) < 0;
        }

        private readonly record struct Candidate<T>(T Value, int Priority, string MappingId);
    }
}

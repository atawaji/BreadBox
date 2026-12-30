namespace Bread.Core.Emulation;

using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// The single authoritative owner of one <see cref="IVirtualGamepad"/>.
/// </summary>
/// <remarks>
/// <para>Every subsystem that wants to drive a virtual controller (preset translation,
/// visual mapping profiles, macros and the output test pattern) publishes its desired
/// state as a named <em>contributor</em> instead of writing to the gamepad directly.
/// The service merges all contributors deterministically and writes only changed
/// values to the underlying device:</para>
/// <list type="bullet">
///   <item><description>Buttons and D-pad directions are logical ORs: releasing one
///   contributor never releases a control still held by another.</description></item>
///   <item><description>Triggers use the highest value among contributors.</description></item>
///   <item><description>Axes use the value with the largest absolute magnitude; ties
///   are broken by contributor priority and then by ordinal contributor name.</description></item>
/// </list>
/// <para>This class is thread-safe. It does not plug/unplug the gamepad; that lifecycle
/// remains owned by <see cref="EmulationManager"/>.</para>
/// </remarks>
public sealed class ControllerOutputService
{
    /// <summary>Contributor identifier used by the preset translation pipeline.</summary>
    public const string PresetContributor = "preset";

    /// <summary>Contributor identifier used by preset toggles.</summary>
    public const string PresetToggleContributor = "preset.toggle";

    /// <summary>Contributor identifier used by preset macros.</summary>
    public const string PresetMacroContributor = "preset.macro";

    /// <summary>Prefix shared by every preset-owned contributor.</summary>
    public const string PresetContributorPrefix = "preset";

    /// <summary>Contributor identifier used by the visual mapping profile executor.</summary>
    public const string VisualProfileContributor = "visual-profile";

    /// <summary>Contributor identifier used by controller output tests.</summary>
    public const string OutputTestContributor = "output-test";

    /// <summary>Contributor identifier used by physical gamepad passthrough.</summary>
    public const string GamepadPassthroughContributor = "gamepad-passthrough";

    /// <summary>
    /// Prefix shared by every integration-owned contributor (for example
    /// <c>integration:aim-assist</c>). Integrations have the lowest axis tie priority so a
    /// local contributor with the same magnitude always wins a tie.
    /// </summary>
    public const string IntegrationContributorPrefix = "integration:";

    private readonly IVirtualGamepad _gamepad;
    private readonly object _sync = new();
    private readonly Dictionary<string, ContributorState> _contributors = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, bool> _buttons = new();
    private readonly Dictionary<uint, byte> _triggers = new();
    private readonly Dictionary<uint, short> _axes = new();
    private int _dpad;

    public ControllerOutputService(IVirtualGamepad gamepad)
    {
        _gamepad = gamepad ?? throw new ArgumentNullException(nameof(gamepad));
    }

    /// <summary>Gets the underlying virtual gamepad owned by this service.</summary>
    public IVirtualGamepad Gamepad => _gamepad;

    /// <summary>Gets the number of contributors that currently hold any output state.</summary>
    public int ActiveContributorCount
    {
        get
        {
            lock (_sync)
            {
                return _contributors.Count;
            }
        }
    }

    /// <summary>Sets or clears a button contribution for <paramref name="contributor"/>.</summary>
    public void SetButton(string contributor, uint button, bool value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            if (value)
            {
                var state = GetOrAddContributorLocked(contributor);
                if (state.Buttons.Add(button))
                {
                    RecomputeButtonLocked(button);
                }
            }
            else if (_contributors.TryGetValue(contributor, out var state) && state.Buttons.Remove(button))
            {
                RecomputeButtonLocked(button);
                PruneContributorIfEmptyLocked(contributor, state);
            }
        }
    }

    /// <summary>Sets a trigger contribution (0..255) for <paramref name="contributor"/>.</summary>
    public void SetTrigger(string contributor, uint trigger, byte value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            if (value == 0)
            {
                if (_contributors.TryGetValue(contributor, out var state) && state.Triggers.Remove(trigger))
                {
                    RecomputeTriggerLocked(trigger);
                    PruneContributorIfEmptyLocked(contributor, state);
                }

                return;
            }

            var contributorState = GetOrAddContributorLocked(contributor);
            if (contributorState.Triggers.TryGetValue(trigger, out var existing) && existing == value)
            {
                return;
            }

            contributorState.Triggers[trigger] = value;
            RecomputeTriggerLocked(trigger);
        }
    }

    /// <summary>
    /// Sets or clears one or more D-pad direction bits for <paramref name="contributor"/>.
    /// </summary>
    public void SetDpadDirection(string contributor, int directionMask, bool active)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            if (!active)
            {
                if (!_contributors.TryGetValue(contributor, out var state))
                {
                    return;
                }

                var cleared = state.DpadMask & ~directionMask;
                if (cleared == state.DpadMask)
                {
                    return;
                }

                state.DpadMask = cleared;
                RecomputeDpadLocked();
                PruneContributorIfEmptyLocked(contributor, state);
                return;
            }

            var activeState = GetOrAddContributorLocked(contributor);
            var newMask = activeState.DpadMask | directionMask;
            if (activeState.DpadMask == newMask)
            {
                return;
            }

            activeState.DpadMask = newMask;
            RecomputeDpadLocked();
        }
    }

    /// <summary>Replaces the complete D-pad direction mask for <paramref name="contributor"/>.</summary>
    public void SetDpadMask(string contributor, int dpadMask)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            if (dpadMask == 0)
            {
                if (_contributors.TryGetValue(contributor, out var state) && state.DpadMask != 0)
                {
                    state.DpadMask = 0;
                    RecomputeDpadLocked();
                    PruneContributorIfEmptyLocked(contributor, state);
                }

                return;
            }

            var contributorState = GetOrAddContributorLocked(contributor);
            if (contributorState.DpadMask == dpadMask)
            {
                return;
            }

            contributorState.DpadMask = dpadMask;
            RecomputeDpadLocked();
        }
    }

    /// <summary>Sets an axis contribution for <paramref name="contributor"/> (0 centers).</summary>
    public void SetAxis(string contributor, uint axis, short value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            if (value == 0)
            {
                if (_contributors.TryGetValue(contributor, out var state) && state.Axes.Remove(axis))
                {
                    RecomputeAxisLocked(axis);
                    PruneContributorIfEmptyLocked(contributor, state);
                }

                return;
            }

            var contributorState = GetOrAddContributorLocked(contributor);
            if (contributorState.Axes.TryGetValue(axis, out var existing) && existing == value)
            {
                return;
            }

            contributorState.Axes[axis] = value;
            RecomputeAxisLocked(axis);
        }
    }

    /// <summary>
    /// Sets a preset custom-function contribution for <paramref name="contributor"/> by
    /// mapping it onto the corresponding button, trigger, axis or D-pad direction.
    /// </summary>
    public void SetCustomFunction(string contributor, uint function, bool active)
    {
        var customFunction = (XboxCustomFunction)function;
        switch (CustomFunctionHelper.GetFunctionType(customFunction))
        {
            case FunctionType.Button:
                SetButton(contributor, (uint)CustomFunctionHelper.GetXboxButton(customFunction), active);
                break;

            case FunctionType.Trigger:
                SetTrigger(
                    contributor,
                    (uint)CustomFunctionHelper.GetXboxTrigger(customFunction),
                    active ? byte.MaxValue : byte.MinValue);
                break;

            case FunctionType.Axis:
            {
                var axis = (uint)CustomFunctionHelper.GetXboxAxis(customFunction, out var position);
                SetAxis(contributor, axis, active ? (short)position : (short)XboxAxisPosition.Center);
                break;
            }

            case FunctionType.Dpad:
                SetDpadDirection(contributor, (int)CustomFunctionHelper.GetDpadDirection(customFunction), active);
                break;

            default:
                throw new NotImplementedException($"Not implemented custom function: {customFunction}");
        }
    }

    /// <summary>
    /// Applies one of the built-in controller output test patterns (0..3) as the
    /// <see cref="OutputTestContributor"/> contribution.
    /// </summary>
    public void ApplyOutputTestPattern(int step)
    {
        ReleaseContributor(OutputTestContributor);
        switch (NormalizeOutputTestStep(step))
        {
            case 1:
                SetTestButtons(XboxButton.A, XboxButton.LeftBumper, XboxButton.LeftThumb);
                SetTrigger(OutputTestContributor, (uint)XboxTrigger.Left, byte.MaxValue);
                SetAxis(OutputTestContributor, (uint)XboxAxis.X, (short)XboxAxisPosition.Min);
                SetAxis(OutputTestContributor, (uint)XboxAxis.Y, (short)XboxAxisPosition.Max);
                SetDpadMask(OutputTestContributor, (int)(XboxDpadDirection.Up | XboxDpadDirection.Left));
                break;

            case 2:
                SetTestButtons(XboxButton.B, XboxButton.RightBumper, XboxButton.RightThumb);
                SetTrigger(OutputTestContributor, (uint)XboxTrigger.Right, byte.MaxValue);
                SetAxis(OutputTestContributor, (uint)XboxAxis.Rx, (short)XboxAxisPosition.Max);
                SetAxis(OutputTestContributor, (uint)XboxAxis.Ry, (short)XboxAxisPosition.Min);
                SetDpadMask(OutputTestContributor, (int)(XboxDpadDirection.Down | XboxDpadDirection.Right));
                break;

            case 3:
                SetTestButtons(
                    XboxButton.A,
                    XboxButton.B,
                    XboxButton.X,
                    XboxButton.Y,
                    XboxButton.LeftBumper,
                    XboxButton.RightBumper,
                    XboxButton.Back,
                    XboxButton.Start,
                    XboxButton.LeftThumb,
                    XboxButton.RightThumb,
                    XboxButton.Guide);
                SetTrigger(OutputTestContributor, (uint)XboxTrigger.Left, byte.MaxValue);
                SetTrigger(OutputTestContributor, (uint)XboxTrigger.Right, byte.MaxValue);
                SetAxis(OutputTestContributor, (uint)XboxAxis.X, (short)XboxAxisPosition.Max);
                SetAxis(OutputTestContributor, (uint)XboxAxis.Y, (short)XboxAxisPosition.Min);
                SetAxis(OutputTestContributor, (uint)XboxAxis.Rx, (short)XboxAxisPosition.Min);
                SetAxis(OutputTestContributor, (uint)XboxAxis.Ry, (short)XboxAxisPosition.Max);
                break;
        }
    }

    /// <summary>Releases the contribution produced by <see cref="ApplyOutputTestPattern"/>.</summary>
    public void ResetOutputTest() => ReleaseContributor(OutputTestContributor);

    /// <summary>
    /// Removes all contributions owned by <paramref name="contributor"/> and releases any
    /// control that is no longer held by another contributor.
    /// </summary>
    public void ReleaseContributor(string contributor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            if (!_contributors.Remove(contributor, out var state))
            {
                return;
            }

            RecomputeContributionLocked(state);
        }
    }

    /// <summary>
    /// Removes every contributor whose identifier starts with <paramref name="prefix"/>
    /// (ordinal comparison) and releases controls no longer held by others.
    /// </summary>
    public void ReleaseContributors(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        lock (_sync)
        {
            var matches = _contributors
                .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(pair => pair.Key)
                .ToList();

            foreach (var contributor in matches)
            {
                if (_contributors.Remove(contributor, out var state))
                {
                    RecomputeContributionLocked(state);
                }
            }
        }
    }

    /// <summary>
    /// Removes every contributor and releases all controls back to their neutral values.
    /// </summary>
    public void ResetAll()
    {
        lock (_sync)
        {
            _contributors.Clear();

            foreach (var button in _buttons.Keys.ToList())
            {
                RecomputeButtonLocked(button);
            }

            foreach (var trigger in _triggers.Keys.ToList())
            {
                RecomputeTriggerLocked(trigger);
            }

            foreach (var axis in _axes.Keys.ToList())
            {
                RecomputeAxisLocked(axis);
            }

            RecomputeDpadLocked();
        }
    }

    /// <summary>Gets the merged button state.</summary>
    public bool GetButtonState(uint button)
    {
        lock (_sync)
        {
            return _buttons.TryGetValue(button, out var value) && value;
        }
    }

    /// <summary>Gets whether <paramref name="contributor"/> currently contributes a button.</summary>
    public bool GetButtonState(string contributor, uint button)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        lock (_sync)
        {
            return _contributors.TryGetValue(contributor, out var state) && state.Buttons.Contains(button);
        }
    }

    /// <summary>Gets the merged trigger value.</summary>
    public byte GetTriggerState(uint trigger)
    {
        lock (_sync)
        {
            return _triggers.TryGetValue(trigger, out var value) ? value : byte.MinValue;
        }
    }

    /// <summary>Gets the merged D-pad direction mask.</summary>
    public int GetDpadState()
    {
        lock (_sync)
        {
            return _dpad;
        }
    }

    /// <summary>Gets the merged axis value.</summary>
    public short GetAxisState(uint axis)
    {
        lock (_sync)
        {
            return _axes.TryGetValue(axis, out var value) ? value : (short)XboxAxisPosition.Center;
        }
    }

    /// <summary>Gets the merged state of a preset custom function.</summary>
    public bool GetCustomFunctionState(uint function)
    {
        var customFunction = (XboxCustomFunction)function;
        return CustomFunctionHelper.GetFunctionType(customFunction) switch
        {
            FunctionType.Button => GetButtonState((uint)CustomFunctionHelper.GetXboxButton(customFunction)),
            FunctionType.Trigger => GetTriggerState((uint)CustomFunctionHelper.GetXboxTrigger(customFunction)) != 0,
            FunctionType.Axis => GetAxisState((uint)CustomFunctionHelper.GetXboxAxis(customFunction, out _)) != 0,
            FunctionType.Dpad => (GetDpadState() & (int)CustomFunctionHelper.GetDpadDirection(customFunction)) != 0,
            _ => false,
        };
    }

    private ContributorState GetOrAddContributorLocked(string contributor)
    {
        if (!_contributors.TryGetValue(contributor, out var state))
        {
            state = new ContributorState();
            _contributors[contributor] = state;
        }

        return state;
    }

    private void PruneContributorIfEmptyLocked(string contributor, ContributorState state)
    {
        if (state.Buttons.Count == 0
            && state.Triggers.Count == 0
            && state.Axes.Count == 0
            && state.DpadMask == 0)
        {
            _contributors.Remove(contributor);
        }
    }

    private void RecomputeContributionLocked(ContributorState state)
    {
        var buttons = state.Buttons.ToList();
        var triggers = state.Triggers.Keys.ToList();
        var axes = state.Axes.Keys.ToList();
        var hadDpad = state.DpadMask != 0;

        foreach (var button in buttons)
        {
            RecomputeButtonLocked(button);
        }

        foreach (var trigger in triggers)
        {
            RecomputeTriggerLocked(trigger);
        }

        foreach (var axis in axes)
        {
            RecomputeAxisLocked(axis);
        }

        if (hadDpad)
        {
            RecomputeDpadLocked();
        }
    }

    private void RecomputeButtonLocked(uint button)
    {
        var pressed = false;
        foreach (var state in _contributors.Values)
        {
            if (state.Buttons.Contains(button))
            {
                pressed = true;
                break;
            }
        }

        if (_buttons.TryGetValue(button, out var current) && current == pressed)
        {
            return;
        }

        _buttons[button] = pressed;
        _gamepad.SetButtonState(button, pressed);
    }

    private void RecomputeTriggerLocked(uint trigger)
    {
        byte value = 0;
        foreach (var state in _contributors.Values)
        {
            if (state.Triggers.TryGetValue(trigger, out var candidate) && candidate > value)
            {
                value = candidate;
            }
        }

        if (_triggers.TryGetValue(trigger, out var current) && current == value)
        {
            return;
        }

        _triggers[trigger] = value;
        _gamepad.SetTriggerState(trigger, value);
    }

    private void RecomputeAxisLocked(uint axis)
    {
        short value = 0;
        var bestMagnitude = -1;
        var bestPriority = int.MaxValue;
        var bestContributor = string.Empty;

        foreach (var pair in _contributors)
        {
            if (!pair.Value.Axes.TryGetValue(axis, out var candidate))
            {
                continue;
            }

            var magnitude = Math.Abs((int)candidate);
            var priority = GetContributorPriority(pair.Key);

            if (magnitude > bestMagnitude
                || (magnitude == bestMagnitude && priority < bestPriority)
                || (magnitude == bestMagnitude
                    && priority == bestPriority
                    && string.CompareOrdinal(pair.Key, bestContributor) < 0))
            {
                value = candidate;
                bestMagnitude = magnitude;
                bestPriority = priority;
                bestContributor = pair.Key;
            }
        }

        if (_axes.TryGetValue(axis, out var current) && current == value)
        {
            return;
        }

        _axes[axis] = value;
        _gamepad.SetAxisState(axis, value);
    }

    private void RecomputeDpadLocked()
    {
        var mask = 0;
        foreach (var state in _contributors.Values)
        {
            mask |= state.DpadMask;
        }

        if (_dpad == mask)
        {
            return;
        }

        _dpad = mask;
        _gamepad.SetDpadState(mask);
    }

    private void SetTestButtons(params XboxButton[] buttons)
    {
        foreach (var button in buttons)
        {
            SetButton(OutputTestContributor, (uint)button, true);
        }
    }

    private static int NormalizeOutputTestStep(int step)
    {
        const int patternCount = 4;
        var normalized = step % patternCount;
        return normalized < 0 ? normalized + patternCount : normalized;
    }

    private static int GetContributorPriority(string contributor) => contributor switch
    {
        OutputTestContributor => 0,
        VisualProfileContributor => 1,
        PresetContributor => 2,
        PresetToggleContributor => 3,
        PresetMacroContributor => 4,
        _ when contributor.StartsWith("preset.chord:", StringComparison.Ordinal) => 5,
        _ when contributor.StartsWith(VisualProfileContributor + ":", StringComparison.Ordinal) => 1,
        _ when contributor.StartsWith(PresetContributor + ":", StringComparison.Ordinal) => 2,
        _ when contributor.StartsWith(IntegrationContributorPrefix, StringComparison.Ordinal) => 200,
        _ => 100,
    };

    private sealed class ContributorState
    {
        public HashSet<uint> Buttons { get; } = new();

        public Dictionary<uint, byte> Triggers { get; } = new();

        public Dictionary<uint, short> Axes { get; } = new();

        public int DpadMask { get; set; }
    }
}

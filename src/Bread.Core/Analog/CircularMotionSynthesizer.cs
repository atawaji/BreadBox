namespace Bread.Core.Analog;

using System.Diagnostics;
using Bread.Core.Domain;

/// <summary>Emitted position of one stick after circular transition processing.</summary>
public readonly record struct CircularMotionEmission(double X, double Y, bool Active);

/// <summary>
/// Deterministic per-stick state machine that turns requested key-driven directions into
/// radial or angular stick motion. It never owns a clock or thread: callers supply monotonic
/// timestamps, so identical inputs and timestamps always produce identical output.
/// </summary>
/// <remarks>
/// The synthesizer only produces keyboard-source positions. <see cref="AnalogControlRuntime"/>
/// feeds them into <see cref="AnalogMotionEngine"/> and <see cref="AnalogSourceArbiter"/> so
/// there is still one authoritative output pipeline per virtual controller.
/// </remarks>
public sealed class CircularMotionSynthesizer
{
    private const int MaxDiagnostics = 4096;
    private const double Epsilon = 1e-9;
    private const double DefaultRadialSeconds = 0.060;

    private readonly StickState[] _sticks =
    {
        new(AnalogStickId.Left),
        new(AnalogStickId.Right),
    };
    private readonly List<CircularMotionDiagnosticEntry> _diagnostics = new();
    private readonly Dictionary<InputKey, bool> _physicalKeys = new();

    public bool DiagnosticsEnabled { get; set; }

    public IReadOnlyList<CircularMotionDiagnosticEntry> Diagnostics => _diagnostics;

    public void ClearDiagnostics() => _diagnostics.Clear();

    /// <summary>Copies the profile settings, cancelling motion that is no longer enabled.</summary>
    public void Configure(AnalogCircularMotionProfile? profile, long timestampTicks = 0)
    {
        profile ??= new AnalogCircularMotionProfile();
        ApplySettings(_sticks[0], profile.LeftStick ?? new StickCircularMotionSettings(), timestampTicks);
        ApplySettings(_sticks[1], profile.RightStick ?? new StickCircularMotionSettings(), timestampTicks);
    }

    /// <summary>Cancels every transition and rotation and centres both sticks immediately.</summary>
    public void Reset()
    {
        _physicalKeys.Clear();
        _diagnostics.Clear();
        foreach (var state in _sticks)
        {
            CancelMotion(state);
            state.RequestedX = 0;
            state.RequestedY = 0;
            state.EmittedX = 0;
            state.EmittedY = 0;
            state.GateOpen = !state.Settings.HasEnableKey;
        }
    }

    /// <summary>Feeds a physical key transition to the optional enable/toggle gate.</summary>
    public void SetKeyState(InputKey key, bool isDown, long timestampTicks)
    {
        if (key == InputKey.None)
        {
            return;
        }

        var wasDown = _physicalKeys.TryGetValue(key, out var previous) && previous;
        _physicalKeys[key] = isDown;

        foreach (var state in _sticks)
        {
            var settings = state.Settings;
            if (!settings.HasEnableKey || settings.EnableKey != key)
            {
                continue;
            }

            var nextGate = settings.EnableKeyMode == CircularEnableMode.Toggle
                ? (isDown && !wasDown ? !state.GateOpen : state.GateOpen)
                : isDown;

            if (nextGate == state.GateOpen)
            {
                continue;
            }

            state.GateOpen = nextGate;
            if (!nextGate)
            {
                // Closing the enable gate stops key-driven simulation and emits the
                // requested direction immediately. Explicit full rotations finish
                // independently and then land on the held direction or centre.
                if (state.Rotation is null)
                {
                    CancelMotion(state);
                    state.EmittedX = state.RequestedX;
                    state.EmittedY = state.RequestedY;
                }
            }
            else if (state.Rotation is null
                && !SamePosition(state.EmittedX, state.EmittedY, state.RequestedX, state.RequestedY))
            {
                StartTransition(state, state.RequestedX, state.RequestedY, timestampTicks);
            }

            Record(state, timestampTicks);
        }
    }

    /// <summary>Updates the requested direction for a stick from keys or mapped axes.</summary>
    public void SetRequested(
        AnalogStickId stick,
        double x,
        double y,
        bool active,
        long timestampTicks)
    {
        var state = GetStateInternal(stick);
        var (targetX, targetY) = NormalizeTarget(x, y, active);
        if (SamePosition(state.RequestedX, state.RequestedY, targetX, targetY))
        {
            return;
        }

        state.RequestedX = targetX;
        state.RequestedY = targetY;

        // A new non-zero direction cancels a full rotation immediately. Releasing to centre
        // lets the rotation finish and then return to centre.
        if (state.Rotation is not null)
        {
            if (IsCenter(targetX, targetY))
            {
                Record(state, timestampTicks);
                return;
            }

            AdvanceUnchecked(state, timestampTicks);
            state.Rotation = null;
            state.Queue.Clear();
            if (IsEffective(state))
            {
                StartTransition(state, targetX, targetY, timestampTicks);
            }
            else
            {
                state.EmittedX = targetX;
                state.EmittedY = targetY;
            }

            Record(state, timestampTicks);
            return;
        }

        if (!IsEffective(state))
        {
            CancelMotion(state);
            state.EmittedX = targetX;
            state.EmittedY = targetY;
            Record(state, timestampTicks);
            return;
        }

        // Bring any in-flight transition up to now before applying the interruption policy.
        if (state.Transition is not null)
        {
            AdvanceUnchecked(state, timestampTicks);
        }

        if (state.Transition is not null)
        {
            if (SamePosition(state.Transition.TargetX, state.Transition.TargetY, targetX, targetY))
            {
                Record(state, timestampTicks);
                return;
            }

            switch (state.Settings.InterruptionPolicy)
            {
                case CircularInterruptionPolicy.Replace:
                    state.Queue.Clear();
                    StartTransition(state, targetX, targetY, timestampTicks);
                    break;

                case CircularInterruptionPolicy.Cancel:
                    CancelMotion(state);
                    state.EmittedX = targetX;
                    state.EmittedY = targetY;
                    break;

                case CircularInterruptionPolicy.Queue:
                    EnqueueBounded(state, targetX, targetY);
                    break;
            }

            Record(state, timestampTicks);
            return;
        }

        if (!SamePosition(state.EmittedX, state.EmittedY, targetX, targetY))
        {
            StartTransition(state, targetX, targetY, timestampTicks);
        }

        Record(state, timestampTicks);
    }

    /// <summary>
    /// Starts an explicit full 360-degree rotation action. Full rotation is a separate
    /// bindable action and works whether or not circular motion itself is On.
    /// </summary>
    public void TriggerFullRotation(
        AnalogStickId stick,
        FullRotationDirection direction,
        long timestampTicks)
    {
        var state = GetStateInternal(stick);
        var settings = state.Settings;

        if (state.Transition is not null || state.Rotation is not null)
        {
            AdvanceUnchecked(state, timestampTicks);
        }

        state.Transition = null;
        state.Rotation = null;
        state.Queue.Clear();

        var (x, y) = (state.EmittedX, state.EmittedY);
        var radius = Math.Sqrt((x * x) + (y * y));
        var angle = radius > 0.001 ? AngleDegrees(x, y) : AngleDegrees(state.RequestedX, state.RequestedY);
        if (radius <= 0.001)
        {
            radius = 1.0;
            if (IsCenter(state.RequestedX, state.RequestedY))
            {
                angle = 0.0;
            }
        }

        var duration = settings.GetDurationSecondsForAngle(360.0);
        state.Rotation = new RotationState
        {
            Direction = direction,
            StartTimestampTicks = timestampTicks,
            StartAngleDegrees = angle,
            Radius = Math.Clamp(radius, 0.0, 1.0),
            DurationSeconds = duration <= 0 ? 0 : duration,
            Easing = settings.Easing,
            CustomAcceleration = settings.CustomAcceleration,
            CustomDeceleration = settings.CustomDeceleration,
        };

        Record(state, timestampTicks);
    }

    public bool IsEffectiveEnabled(AnalogStickId stick) => IsEffective(GetStateInternal(stick));

    public bool IsSynthesizing(AnalogStickId stick)
    {
        var state = GetStateInternal(stick);
        return IsEffective(state) || state.Rotation is not null || state.Transition is not null;
    }

    public CircularStickState GetState(AnalogStickId stick)
    {
        var state = GetStateInternal(stick);
        return new CircularStickState(
            stick,
            state.Settings.Enabled,
            !state.Settings.HasEnableKey || state.GateOpen,
            IsEffective(state),
            state.Transition is not null,
            state.Rotation is not null,
            state.Queue.Count,
            state.RequestedX,
            state.RequestedY,
            state.EmittedX,
            state.EmittedY);
    }

    /// <summary>
    /// Advances every stick to <paramref name="timestampTicks"/> and returns the emitted
    /// keyboard-source position. Timestamps must be monotonic.
    /// </summary>
    public (CircularMotionEmission Left, CircularMotionEmission Right) Update(long timestampTicks)
    {
        var left = AdvanceUnchecked(_sticks[0], timestampTicks);
        var right = AdvanceUnchecked(_sticks[1], timestampTicks);
        return (left, right);
    }

    /// <summary>Cancels motion, clears tracked keys and centres both sticks immediately.</summary>
    public void CancelAndCenter(long timestampTicks)
    {
        _physicalKeys.Clear();
        foreach (var state in _sticks)
        {
            CancelMotion(state);
            state.RequestedX = 0;
            state.RequestedY = 0;
            state.EmittedX = 0;
            state.EmittedY = 0;
            state.GateOpen = !state.Settings.HasEnableKey;
            Record(state, timestampTicks);
        }
    }

    private void ApplySettings(StickState state, StickCircularMotionSettings settings, long timestampTicks)
    {
        if (state.HasSettings && SettingsEqual(state.Settings, settings))
        {
            return;
        }

        var previous = state.Settings;
        state.Settings = settings.Clone();
        state.HasSettings = true;

        if (previous.EnableKey != state.Settings.EnableKey)
        {
            state.GateOpen = state.Settings.HasEnableKey
                ? state.Settings.EnableKeyMode == CircularEnableMode.Held
                    && _physicalKeys.TryGetValue(state.Settings.EnableKey, out var down)
                    && down
                : true;
        }
        else if (!state.Settings.HasEnableKey)
        {
            state.GateOpen = true;
        }
        else if (previous.EnableKeyMode != state.Settings.EnableKeyMode
            && state.Settings.EnableKeyMode == CircularEnableMode.Held)
        {
            state.GateOpen = _physicalKeys.TryGetValue(state.Settings.EnableKey, out var down) && down;
        }

        if (state.Rotation is null && !IsEffective(state))
        {
            CancelMotion(state);
            state.EmittedX = state.RequestedX;
            state.EmittedY = state.RequestedY;
            return;
        }

        if (state.Rotation is null && state.Transition is not null && timestampTicks > 0)
        {
            // Restart an in-flight transition with the new timing/direction/easing from
            // the currently emitted position so changes apply immediately.
            AdvanceUnchecked(state, timestampTicks);
            if (state.Transition is not null && IsEffective(state))
            {
                state.Transition = null;
                StartTransition(state, state.RequestedX, state.RequestedY, timestampTicks);
            }
        }
    }

    private CircularMotionEmission AdvanceUnchecked(StickState state, long timestampTicks)
    {
        if (state.Rotation is not null)
        {
            return AdvanceRotation(state, timestampTicks);
        }

        if (!IsEffective(state))
        {
            if (!SamePosition(state.EmittedX, state.EmittedY, state.RequestedX, state.RequestedY))
            {
                CancelMotion(state);
                state.EmittedX = state.RequestedX;
                state.EmittedY = state.RequestedY;
            }

            Record(state, timestampTicks);
            return new CircularMotionEmission(
                state.EmittedX,
                state.EmittedY,
                !IsCenter(state.EmittedX, state.EmittedY));
        }

        if (state.Transition is not null)
        {
            return AdvanceTransition(state, timestampTicks);
        }

        Record(state, timestampTicks);
        return new CircularMotionEmission(
            state.EmittedX,
            state.EmittedY,
            !IsCenter(state.EmittedX, state.EmittedY));
    }

    private CircularMotionEmission AdvanceRotation(StickState state, long timestampTicks)
    {
        var rotation = state.Rotation!;
        var elapsed = Math.Max(
            0.0,
            (timestampTicks - rotation.StartTimestampTicks) / (double)Stopwatch.Frequency);
        var t = rotation.DurationSeconds <= 0
            ? 1.0
            : Math.Clamp(elapsed / rotation.DurationSeconds, 0.0, 1.0);
        var eased = CircularMotionMath.Ease(
            rotation.Easing,
            t,
            rotation.CustomAcceleration,
            rotation.CustomDeceleration);
        var delta = rotation.Direction == FullRotationDirection.Clockwise ? -360.0 : 360.0;
        var angle = rotation.StartAngleDegrees + (delta * eased);
        var radians = angle * Math.PI / 180.0;
        state.EmittedX = Math.Cos(radians) * rotation.Radius;
        state.EmittedY = Math.Sin(radians) * rotation.Radius;

        if (elapsed >= rotation.DurationSeconds)
        {
            var finalRadians = (rotation.StartAngleDegrees + delta) * Math.PI / 180.0;
            state.EmittedX = Math.Cos(finalRadians) * rotation.Radius;
            state.EmittedY = Math.Sin(finalRadians) * rotation.Radius;
            state.Rotation = null;

            if (IsEffective(state))
            {
                StartTransitionIfNeeded(state, timestampTicks);
            }
            else
            {
                state.EmittedX = state.RequestedX;
                state.EmittedY = state.RequestedY;
            }
        }

        Record(state, timestampTicks);
        return new CircularMotionEmission(
            state.EmittedX,
            state.EmittedY,
            !IsCenter(state.EmittedX, state.EmittedY));
    }

    private CircularMotionEmission AdvanceTransition(StickState state, long timestampTicks)
    {
        var transition = state.Transition!;
        var elapsed = Math.Max(
            0.0,
            (timestampTicks - transition.StartTimestampTicks) / (double)Stopwatch.Frequency);
        var t = transition.DurationSeconds <= 0
            ? 1.0
            : Math.Clamp(elapsed / transition.DurationSeconds, 0.0, 1.0);
        var eased = CircularMotionMath.Ease(
            transition.Easing,
            t,
            transition.CustomAcceleration,
            transition.CustomDeceleration);

        if (transition.IsAngular)
        {
            var angle = transition.StartAngleDegrees + (transition.AngularDeltaDegrees * eased);
            var radius = transition.StartRadius + ((transition.TargetRadius - transition.StartRadius) * eased);
            var radians = angle * Math.PI / 180.0;
            state.EmittedX = Math.Cos(radians) * radius;
            state.EmittedY = Math.Sin(radians) * radius;
        }
        else
        {
            state.EmittedX = transition.StartX + ((transition.TargetX - transition.StartX) * eased);
            state.EmittedY = transition.StartY + ((transition.TargetY - transition.StartY) * eased);
        }

        if (elapsed >= transition.DurationSeconds)
        {
            state.EmittedX = transition.TargetX;
            state.EmittedY = transition.TargetY;
            state.Transition = null;

            if (IsEffective(state))
            {
                while (state.Queue.Count > 0)
                {
                    var next = state.Queue.Dequeue();
                    if (SamePosition(state.EmittedX, state.EmittedY, next.X, next.Y))
                    {
                        continue;
                    }

                    StartTransition(state, next.X, next.Y, timestampTicks);
                    break;
                }

                if (state.Transition is null
                    && !SamePosition(state.EmittedX, state.EmittedY, state.RequestedX, state.RequestedY))
                {
                    StartTransition(state, state.RequestedX, state.RequestedY, timestampTicks);
                }
            }
            else
            {
                CancelMotion(state);
                state.EmittedX = state.RequestedX;
                state.EmittedY = state.RequestedY;
            }
        }

        Record(state, timestampTicks);
        return new CircularMotionEmission(
            state.EmittedX,
            state.EmittedY,
            !IsCenter(state.EmittedX, state.EmittedY));
    }

    private void StartTransitionIfNeeded(StickState state, long timestampTicks)
    {
        if (!IsEffective(state) || state.Rotation is not null || state.Transition is not null)
        {
            return;
        }

        if (!SamePosition(state.EmittedX, state.EmittedY, state.RequestedX, state.RequestedY))
        {
            StartTransition(state, state.RequestedX, state.RequestedY, timestampTicks);
        }
    }

    private void StartTransition(StickState state, double targetX, double targetY, long timestampTicks)
    {
        if (!IsEffective(state))
        {
            CancelMotion(state);
            state.EmittedX = targetX;
            state.EmittedY = targetY;
            return;
        }

        var startX = state.EmittedX;
        var startY = state.EmittedY;
        if (SamePosition(startX, startY, targetX, targetY))
        {
            state.Transition = null;
            return;
        }

        var startRadius = Math.Sqrt((startX * startX) + (startY * startY));
        var targetRadius = Math.Sqrt((targetX * targetX) + (targetY * targetY));
        var startAngle = AngleDegrees(startX, startY);
        var targetAngle = AngleDegrees(targetX, targetY);
        var settings = state.Settings;

        TransitionState transition;
        if (startRadius <= 0.001 || targetRadius <= 0.001)
        {
            // Centre to direction or direction to centre: straight radial movement over 60 ms.
            transition = new TransitionState
            {
                StartTimestampTicks = timestampTicks,
                StartX = startX,
                StartY = startY,
                TargetX = targetX,
                TargetY = targetY,
                DurationSeconds = DefaultRadialSeconds,
                Easing = settings.Easing,
                CustomAcceleration = settings.CustomAcceleration,
                CustomDeceleration = settings.CustomDeceleration,
                IsAngular = false,
            };
        }
        else
        {
            var delta = ResolveAngularDelta(settings.Direction, startAngle, targetAngle);
            if (Math.Abs(delta) <= 1e-6)
            {
                transition = new TransitionState
                {
                    StartTimestampTicks = timestampTicks,
                    StartX = startX,
                    StartY = startY,
                    TargetX = targetX,
                    TargetY = targetY,
                    DurationSeconds = DefaultRadialSeconds,
                    Easing = settings.Easing,
                    CustomAcceleration = settings.CustomAcceleration,
                    CustomDeceleration = settings.CustomDeceleration,
                    IsAngular = false,
                };
            }
            else
            {
                var duration = settings.GetDurationSecondsForAngle(Math.Abs(delta));
                transition = new TransitionState
                {
                    StartTimestampTicks = timestampTicks,
                    StartX = startX,
                    StartY = startY,
                    TargetX = targetX,
                    TargetY = targetY,
                    StartAngleDegrees = startAngle,
                    TargetAngleDegrees = targetAngle,
                    AngularDeltaDegrees = delta,
                    StartRadius = startRadius,
                    TargetRadius = targetRadius,
                    DurationSeconds = duration,
                    Easing = settings.Easing,
                    CustomAcceleration = settings.CustomAcceleration,
                    CustomDeceleration = settings.CustomDeceleration,
                    IsAngular = true,
                };
            }
        }

        state.Transition = transition;
    }

    private static double ResolveAngularDelta(CircularDirection direction, double startAngle, double targetAngle)
    {
        switch (direction)
        {
            case CircularDirection.Clockwise:
                return -PositiveMod(startAngle - targetAngle, 360.0);

            case CircularDirection.CounterClockwise:
                return PositiveMod(targetAngle - startAngle, 360.0);

            default:
            {
                var delta = PositiveMod(targetAngle - startAngle + 180.0, 360.0) - 180.0;
                if (Math.Abs(Math.Abs(delta) - 180.0) <= 1e-6)
                {
                    // Exactly opposite directions under shortest path go clockwise (decreasing).
                    return -180.0;
                }

                return delta;
            }
        }
    }

    private static void EnqueueBounded(StickState state, double targetX, double targetY)
    {
        if (state.Queue.Count > 0)
        {
            var last = state.Queue.Last();
            if (SamePosition(last.X, last.Y, targetX, targetY))
            {
                return;
            }
        }

        var capacity = Math.Max(1, state.Settings.QueueCapacity);
        while (state.Queue.Count >= capacity)
        {
            state.Queue.Dequeue();
        }

        state.Queue.Enqueue((targetX, targetY));
    }

    private static void CancelMotion(StickState state)
    {
        state.Transition = null;
        state.Rotation = null;
        state.Queue.Clear();
    }

    private static (double X, double Y) NormalizeTarget(double x, double y, bool active)
    {
        if (!active || !double.IsFinite(x) || !double.IsFinite(y))
        {
            return (0, 0);
        }

        var magnitude = Math.Sqrt((x * x) + (y * y));
        if (magnitude <= Epsilon)
        {
            return (0, 0);
        }

        var radius = Math.Min(1.0, magnitude);
        return ((x / magnitude) * radius, (y / magnitude) * radius);
    }

    private static bool IsEffective(StickState state) =>
        state.Settings.Enabled && (!state.Settings.HasEnableKey || state.GateOpen);

    private static bool SettingsEqual(StickCircularMotionSettings a, StickCircularMotionSettings b) =>
        a.Enabled == b.Enabled
        && a.Direction == b.Direction
        && a.DurationMode == b.DurationMode
        && Math.Abs(a.HalfTurnDurationMs - b.HalfTurnDurationMs) < 1e-9
        && Math.Abs(a.AngularSpeedDegreesPerSecond - b.AngularSpeedDegreesPerSecond) < 1e-9
        && a.Easing == b.Easing
        && Math.Abs(a.CustomAcceleration - b.CustomAcceleration) < 1e-9
        && Math.Abs(a.CustomDeceleration - b.CustomDeceleration) < 1e-9
        && a.InterruptionPolicy == b.InterruptionPolicy
        && a.QueueCapacity == b.QueueCapacity
        && a.EnableKey == b.EnableKey
        && a.EnableKeyMode == b.EnableKeyMode;

    private static double AngleDegrees(double x, double y)
    {
        if (Math.Abs(x) <= Epsilon && Math.Abs(y) <= Epsilon)
        {
            return 0;
        }

        return PositiveMod(Math.Atan2(y, x) * 180.0 / Math.PI, 360.0);
    }

    private static double PositiveMod(double value, double modulus)
    {
        var result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    private static bool IsCenter(double x, double y) =>
        Math.Abs(x) <= 1e-6 && Math.Abs(y) <= 1e-6;

    private static bool SamePosition(double ax, double ay, double bx, double by) =>
        Math.Abs(ax - bx) <= 1e-6 && Math.Abs(ay - by) <= 1e-6;

    private StickState GetStateInternal(AnalogStickId stick) =>
        stick == AnalogStickId.Left ? _sticks[0] : _sticks[1];

    private void Record(StickState state, long timestampTicks)
    {
        if (!DiagnosticsEnabled)
        {
            return;
        }

        if (_diagnostics.Count >= MaxDiagnostics)
        {
            _diagnostics.RemoveRange(0, MaxDiagnostics / 4);
        }

        _diagnostics.Add(new CircularMotionDiagnosticEntry(
            timestampTicks,
            state.Stick,
            state.RequestedX,
            state.RequestedY,
            state.EmittedX,
            state.EmittedY));
    }

    private sealed class StickState
    {
        public StickState(AnalogStickId stick)
        {
            Stick = stick;
            Settings = new StickCircularMotionSettings();
            GateOpen = true;
        }

        public AnalogStickId Stick { get; }
        public StickCircularMotionSettings Settings { get; set; }
        public bool HasSettings { get; set; }
        public bool GateOpen { get; set; }
        public double RequestedX { get; set; }
        public double RequestedY { get; set; }
        public double EmittedX { get; set; }
        public double EmittedY { get; set; }
        public TransitionState? Transition { get; set; }
        public RotationState? Rotation { get; set; }
        public Queue<(double X, double Y)> Queue { get; } = new();
    }

    private sealed class TransitionState
    {
        public long StartTimestampTicks { get; init; }
        public double StartX { get; init; }
        public double StartY { get; init; }
        public double TargetX { get; init; }
        public double TargetY { get; init; }
        public double DurationSeconds { get; init; }
        public CircularEasingKind Easing { get; init; }
        public double CustomAcceleration { get; init; }
        public double CustomDeceleration { get; init; }
        public bool IsAngular { get; init; }
        public double StartAngleDegrees { get; init; }
        public double TargetAngleDegrees { get; init; }
        public double AngularDeltaDegrees { get; init; }
        public double StartRadius { get; init; }
        public double TargetRadius { get; init; }
    }

    private sealed class RotationState
    {
        public FullRotationDirection Direction { get; init; }
        public long StartTimestampTicks { get; init; }
        public double StartAngleDegrees { get; init; }
        public double Radius { get; init; }
        public double DurationSeconds { get; init; }
        public CircularEasingKind Easing { get; init; }
        public double CustomAcceleration { get; init; }
        public double CustomDeceleration { get; init; }
    }
}

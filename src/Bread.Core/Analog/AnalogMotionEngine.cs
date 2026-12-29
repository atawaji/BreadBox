namespace Bread.Core.Analog;

using System.Diagnostics;

/// <summary>A waypoint of a timed trajectory. Time is seconds since playback started.</summary>
public readonly record struct AnalogTrajectoryPoint(double TimeSeconds, double X, double Y);

/// <summary>Base type for typed commands accepted by <see cref="AnalogMotionEngine"/>.</summary>
public abstract record AnalogMotionCommand(AnalogStickId Stick, AnalogSourceKind Source = AnalogSourceKind.Trajectory);

/// <summary>Moves a stick source from its current value to a target position.</summary>
public sealed record SetTargetPositionCommand(
    AnalogStickId Stick,
    double TargetX,
    double TargetY,
    double DurationSeconds = 0,
    bool HoldAtEnd = true,
    AnalogSourceKind Source = AnalogSourceKind.Trajectory) : AnalogMotionCommand(Stick, Source);

/// <summary>Sweeps a stick source around the centre along an angular transition.</summary>
public sealed record AngularTransitionCommand(
    AnalogStickId Stick,
    double StartAngleDegrees,
    double EndAngleDegrees,
    double Radius,
    double DurationSeconds,
    AnalogSourceKind Source = AnalogSourceKind.Trajectory) : AnalogMotionCommand(Stick, Source);

/// <summary>Plays a timed piecewise-linear trajectory.</summary>
public sealed record PlayTrajectoryCommand(
    AnalogStickId Stick,
    IReadOnlyList<AnalogTrajectoryPoint> Points,
    bool Loop = false,
    AnalogSourceKind Source = AnalogSourceKind.Trajectory) : AnalogMotionCommand(Stick, Source);

/// <summary>Cancels motion and releases the given source on a stick.</summary>
public sealed record CancelAnalogSourceCommand(
    AnalogStickId Stick,
    AnalogSourceKind Source = AnalogSourceKind.Trajectory) : AnalogMotionCommand(Stick, Source);

/// <summary>Authoritative resolved output for one stick at a point in time.</summary>
public readonly record struct AnalogStickOutput(
    AnalogStickId Stick,
    double X,
    double Y,
    bool Active,
    AnalogSourceKind? Owner,
    AnalogArbitrationMode Mode)
{
    public double Magnitude => Math.Sqrt((X * X) + (Y * Y));
}

/// <summary>Both authoritative stick outputs from one deterministic engine update.</summary>
public sealed record AnalogMotionSnapshot(
    long TimestampTicks,
    AnalogStickOutput LeftStick,
    AnalogStickOutput RightStick)
{
    public AnalogStickOutput GetStick(AnalogStickId stick) =>
        stick == AnalogStickId.Left ? LeftStick : RightStick;
}

/// <summary>
/// Generates and arbitrates analogue motion separately from capture, UI and the controller
/// backend. Motion state is advanced only by calling <see cref="Update"/> (or
/// <see cref="Execute"/>) with a monotonic timestamp; the engine never owns a thread or timer,
/// so the composition root defines the single update-loop owner. Every stick has one
/// authoritative output resolved by <see cref="AnalogSourceArbiter"/>, preventing competing
/// writers from publishing conflicting values for the same axis.
/// </summary>
public sealed class AnalogMotionEngine
{
    private readonly object _sync = new();
    private readonly AnalogSourceArbiter _arbiter;
    private readonly Dictionary<(AnalogStickId Stick, AnalogSourceKind Source), MotionState> _motions = new();
    private long _lastTimestampTicks;
    private bool _hasTimestamp;

    public AnalogMotionEngine(AnalogArbitrationProfile? arbitration = null)
    {
        _arbiter = new AnalogSourceArbiter(arbitration);
    }

    public AnalogArbitrationProfile Arbitration => _arbiter.Profile;

    public AnalogSourceArbiter Arbiter => _arbiter;

    /// <summary>Gets whether at least one motion or external source is currently active.</summary>
    public bool HasActiveMotion
    {
        get
        {
            lock (_sync)
            {
                if (_motions.Values.Any(motion => motion.Active))
                {
                    return true;
                }

                return _arbiter.Resolve(AnalogStickId.Left).Active
                    || _arbiter.Resolve(AnalogStickId.Right).Active;
            }
        }
    }

    /// <summary>
    /// Submits a direct source value (mouse, keyboard or external). Non-finite values are
    /// clamped to zero and all values are bounded to [-1, 1]. Timestamps older than the last
    /// observed engine time are clamped forward to preserve monotonic ordering.
    /// </summary>
    public void SubmitSource(
        AnalogStickId stick,
        AnalogSourceKind source,
        double x,
        double y,
        bool active,
        long timestampTicks)
    {
        lock (_sync)
        {
            var effective = NormalizeSubmissionTimestamp(timestampTicks);
            _arbiter.Submit(stick, source, x, y, active, effective);
        }
    }

    /// <summary>Releases one source immediately without waiting for an update.</summary>
    public void ReleaseSource(AnalogStickId stick, AnalogSourceKind source)
    {
        lock (_sync)
        {
            _motions.Remove((stick, source));
            _arbiter.Release(stick, source);
        }
    }

    /// <summary>Executes a typed motion command and returns the resolved snapshot at that time.</summary>
    public AnalogMotionSnapshot Execute(AnalogMotionCommand command, long timestampTicks)
    {
        ArgumentNullException.ThrowIfNull(command);
        lock (_sync)
        {
            var effective = NormalizeSubmissionTimestamp(timestampTicks);
            var key = (command.Stick, command.Source);
            _motions.Remove(key);

            switch (command)
            {
                case CancelAnalogSourceCommand:
                    _arbiter.Release(command.Stick, command.Source);
                    break;

                case SetTargetPositionCommand target:
                {
                    ValidateDuration(target.DurationSeconds, nameof(target.DurationSeconds));
                    var (currentX, currentY) = GetCurrentSourceValue(command.Stick, command.Source);
                    var motion = MotionState.ForTarget(
                        command.Stick,
                        command.Source,
                        effective,
                        currentX,
                        currentY,
                        Clamp(target.TargetX),
                        Clamp(target.TargetY),
                        target.DurationSeconds,
                        target.HoldAtEnd);
                    _motions[key] = motion;
                    break;
                }

                case AngularTransitionCommand angular:
                {
                    ValidateDuration(angular.DurationSeconds, nameof(angular.DurationSeconds));
                    ValidateFinite(angular.StartAngleDegrees, nameof(angular.StartAngleDegrees));
                    ValidateFinite(angular.EndAngleDegrees, nameof(angular.EndAngleDegrees));
                    ValidateFinite(angular.Radius, nameof(angular.Radius));
                    _motions[key] = MotionState.ForAngular(
                        command.Stick,
                        command.Source,
                        effective,
                        angular.StartAngleDegrees,
                        angular.EndAngleDegrees,
                        Math.Clamp(Math.Abs(angular.Radius), 0.0, 1.0),
                        angular.DurationSeconds);
                    break;
                }

                case PlayTrajectoryCommand trajectory:
                {
                    var points = ValidateTrajectory(trajectory.Points);
                    _motions[key] = MotionState.ForTrajectory(
                        command.Stick,
                        command.Source,
                        effective,
                        points,
                        trajectory.Loop);
                    break;
                }

                default:
                    throw new ArgumentException(
                        $"Unsupported analogue motion command '{command.GetType().Name}'.",
                        nameof(command));
            }

            _lastTimestampTicks = effective;
            _hasTimestamp = true;
            return UpdateLocked(effective);
        }
    }

    /// <summary>
    /// Advances all active motions to <paramref name="timestampTicks"/> and resolves the
    /// authoritative output for both sticks. Timestamps must be monotonic; going backwards
    /// throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public AnalogMotionSnapshot Update(long timestampTicks)
    {
        lock (_sync)
        {
            if (_hasTimestamp && timestampTicks < _lastTimestampTicks)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timestampTicks),
                    timestampTicks,
                    $"Analogue motion time must be monotonic; last update was {_lastTimestampTicks} ticks.");
            }

            _lastTimestampTicks = timestampTicks;
            _hasTimestamp = true;
            return UpdateLocked(timestampTicks);
        }
    }

    /// <summary>Reads the current authoritative output without advancing time.</summary>
    public AnalogStickOutput GetOutput(AnalogStickId stick)
    {
        lock (_sync)
        {
            return ToOutput(stick, _arbiter.Resolve(stick));
        }
    }

    /// <summary>Cancels all motion and releases every source.</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _motions.Clear();
            _arbiter.Clear();
            _hasTimestamp = false;
            _lastTimestampTicks = 0;
        }
    }

    /// <summary>Resets the motion clock; intended for tests and lifecycle restarts.</summary>
    public void ResetClock(long timestampTicks = 0)
    {
        lock (_sync)
        {
            _lastTimestampTicks = timestampTicks;
            _hasTimestamp = true;
        }
    }

    private AnalogMotionSnapshot UpdateLocked(long timestampTicks)
    {
        List<(AnalogStickId Stick, AnalogSourceKind Source)>? completedReleases = null;
        foreach (var key in _motions.Keys.ToList())
        {
            var motion = _motions[key];
            if (!motion.Active)
            {
                _motions.Remove(key);
                _arbiter.Release(motion.Stick, motion.Source);
                continue;
            }

            var evaluation = Evaluate(motion, timestampTicks);
            _arbiter.Submit(
                motion.Stick,
                motion.Source,
                evaluation.X,
                evaluation.Y,
                evaluation.Active,
                timestampTicks);

            if (evaluation.Completed && !motion.HoldAtEnd)
            {
                // Deliver the final value on the completion update, then release the
                // source so the following update resolves to neutral.
                _motions.Remove(key);
                (completedReleases ??= new()).Add((motion.Stick, motion.Source));
            }
        }

        var snapshot = new AnalogMotionSnapshot(
            timestampTicks,
            ToOutput(AnalogStickId.Left, _arbiter.Resolve(AnalogStickId.Left)),
            ToOutput(AnalogStickId.Right, _arbiter.Resolve(AnalogStickId.Right)));

        if (completedReleases is not null)
        {
            foreach (var (stick, source) in completedReleases)
            {
                _arbiter.Release(stick, source);
            }
        }

        return snapshot;
    }

    private AnalogStickOutput ToOutput(AnalogStickId stick, AnalogArbitrationResult result) =>
        new(stick, Clamp(result.X), Clamp(result.Y), result.Active, result.Owner, result.Mode);

    private (double X, double Y) GetCurrentSourceValue(AnalogStickId stick, AnalogSourceKind source)
    {
        var value = _arbiter.GetSourceValue(stick, source);
        if (value is { Active: true } active)
        {
            return (active.X, active.Y);
        }

        return (0, 0);
    }

    private long NormalizeSubmissionTimestamp(long timestampTicks)
    {
        if (!_hasTimestamp)
        {
            _lastTimestampTicks = timestampTicks;
            _hasTimestamp = true;
            return timestampTicks;
        }

        if (timestampTicks < _lastTimestampTicks)
        {
            return _lastTimestampTicks;
        }

        _lastTimestampTicks = timestampTicks;
        return timestampTicks;
    }

    private static MotionEvaluation Evaluate(MotionState motion, long timestampTicks)
    {
        var elapsedSeconds = (timestampTicks - motion.StartTimestampTicks) / (double)Stopwatch.Frequency;
        if (elapsedSeconds < 0)
        {
            elapsedSeconds = 0;
        }

        switch (motion.Kind)
        {
            case MotionKind.Target:
            {
                if (motion.DurationSeconds <= 0 || elapsedSeconds >= motion.DurationSeconds)
                {
                    return new MotionEvaluation(motion.TargetX, motion.TargetY, Active: true, Completed: true);
                }

                var t = elapsedSeconds / motion.DurationSeconds;
                return new MotionEvaluation(
                    motion.StartX + ((motion.TargetX - motion.StartX) * t),
                    motion.StartY + ((motion.TargetY - motion.StartY) * t),
                    Active: true,
                    Completed: false);
            }

            case MotionKind.Angular:
            {
                var t = motion.DurationSeconds <= 0
                    ? 1.0
                    : Math.Clamp(elapsedSeconds / motion.DurationSeconds, 0.0, 1.0);
                var angle = motion.StartAngleDegrees
                    + ((motion.EndAngleDegrees - motion.StartAngleDegrees) * t);
                var radians = angle * Math.PI / 180.0;
                var x = Math.Cos(radians) * motion.Radius;
                var y = Math.Sin(radians) * motion.Radius;
                var completed = elapsedSeconds >= motion.DurationSeconds;
                return new MotionEvaluation(x, y, Active: true, Completed: completed);
            }

            case MotionKind.Trajectory:
            {
                var points = motion.Points!;
                var duration = points[^1].TimeSeconds;
                var time = elapsedSeconds;
                var completed = false;
                if (duration <= 0)
                {
                    time = 0;
                    completed = true;
                }
                else if (time >= duration)
                {
                    if (motion.Loop)
                    {
                        time %= duration;
                    }
                    else
                    {
                        time = duration;
                        completed = true;
                    }
                }

                for (var i = 1; i < points.Count; i++)
                {
                    var right = points[i];
                    var left = points[i - 1];
                    if (time > right.TimeSeconds)
                    {
                        continue;
                    }

                    var span = right.TimeSeconds - left.TimeSeconds;
                    var t = span <= 0 ? 1.0 : (time - left.TimeSeconds) / span;
                    return new MotionEvaluation(
                        left.X + ((right.X - left.X) * t),
                        left.Y + ((right.Y - left.Y) * t),
                        Active: true,
                        Completed: completed);
                }

                return new MotionEvaluation(points[^1].X, points[^1].Y, Active: true, Completed: completed);
            }

            default:
                return new MotionEvaluation(0, 0, Active: false, Completed: true);
        }
    }

    private static IReadOnlyList<AnalogTrajectoryPoint> ValidateTrajectory(IReadOnlyList<AnalogTrajectoryPoint>? points)
    {
        if (points is null || points.Count < 2)
        {
            throw new ArgumentException("A trajectory needs at least two points.", nameof(points));
        }

        var normalized = new List<AnalogTrajectoryPoint>(points.Count);
        var previousTime = -1.0;
        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            if (!double.IsFinite(point.TimeSeconds) || point.TimeSeconds < 0)
            {
                throw new ArgumentException($"Trajectory point {i} has an invalid time.", nameof(points));
            }

            if (point.TimeSeconds < previousTime)
            {
                throw new ArgumentException(
                    $"Trajectory point {i} time {point.TimeSeconds} is earlier than the previous point.",
                    nameof(points));
            }

            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            {
                throw new ArgumentException($"Trajectory point {i} has a non-finite position.", nameof(points));
            }

            previousTime = point.TimeSeconds;
            normalized.Add(new AnalogTrajectoryPoint(point.TimeSeconds, Clamp(point.X), Clamp(point.Y)));
        }

        return normalized;
    }

    private static void ValidateDuration(double durationSeconds, string name)
    {
        if (!double.IsFinite(durationSeconds) || durationSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(name, durationSeconds, "Duration must be finite and non-negative.");
        }
    }

    private static void ValidateFinite(double value, string name)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "Value must be finite.");
        }
    }

    private static double Clamp(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1.0, 1.0) : 0.0;

    private enum MotionKind
    {
        Target,
        Angular,
        Trajectory,
    }

    private readonly record struct MotionEvaluation(double X, double Y, bool Active, bool Completed);

    private sealed class MotionState
    {
        public AnalogStickId Stick { get; init; }
        public AnalogSourceKind Source { get; init; }
        public MotionKind Kind { get; init; }
        public long StartTimestampTicks { get; init; }
        public double DurationSeconds { get; init; }
        public double StartX { get; init; }
        public double StartY { get; init; }
        public double TargetX { get; init; }
        public double TargetY { get; init; }
        public bool HoldAtEnd { get; init; }
        public bool Loop { get; init; }
        public double StartAngleDegrees { get; init; }
        public double EndAngleDegrees { get; init; }
        public double Radius { get; init; }
        public IReadOnlyList<AnalogTrajectoryPoint>? Points { get; init; }
        public bool Active { get; set; } = true;

        public static MotionState ForTarget(
            AnalogStickId stick,
            AnalogSourceKind source,
            long start,
            double startX,
            double startY,
            double targetX,
            double targetY,
            double durationSeconds,
            bool holdAtEnd) => new()
        {
            Stick = stick,
            Source = source,
            Kind = MotionKind.Target,
            StartTimestampTicks = start,
            StartX = startX,
            StartY = startY,
            TargetX = targetX,
            TargetY = targetY,
            DurationSeconds = durationSeconds,
            HoldAtEnd = holdAtEnd,
        };

        public static MotionState ForAngular(
            AnalogStickId stick,
            AnalogSourceKind source,
            long start,
            double startAngle,
            double endAngle,
            double radius,
            double durationSeconds) => new()
        {
            Stick = stick,
            Source = source,
            Kind = MotionKind.Angular,
            StartTimestampTicks = start,
            StartAngleDegrees = startAngle,
            EndAngleDegrees = endAngle,
            Radius = radius,
            DurationSeconds = durationSeconds,
            HoldAtEnd = false,
        };

        public static MotionState ForTrajectory(
            AnalogStickId stick,
            AnalogSourceKind source,
            long start,
            IReadOnlyList<AnalogTrajectoryPoint> points,
            bool loop) => new()
        {
            Stick = stick,
            Source = source,
            Kind = MotionKind.Trajectory,
            StartTimestampTicks = start,
            Points = points,
            Loop = loop,
            HoldAtEnd = false,
        };
    }
}

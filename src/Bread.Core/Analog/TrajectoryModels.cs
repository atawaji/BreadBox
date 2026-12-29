namespace Bread.Core.Analog;

using Bread.Core.Domain;

/// <summary>Interpolation used from one waypoint to the next.</summary>
public enum TrajectorySegmentKind
{
    /// <summary>Straight line at constant speed between the two waypoints.</summary>
    Linear,

    /// <summary>Cubic Bézier using the start point's out handle and the end point's in handle.</summary>
    CubicBezier,
}

/// <summary>Order in which a trajectory visits its waypoints.</summary>
public enum TrajectoryPlaybackDirection
{
    Forward,
    Reverse,
    PingPong,
}

/// <summary>How a physical activation key starts and stops a trajectory.</summary>
public enum TrajectoryTriggerMode
{
    /// <summary>A key-down starts one playthrough; the key may be released immediately.</summary>
    Press,

    /// <summary>The trajectory plays while the activation key is held; release stops it.</summary>
    Hold,

    /// <summary>Each key-down toggles between playing and stopped.</summary>
    Toggle,
}

/// <summary>Why a trajectory playback stopped.</summary>
public enum TrajectoryStopReason
{
    Completed,
    Interrupted,
    Cancelled,
    TriggerReleased,
    ToggledOff,
    Replaced,
    Reset,
}

/// <summary>
/// One waypoint of a trajectory. Times are seconds from the start of playback. <see cref="InHandleX"/>/
/// <see cref="InHandleY"/> and <see cref="OutHandleX"/>/<see cref="OutHandleY"/> are Bézier control
/// offsets relative to the waypoint position.
/// </summary>
public sealed class TrajectoryWaypoint
{
    public double TimeSeconds { get; set; }

    public double X { get; set; }

    public double Y { get; set; }

    /// <summary>Segment kind from this waypoint to the next. Ignored on the final waypoint.</summary>
    public TrajectorySegmentKind Segment { get; set; } = TrajectorySegmentKind.Linear;

    public double InHandleX { get; set; }

    public double InHandleY { get; set; }

    public double OutHandleX { get; set; }

    public double OutHandleY { get; set; }

    public TrajectoryWaypoint Clone() => new()
    {
        TimeSeconds = TimeSeconds,
        X = X,
        Y = Y,
        Segment = Segment,
        InHandleX = InHandleX,
        InHandleY = InHandleY,
        OutHandleX = OutHandleX,
        OutHandleY = OutHandleY,
    };

    public IReadOnlyList<string> Validate(int index)
    {
        var errors = new List<string>();
        var label = $"Waypoint {index + 1}";
        if (!double.IsFinite(TimeSeconds) || TimeSeconds < 0)
        {
            errors.Add($"{label} time must be finite and non-negative.");
        }

        if (!double.IsFinite(X) || X is < -1 or > 1)
        {
            errors.Add($"{label} X {X} is outside stick range [-1, 1].");
        }

        if (!double.IsFinite(Y) || Y is < -1 or > 1)
        {
            errors.Add($"{label} Y {Y} is outside stick range [-1, 1].");
        }

        if (!Enum.IsDefined(Segment))
        {
            errors.Add($"{label} has unknown segment kind '{Segment}'.");
        }

        foreach (var (name, value) in new[]
                 {
                     ("in handle X", InHandleX),
                     ("in handle Y", InHandleY),
                     ("out handle X", OutHandleX),
                     ("out handle Y", OutHandleY),
                 })
        {
            if (!double.IsFinite(value))
            {
                errors.Add($"{label} {name} must be finite.");
            }
        }

        return errors;
    }
}

/// <summary>
/// A named, profile-bindable stick trajectory. Times are seconds, positions are unit stick
/// coordinates where +X is right and +Y is up. The final waypoint time is the forward duration.
/// </summary>
public sealed class AnalogTrajectoryDefinition
{
    public const int MaxWaypoints = 64;
    public const int MinWaypoints = 2;
    public const double MinDurationSeconds = 0.05;
    public const double MaxDurationSeconds = 120.0;
    public const int MaxNameLength = 80;
    public const int MaxProfileIdLength = 128;
    public const int MaxSampledPoints = 4096;
    public const int DefaultSamplesPerSecond = 120;

    public string Id { get; set; } = NewId();

    public string Name { get; set; } = "New trajectory";

    public AnalogStickId Stick { get; set; } = AnalogStickId.Right;

    public List<TrajectoryWaypoint> Waypoints { get; set; } = new();

    public bool Loop { get; set; }

    public TrajectoryPlaybackDirection Direction { get; set; } = TrajectoryPlaybackDirection.Forward;

    /// <summary>Optional mapping profile id; null or empty means the trajectory is available to every profile.</summary>
    public string? ProfileId { get; set; }

    /// <summary>Physical key that starts the trajectory. <see cref="InputKey.None"/> means manual/preview only.</summary>
    public InputKey ActivationKey { get; set; } = InputKey.None;

    public TrajectoryTriggerMode TriggerMode { get; set; } = TrajectoryTriggerMode.Press;

    /// <summary>Optional physical key that stops an active playback as interrupted.</summary>
    public InputKey InterruptKey { get; set; } = InputKey.None;

    /// <summary>Optional physical key that stops an active playback as cancelled.</summary>
    public InputKey CancelKey { get; set; } = InputKey.None;

    public static string NewId() => $"trajectory-{Guid.NewGuid():N}";

    public double ForwardDurationSeconds =>
        Waypoints is { Count: > 0 } && double.IsFinite(Waypoints[^1].TimeSeconds)
            ? Math.Max(0, Waypoints[^1].TimeSeconds)
            : 0;

    /// <summary>Total authored playback duration after applying the direction (PingPong doubles it).</summary>
    public double PlaybackDurationSeconds =>
        Direction == TrajectoryPlaybackDirection.PingPong
            ? ForwardDurationSeconds * 2
            : ForwardDurationSeconds;

    public AnalogTrajectoryDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        Stick = Stick,
        Waypoints = Waypoints?.Where(point => point is not null).Select(point => point.Clone()).ToList() ?? new List<TrajectoryWaypoint>(),
        Loop = Loop,
        Direction = Direction,
        ProfileId = ProfileId,
        ActivationKey = ActivationKey,
        TriggerMode = TriggerMode,
        InterruptKey = InterruptKey,
        CancelKey = CancelKey,
    };

    /// <summary>
    /// Validates metadata, waypoint timing and bounds, Bézier control points and the sampled
    /// path so a saved trajectory can never leave the stick range [-1, 1] on either axis.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
        {
            errors.Add("Trajectory id must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Trajectory name must not be empty.");
        }
        else if (Name.Length > MaxNameLength)
        {
            errors.Add($"Trajectory name must be at most {MaxNameLength} characters.");
        }

        if (!string.IsNullOrWhiteSpace(ProfileId) && ProfileId.Length > MaxProfileIdLength)
        {
            errors.Add($"Profile binding must be at most {MaxProfileIdLength} characters.");
        }

        if (!Enum.IsDefined(Stick))
        {
            errors.Add($"Trajectory stick '{Stick}' is not supported.");
        }

        if (!Enum.IsDefined(Direction))
        {
            errors.Add($"Trajectory direction '{Direction}' is not supported.");
        }

        if (!Enum.IsDefined(TriggerMode))
        {
            errors.Add($"Trajectory trigger mode '{TriggerMode}' is not supported.");
        }

        ValidateKey(ActivationKey, "activation", errors);
        ValidateKey(InterruptKey, "interruption", errors);
        ValidateKey(CancelKey, "cancellation", errors);

        if (ActivationKey != InputKey.None)
        {
            if (InterruptKey == ActivationKey)
            {
                errors.Add("The interruption key must differ from the activation key.");
            }

            if (CancelKey == ActivationKey)
            {
                errors.Add("The cancellation key must differ from the activation key.");
            }
        }

        if (InterruptKey != InputKey.None && InterruptKey == CancelKey)
        {
            errors.Add("The interruption and cancellation keys must be different.");
        }

        var points = Waypoints ?? new List<TrajectoryWaypoint>();
        if (points.Count < MinWaypoints)
        {
            errors.Add($"A trajectory needs at least {MinWaypoints} waypoints.");
        }
        else if (points.Count > MaxWaypoints)
        {
            errors.Add($"A trajectory supports at most {MaxWaypoints} waypoints.");
        }

        var geometryValid = true;
        var previousTime = -1.0;
        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            if (point is null)
            {
                errors.Add($"Waypoint {i + 1} is missing.");
                geometryValid = false;
                continue;
            }

            var pointErrors = point.Validate(i);
            if (pointErrors.Count > 0)
            {
                errors.AddRange(pointErrors);
                geometryValid = false;
            }

            if (!double.IsFinite(point.TimeSeconds))
            {
                continue;
            }

            if (i == 0)
            {
                if (Math.Abs(point.TimeSeconds) > 1e-6)
                {
                    errors.Add("The first waypoint time must be 0 seconds.");
                }
            }
            else if (point.TimeSeconds <= previousTime + 1e-6)
            {
                errors.Add($"Waypoint {i + 1} time {point.TimeSeconds:0.###} must be later than the previous waypoint.");
            }

            previousTime = point.TimeSeconds;
        }

        if (points.Count >= MinWaypoints && geometryValid)
        {
            var duration = points[^1].TimeSeconds;
            if (double.IsFinite(duration)
                && (duration < MinDurationSeconds || duration > MaxDurationSeconds))
            {
                errors.Add($"Trajectory duration {duration:0.###} s must be between {MinDurationSeconds} and {MaxDurationSeconds} seconds.");
            }

            for (var i = 0; i < points.Count - 1; i++)
            {
                var from = points[i];
                if (from.Segment != TrajectorySegmentKind.CubicBezier)
                {
                    continue;
                }

                var to = points[i + 1];
                if (!WithinStickRange(from.X + from.OutHandleX, from.Y + from.OutHandleY))
                {
                    errors.Add($"Waypoint {i + 1} out handle leaves stick range [-1, 1].");
                    geometryValid = false;
                }

                if (!WithinStickRange(to.X + to.InHandleX, to.Y + to.InHandleY))
                {
                    errors.Add($"Waypoint {i + 2} in handle leaves stick range [-1, 1].");
                    geometryValid = false;
                }
            }

            if (geometryValid)
            {
                SampleForwardCore(32, MaxSampledPoints, out var leftRange, out var segmentIndex);
                if (leftRange)
                {
                    errors.Add($"The trajectory path leaves stick range [-1, 1] on segment {segmentIndex + 1}.");
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// Scales every waypoint and handle offset around the stick centre.
    /// </summary>
    public AnalogTrajectoryDefinition Scale(double scaleX, double scaleY)
    {
        if (!double.IsFinite(scaleX) || !double.IsFinite(scaleY) || scaleX <= 0 || scaleY <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleX), "Scale factors must be finite and positive.");
        }

        var clone = Clone();
        foreach (var point in clone.Waypoints)
        {
            point.X *= scaleX;
            point.Y *= scaleY;
            point.InHandleX *= scaleX;
            point.InHandleY *= scaleY;
            point.OutHandleX *= scaleX;
            point.OutHandleY *= scaleY;
        }

        return clone;
    }

    /// <summary>Rotates every waypoint and handle offset counterclockwise by <paramref name="degrees"/>.</summary>
    public AnalogTrajectoryDefinition Rotate(double degrees)
    {
        if (!double.IsFinite(degrees))
        {
            throw new ArgumentOutOfRangeException(nameof(degrees), "Rotation must be finite.");
        }

        var radians = degrees * Math.PI / 180.0;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var clone = Clone();
        foreach (var point in clone.Waypoints)
        {
            (point.X, point.Y) = RotateVector(point.X, point.Y, cos, sin);
            (point.InHandleX, point.InHandleY) = RotateVector(point.InHandleX, point.InHandleY, cos, sin);
            (point.OutHandleX, point.OutHandleY) = RotateVector(point.OutHandleX, point.OutHandleY, cos, sin);
        }

        return clone;
    }

    /// <summary>Mirrors the path and its handles across the Y axis (X becomes -X).</summary>
    public AnalogTrajectoryDefinition MirrorX()
    {
        var clone = Clone();
        foreach (var point in clone.Waypoints)
        {
            point.X = -point.X;
            point.InHandleX = -point.InHandleX;
            point.OutHandleX = -point.OutHandleX;
        }

        return clone;
    }

    /// <summary>Mirrors the path and its handles across the X axis (Y becomes -Y).</summary>
    public AnalogTrajectoryDefinition MirrorY()
    {
        var clone = Clone();
        foreach (var point in clone.Waypoints)
        {
            point.Y = -point.Y;
            point.InHandleY = -point.InHandleY;
            point.OutHandleY = -point.OutHandleY;
        }

        return clone;
    }

    /// <summary>Scales every waypoint time so the forward duration becomes <paramref name="seconds"/>.</summary>
    public void SetDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Duration must be finite and positive.");
        }

        var current = ForwardDurationSeconds;
        if (current <= 0 || Waypoints is not { Count: >= 2 })
        {
            throw new InvalidOperationException("The trajectory has no timing to rescale.");
        }

        var factor = seconds / current;
        foreach (var point in Waypoints)
        {
            point.TimeSeconds *= factor;
        }
    }

    /// <summary>
    /// Samples the forward path into piecewise-linear points at roughly
    /// <paramref name="samplesPerSecond"/> samples per second (total points bounded).
    /// </summary>
    public IReadOnlyList<AnalogTrajectoryPoint> SampleForward(int samplesPerSecond = DefaultSamplesPerSecond)
    {
        var errors = Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Trajectory is invalid: {string.Join("; ", errors)}");
        }

        return SampleForwardCore(samplesPerSecond, MaxSampledPoints, out _, out _);
    }

    /// <summary>
    /// Returns the points passed to <see cref="AnalogMotionEngine"/> for playback, with the
    /// configured direction applied (Reverse mirrors time; PingPong appends the return leg).
    /// </summary>
    public IReadOnlyList<AnalogTrajectoryPoint> BuildPlaybackPoints(int samplesPerSecond = DefaultSamplesPerSecond)
    {
        var forward = SampleForward(samplesPerSecond);
        var duration = forward[^1].TimeSeconds;
        switch (Direction)
        {
            case TrajectoryPlaybackDirection.Reverse:
            {
                var reversed = new List<AnalogTrajectoryPoint>(forward.Count);
                for (var i = forward.Count - 1; i >= 0; i--)
                {
                    reversed.Add(new AnalogTrajectoryPoint(duration - forward[i].TimeSeconds, forward[i].X, forward[i].Y));
                }

                return reversed;
            }

            case TrajectoryPlaybackDirection.PingPong:
            {
                var doubled = new List<AnalogTrajectoryPoint>((forward.Count * 2) - 1);
                doubled.AddRange(forward);
                for (var i = forward.Count - 2; i >= 0; i--)
                {
                    doubled.Add(new AnalogTrajectoryPoint((2 * duration) - forward[i].TimeSeconds, forward[i].X, forward[i].Y));
                }

                return doubled;
            }

            default:
                return forward;
        }
    }

    private List<AnalogTrajectoryPoint> SampleForwardCore(
        int samplesPerSecond,
        int maxPoints,
        out bool leftRange,
        out int excursionSegment)
    {
        leftRange = false;
        excursionSegment = -1;
        var points = Waypoints!;
        var samples = new List<AnalogTrajectoryPoint> { new(points[0].TimeSeconds, points[0].X, points[0].Y) };
        var rate = Math.Clamp(samplesPerSecond, 1, 1000);
        for (var i = 0; i < points.Count - 1; i++)
        {
            var from = points[i];
            var to = points[i + 1];
            var span = to.TimeSeconds - from.TimeSeconds;
            var bezier = from.Segment == TrajectorySegmentKind.CubicBezier;
            var steps = bezier
                ? Math.Clamp((int)Math.Ceiling(span * rate), 2, 512)
                : 1;
            var remainingBudget = maxPoints - samples.Count;
            if (steps > Math.Max(1, remainingBudget))
            {
                steps = Math.Max(1, remainingBudget);
            }

            for (var step = 1; step <= steps; step++)
            {
                var u = step / (double)steps;
                var (x, y) = EvaluateSegment(from, to, u, bezier);
                if (!WithinStickRange(x, y))
                {
                    leftRange = true;
                    excursionSegment = i;
                }

                samples.Add(new AnalogTrajectoryPoint(
                    from.TimeSeconds + (span * u),
                    x,
                    y));
            }
        }

        return samples;
    }

    private static (double X, double Y) EvaluateSegment(
        TrajectoryWaypoint from,
        TrajectoryWaypoint to,
        double u,
        bool bezier)
    {
        if (!bezier)
        {
            return (from.X + ((to.X - from.X) * u), from.Y + ((to.Y - from.Y) * u));
        }

        var c1x = from.X + from.OutHandleX;
        var c1y = from.Y + from.OutHandleY;
        var c2x = to.X + to.InHandleX;
        var c2y = to.Y + to.InHandleY;
        var inv = 1.0 - u;
        var b0 = inv * inv * inv;
        var b1 = 3 * inv * inv * u;
        var b2 = 3 * inv * u * u;
        var b3 = u * u * u;
        return (
            (b0 * from.X) + (b1 * c1x) + (b2 * c2x) + (b3 * to.X),
            (b0 * from.Y) + (b1 * c1y) + (b2 * c2y) + (b3 * to.Y));
    }

    private static (double X, double Y) RotateVector(double x, double y, double cos, double sin) =>
        ((x * cos) - (y * sin), (x * sin) + (y * cos));

    private static bool WithinStickRange(double x, double y) =>
        double.IsFinite(x) && double.IsFinite(y)
        && x is >= -1.0000001 and <= 1.0000001
        && y is >= -1.0000001 and <= 1.0000001;

    private static void ValidateKey(InputKey key, string role, List<string> errors)
    {
        if (!Enum.IsDefined(key))
        {
            errors.Add($"Trajectory {role} key '{key}' is not supported.");
        }
    }
}

/// <summary>Built-in reusable trajectory shapes; callers clone and assign a fresh id before saving.</summary>
public static class TrajectoryTemplates
{
    public const string CircleSweepKey = "circle-sweep";
    public const string FigureEightKey = "figure-eight";
    public const string FlickAndBackKey = "flick-and-back";
    public const string SlowPanKey = "slow-pan";
    public const string SlalomSweepKey = "slalom-sweep";

    /// <summary>Returns fresh template definitions in display order.</summary>
    public static IReadOnlyList<AnalogTrajectoryDefinition> All() => new[]
    {
        CreateCircleSweep(),
        CreateFigureEight(),
        CreateFlickAndBack(),
        CreateSlowPan(),
        CreateSlalomSweep(),
    };

    public static AnalogTrajectoryDefinition? Create(string key) =>
        key switch
        {
            CircleSweepKey => CreateCircleSweep(),
            FigureEightKey => CreateFigureEight(),
            FlickAndBackKey => CreateFlickAndBack(),
            SlowPanKey => CreateSlowPan(),
            SlalomSweepKey => CreateSlalomSweep(),
            _ => null,
        };

    private static AnalogTrajectoryDefinition CreateCircleSweep()
    {
        const double radius = 0.6;
        const double kappa = 0.5522847498;
        var handle = radius * kappa;
        var points = new List<TrajectoryWaypoint>
        {
            CirclePoint(0.0, 0, radius, handle),
            CirclePoint(0.75, 90, radius, handle),
            CirclePoint(1.5, 180, radius, handle),
            CirclePoint(2.25, 270, radius, handle),
            CirclePoint(3.0, 360, radius, handle),
        };
        points[^1].Segment = TrajectorySegmentKind.Linear;

        return new AnalogTrajectoryDefinition
        {
            Id = "template-circle-sweep",
            Name = "Circle sweep (loop)",
            Stick = AnalogStickId.Right,
            Waypoints = points,
            Loop = true,
            Direction = TrajectoryPlaybackDirection.Forward,
        };
    }

    private static TrajectoryWaypoint CirclePoint(double time, double degrees, double radius, double handle)
    {
        var radians = degrees * Math.PI / 180.0;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        return new TrajectoryWaypoint
        {
            TimeSeconds = time,
            X = radius * cos,
            Y = radius * sin,
            Segment = TrajectorySegmentKind.CubicBezier,
            OutHandleX = -handle * sin,
            OutHandleY = handle * cos,
            InHandleX = handle * sin,
            InHandleY = -handle * cos,
        };
    }

    private static AnalogTrajectoryDefinition CreateFigureEight()
    {
        var points = new List<TrajectoryWaypoint>();
        const int steps = 16;
        const double duration = 4.0;
        for (var i = 0; i <= steps; i++)
        {
            var angle = 2 * Math.PI * i / steps;
            points.Add(new TrajectoryWaypoint
            {
                TimeSeconds = duration * i / steps,
                X = Math.Round(0.6 * Math.Sin(angle), 9),
                Y = Math.Round(0.4 * Math.Sin(2 * angle), 9),
                Segment = TrajectorySegmentKind.Linear,
            });
        }

        return new AnalogTrajectoryDefinition
        {
            Id = "template-figure-eight",
            Name = "Figure eight",
            Stick = AnalogStickId.Right,
            Waypoints = points,
            Loop = true,
        };
    }

    private static AnalogTrajectoryDefinition CreateFlickAndBack() => new()
    {
        Id = "template-flick-and-back",
        Name = "Flick right and back",
        Stick = AnalogStickId.Right,
        Waypoints = new List<TrajectoryWaypoint>
        {
            new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
            new() { TimeSeconds = 0.12, X = 0.85, Y = 0.05 },
            new() { TimeSeconds = 0.3, X = 0.85, Y = 0.05 },
            new() { TimeSeconds = 0.5, X = 0.0, Y = 0.0 },
        },
    };

    private static AnalogTrajectoryDefinition CreateSlowPan() => new()
    {
        Id = "template-slow-pan",
        Name = "Slow pan (left stick)",
        Stick = AnalogStickId.Left,
        Waypoints = new List<TrajectoryWaypoint>
        {
            new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
            new() { TimeSeconds = 1.5, X = 0.8, Y = 0.1 },
            new() { TimeSeconds = 3.0, X = 0.0, Y = 0.0 },
        },
    };

    private static AnalogTrajectoryDefinition CreateSlalomSweep() => new()
    {
        Id = "template-slalom-sweep",
        Name = "Slalom sweep",
        Stick = AnalogStickId.Left,
        Waypoints = new List<TrajectoryWaypoint>
        {
            new() { TimeSeconds = 0.0, X = -0.7, Y = 0.0 },
            new() { TimeSeconds = 0.75, X = -0.35, Y = 0.6 },
            new() { TimeSeconds = 1.5, X = 0.0, Y = 0.0 },
            new() { TimeSeconds = 2.25, X = 0.35, Y = -0.6 },
            new() { TimeSeconds = 3.0, X = 0.7, Y = 0.0 },
        },
    };
}

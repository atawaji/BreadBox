namespace Bread.Core.Analog;

using System.Text.Json.Serialization;
using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>Direction policy used when a key-driven stick moves between directions.</summary>
public enum CircularDirection
{
    /// <summary>Take the shortest angular path; exactly opposite directions go clockwise.</summary>
    ShortestPath,

    /// <summary>Sweep clockwise (decreasing angle in standard stick coordinates).</summary>
    Clockwise,

    /// <summary>Sweep counterclockwise (increasing angle in standard stick coordinates).</summary>
    CounterClockwise,
}

/// <summary>Direction of an explicit full 360-degree stick rotation action.</summary>
public enum FullRotationDirection
{
    Clockwise,
    CounterClockwise,
}

/// <summary>Easing profile applied to circular and radial keyboard transitions.</summary>
public enum CircularEasingKind
{
    Linear,
    EaseIn,
    EaseOut,
    EaseInOut,
    Custom,
}

/// <summary>How an in-progress transition reacts when new direction input arrives.</summary>
public enum CircularInterruptionPolicy
{
    /// <summary>Replace the current transition, starting from the currently emitted position.</summary>
    Replace,

    /// <summary>Queue the new direction (bounded) and play it after the current transition.</summary>
    Queue,

    /// <summary>Cancel the in-progress transition and jump to the requested position immediately.</summary>
    Cancel,
}

/// <summary>Whether the optional enable key enables circular motion while held or as a toggle.</summary>
public enum CircularEnableMode
{
    Held,
    Toggle,
}

/// <summary>Selects whether transition duration is expressed as a half-turn time or angular speed.</summary>
public enum CircularDurationMode
{
    /// <summary>Duration scales linearly from a configured time for a 180 degree turn.</summary>
    HalfTurnDuration,

    /// <summary>Duration is angle divided by a configured angular speed in degrees per second.</summary>
    AngularSpeed,
}

/// <summary>Easing evaluation shared by the engine, tests and UI previews.</summary>
public static class CircularMotionMath
{
    public static double Ease(
        CircularEasingKind kind,
        double t,
        double acceleration = 0.3,
        double deceleration = 0.3)
    {
        var x = double.IsFinite(t) ? Math.Clamp(t, 0.0, 1.0) : 0.0;
        return kind switch
        {
            CircularEasingKind.Linear => x,
            CircularEasingKind.EaseIn => x * x,
            CircularEasingKind.EaseOut => 1.0 - ((1.0 - x) * (1.0 - x)),
            CircularEasingKind.EaseInOut => x < 0.5
                ? 2.0 * x * x
                : 1.0 - (Math.Pow((-2.0 * x) + 2.0, 2.0) / 2.0),
            CircularEasingKind.Custom => Custom(x, acceleration, deceleration),
            _ => x,
        };
    }

    private static double Custom(double t, double acceleration, double deceleration)
    {
        var a = double.IsFinite(acceleration) ? Math.Clamp(acceleration, 0.0, 1.0) : 0.0;
        var d = double.IsFinite(deceleration) ? Math.Clamp(deceleration, 0.0, 1.0) : 0.0;
        if (a + d > 1.0 && a + d > 0)
        {
            var scale = 1.0 / (a + d);
            a *= scale;
            d *= scale;
        }

        var coast = 1.0 - a - d;
        var area = (0.5 * a) + coast + (0.5 * d);
        if (area <= 1e-12)
        {
            return t;
        }

        double distance;
        if (a > 0 && t < a)
        {
            distance = 0.5 * (t * t) / a;
        }
        else if (coast >= 0 && t < 1.0 - d)
        {
            distance = (0.5 * a) + (t - a);
        }
        else if (d > 0)
        {
            var remaining = Math.Max(0.0, 1.0 - t);
            distance = area - (0.5 * (remaining * remaining) / d);
        }
        else
        {
            distance = area;
        }

        return Math.Clamp(distance / area, 0.0, 1.0);
    }
}

/// <summary>
/// Per-stick circular-motion configuration. All defaults are the Phase 3 defaults: Off,
/// shortest path, 120 ms per half turn, linear easing and replacement interruption.
/// </summary>
[Serializable]
[XmlType("circularMotion")]
public sealed class StickCircularMotionSettings
{
    public const double DefaultHalfTurnDurationMs = 120.0;
    public const double DefaultAngularSpeedDegreesPerSecond = 1500.0;
    public const double DefaultRadialDurationMs = 60.0;
    public const int DefaultQueueCapacity = 4;

    /// <summary>Off by default. When off, key-driven movement is emitted immediately.</summary>
    public bool Enabled { get; set; }

    public CircularDirection Direction { get; set; } = CircularDirection.ShortestPath;

    public CircularDurationMode DurationMode { get; set; } = CircularDurationMode.HalfTurnDuration;

    public double HalfTurnDurationMs { get; set; } = DefaultHalfTurnDurationMs;

    public double AngularSpeedDegreesPerSecond { get; set; } = DefaultAngularSpeedDegreesPerSecond;

    public CircularEasingKind Easing { get; set; } = CircularEasingKind.Linear;

    public double CustomAcceleration { get; set; } = 0.3;

    public double CustomDeceleration { get; set; } = 0.3;

    public CircularInterruptionPolicy InterruptionPolicy { get; set; } = CircularInterruptionPolicy.Replace;

    public int QueueCapacity { get; set; } = DefaultQueueCapacity;

    /// <summary>Optional physical key that enables circular motion. None means always enabled when On.</summary>
    public InputKey EnableKey { get; set; } = InputKey.None;

    public CircularEnableMode EnableKeyMode { get; set; } = CircularEnableMode.Held;

    [XmlIgnore]
    [JsonIgnore]
    public bool HasEnableKey => EnableKey != InputKey.None;

    [XmlIgnore]
    [JsonIgnore]
    public bool IsDefault =>
        !Enabled
        && Direction == CircularDirection.ShortestPath
        && DurationMode == CircularDurationMode.HalfTurnDuration
        && Math.Abs(HalfTurnDurationMs - DefaultHalfTurnDurationMs) < 1e-9
        && Math.Abs(AngularSpeedDegreesPerSecond - DefaultAngularSpeedDegreesPerSecond) < 1e-9
        && Easing == CircularEasingKind.Linear
        && Math.Abs(CustomAcceleration - 0.3) < 1e-9
        && Math.Abs(CustomDeceleration - 0.3) < 1e-9
        && InterruptionPolicy == CircularInterruptionPolicy.Replace
        && QueueCapacity == DefaultQueueCapacity
        && EnableKey == InputKey.None
        && EnableKeyMode == CircularEnableMode.Held;

    public double GetDurationSecondsForAngle(double angleDegrees)
    {
        var angle = Math.Abs(angleDegrees);
        if (!double.IsFinite(angle) || angle <= 1e-9)
        {
            return 0;
        }

        if (DurationMode == CircularDurationMode.AngularSpeed)
        {
            var speed = double.IsFinite(AngularSpeedDegreesPerSecond) && AngularSpeedDegreesPerSecond > 0
                ? AngularSpeedDegreesPerSecond
                : DefaultAngularSpeedDegreesPerSecond;
            return angle / speed;
        }

        var halfTurn = double.IsFinite(HalfTurnDurationMs) && HalfTurnDurationMs > 0
            ? HalfTurnDurationMs
            : DefaultHalfTurnDurationMs;
        return (angle / 180.0) * (halfTurn / 1000.0);
    }

    public double Ease(double progress) =>
        CircularMotionMath.Ease(Easing, progress, CustomAcceleration, CustomDeceleration);

    public StickCircularMotionSettings Clone() => new()
    {
        Enabled = Enabled,
        Direction = Direction,
        DurationMode = DurationMode,
        HalfTurnDurationMs = HalfTurnDurationMs,
        AngularSpeedDegreesPerSecond = AngularSpeedDegreesPerSecond,
        Easing = Easing,
        CustomAcceleration = CustomAcceleration,
        CustomDeceleration = CustomDeceleration,
        InterruptionPolicy = InterruptionPolicy,
        QueueCapacity = QueueCapacity,
        EnableKey = EnableKey,
        EnableKeyMode = EnableKeyMode,
    };

    public void CopyFrom(StickCircularMotionSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Enabled = other.Enabled;
        Direction = other.Direction;
        DurationMode = other.DurationMode;
        HalfTurnDurationMs = other.HalfTurnDurationMs;
        AngularSpeedDegreesPerSecond = other.AngularSpeedDegreesPerSecond;
        Easing = other.Easing;
        CustomAcceleration = other.CustomAcceleration;
        CustomDeceleration = other.CustomDeceleration;
        InterruptionPolicy = other.InterruptionPolicy;
        QueueCapacity = other.QueueCapacity;
        EnableKey = other.EnableKey;
        EnableKeyMode = other.EnableKeyMode;
    }

    public IReadOnlyList<string> Validate(string label)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Direction))
        {
            errors.Add($"{label}: direction '{Direction}' is not supported.");
        }

        if (!Enum.IsDefined(DurationMode))
        {
            errors.Add($"{label}: duration mode '{DurationMode}' is not supported.");
        }

        if (!double.IsFinite(HalfTurnDurationMs) || HalfTurnDurationMs is <= 0 or > 10000)
        {
            errors.Add($"{label}: half-turn duration must be between 0 and 10000 ms.");
        }

        if (!double.IsFinite(AngularSpeedDegreesPerSecond) || AngularSpeedDegreesPerSecond is <= 0 or > 100000)
        {
            errors.Add($"{label}: angular speed must be between 0 and 100000 degrees per second.");
        }

        if (!Enum.IsDefined(Easing))
        {
            errors.Add($"{label}: easing '{Easing}' is not supported.");
        }

        if (!double.IsFinite(CustomAcceleration) || CustomAcceleration is < 0 or > 1)
        {
            errors.Add($"{label}: custom acceleration must be between 0 and 1.");
        }

        if (!double.IsFinite(CustomDeceleration) || CustomDeceleration is < 0 or > 1)
        {
            errors.Add($"{label}: custom deceleration must be between 0 and 1.");
        }

        if (!Enum.IsDefined(InterruptionPolicy))
        {
            errors.Add($"{label}: interruption policy '{InterruptionPolicy}' is not supported.");
        }

        if (QueueCapacity is < 1 or > 64)
        {
            errors.Add($"{label}: queue capacity must be between 1 and 64.");
        }

        if (!Enum.IsDefined(EnableKey))
        {
            errors.Add($"{label}: enable key '{EnableKey}' is not supported.");
        }

        if (!Enum.IsDefined(EnableKeyMode))
        {
            errors.Add($"{label}: enable-key mode '{EnableKeyMode}' is not supported.");
        }

        return errors;
    }
}

/// <summary>Per-stick circular-motion configuration for the left and right sticks.</summary>
[Serializable]
public sealed class AnalogCircularMotionProfile
{
    [XmlElement("leftStick")]
    public StickCircularMotionSettings LeftStick { get; set; } = new();

    [XmlElement("rightStick")]
    public StickCircularMotionSettings RightStick { get; set; } = new();

    public StickCircularMotionSettings GetStick(AnalogStickId stick) =>
        stick == AnalogStickId.Left ? LeftStick : RightStick;

    public void SetStick(AnalogStickId stick, StickCircularMotionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (stick == AnalogStickId.Left)
        {
            LeftStick = settings;
        }
        else
        {
            RightStick = settings;
        }
    }

    public AnalogCircularMotionProfile Clone() => new()
    {
        LeftStick = LeftStick?.Clone() ?? new StickCircularMotionSettings(),
        RightStick = RightStick?.Clone() ?? new StickCircularMotionSettings(),
    };

    public void CopyFrom(AnalogCircularMotionProfile other)
    {
        ArgumentNullException.ThrowIfNull(other);
        LeftStick ??= new StickCircularMotionSettings();
        RightStick ??= new StickCircularMotionSettings();
        LeftStick.CopyFrom(other.LeftStick ?? new StickCircularMotionSettings());
        RightStick.CopyFrom(other.RightStick ?? new StickCircularMotionSettings());
    }

    public bool IsDefault =>
        (LeftStick ?? new StickCircularMotionSettings()).IsDefault
        && (RightStick ?? new StickCircularMotionSettings()).IsDefault;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (LeftStick is null)
        {
            errors.Add("Left stick circular motion configuration is missing.");
        }
        else
        {
            errors.AddRange(LeftStick.Validate("Left stick circular motion"));
        }

        if (RightStick is null)
        {
            errors.Add("Right stick circular motion configuration is missing.");
        }
        else
        {
            errors.AddRange(RightStick.Validate("Right stick circular motion"));
        }

        return errors;
    }
}

/// <summary>Snapshot of the circular-motion state of one stick for UI and diagnostics.</summary>
public readonly record struct CircularStickState(
    AnalogStickId Stick,
    bool Enabled,
    bool GateOpen,
    bool EffectiveEnabled,
    bool Transitioning,
    bool Rotating,
    int QueuedTransitions,
    double RequestedX,
    double RequestedY,
    double EmittedX,
    double EmittedY)
{
    public bool Effective => EffectiveEnabled;
}

/// <summary>Opt-in diagnostic record of requested and emitted stick positions.</summary>
public readonly record struct CircularMotionDiagnosticEntry(
    long TimestampTicks,
    AnalogStickId Stick,
    double RequestedX,
    double RequestedY,
    double EmittedX,
    double EmittedY);

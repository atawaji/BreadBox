namespace Bread.Core.Analog;

/// <summary>The virtual controller stick a calibration or movement source targets.</summary>
public enum AnalogStickId
{
    Left,
    Right,
}

/// <summary>Boundary shape used when normalizing a two-axis stick deflection.</summary>
public enum StickBoundaryMode
{
    /// <summary>Circular boundary: a diagonal is scaled so the radial magnitude never exceeds 1.</summary>
    Circular,

    /// <summary>Square boundary: each axis is bounded independently to [-1, 1].</summary>
    Square,
}

/// <summary>
/// Calibration and response configuration for one analogue axis. Raw values are expected in
/// the same units as <see cref="Center"/>, <see cref="RangeMin"/> and <see cref="RangeMax"/>
/// (the runtime feeds normalized 16-bit values in [-1, 1]).
/// </summary>
/// <remarks>
/// This is a software-only calibration: it transforms values in Bread before they are written
/// to a virtual controller. It never alters physical device firmware or OS-level calibration.
/// </remarks>
public sealed class AnalogAxisCalibration
{
    /// <summary>Raw value reported when the axis is at rest.</summary>
    public double Center { get; init; }

    /// <summary>Raw value reported at full negative deflection.</summary>
    public double RangeMin { get; init; } = -1.0;

    /// <summary>Raw value reported at full positive deflection.</summary>
    public double RangeMax { get; init; } = 1.0;

    public bool Invert { get; init; }

    /// <summary>Axial deadzone in normalized [0, 1] units.</summary>
    public double Deadzone { get; init; }

    /// <summary>Axial anti-deadzone (minimum active output) in normalized [0, 1] units.</summary>
    public double AntiDeadzone { get; init; }

    /// <summary>Output ceiling in [0.01, 1]. Values above this are capped.</summary>
    public double Saturation { get; init; } = 1.0;

    /// <summary>Multiplier applied to normalized magnitude before the response curve.</summary>
    public double Sensitivity { get; init; } = 1.0;

    public ResponseCurveDefinition ResponseCurve { get; init; } = ResponseCurveDefinition.Linear();

    /// <summary>Converts a raw reading into a calibrated, inverted normalized value in [-1, 1].</summary>
    public double NormalizeRaw(double raw)
    {
        if (!double.IsFinite(raw))
        {
            return 0;
        }

        double normalized;
        if (raw >= Center)
        {
            var positiveSpan = RangeMax - Center;
            normalized = positiveSpan > 1e-9 ? (raw - Center) / positiveSpan : 0;
        }
        else
        {
            var negativeSpan = Center - RangeMin;
            normalized = negativeSpan > 1e-9 ? (raw - Center) / negativeSpan : 0;
        }

        normalized = Math.Clamp(normalized, -1.0, 1.0);
        return Invert ? -normalized : normalized;
    }

    /// <summary>
    /// Applies deadzone, anti-deadzone, sensitivity, response curve and saturation to an
    /// already normalized value in [-1, 1].
    /// </summary>
    public double ProcessNormalized(double normalized)
    {
        if (!double.IsFinite(normalized))
        {
            return 0;
        }

        var clamped = Math.Clamp(normalized, -1.0, 1.0);
        var magnitude = Math.Abs(clamped);
        var sign = Math.Sign(clamped);
        if (magnitude <= 1e-12)
        {
            return 0;
        }

        // Radial/axial deadzone removes the low end, rescaling the remaining range to [0, 1].
        var deadzone = Math.Clamp(Deadzone, 0.0, 0.95);
        if (magnitude <= deadzone)
        {
            return 0;
        }

        if (deadzone > 0)
        {
            magnitude = (magnitude - deadzone) / (1.0 - deadzone);
        }

        // Sensitivity scales before the response curve; both operate in [0, 1].
        magnitude = Math.Clamp(magnitude * Math.Max(0.0, Sensitivity), 0.0, 1.0);

        if (magnitude <= 1e-12)
        {
            return 0;
        }

        magnitude = ResponseCurve.EvaluateMagnitude(magnitude);

        // Anti-deadzone lifts the smallest active output to a floor so the virtual stick
        // leaves its deadzone decisively after threshold.
        var antiDeadzone = Math.Clamp(AntiDeadzone, 0.0, 0.95);
        if (antiDeadzone > 0 && magnitude > 0)
        {
            magnitude = antiDeadzone + ((1.0 - antiDeadzone) * magnitude);
        }

        magnitude = Math.Min(magnitude, Math.Clamp(Saturation, 0.01, 1.0));
        return Math.Clamp(sign * magnitude, -1.0, 1.0);
    }

    /// <summary>Full per-axis pipeline from raw reading to bounded normalized output.</summary>
    public double ProcessRaw(double raw)
    {
        var normalized = NormalizeRaw(raw);
        return ProcessNormalized(normalized);
    }

    public IReadOnlyList<string> Validate(string label)
    {
        var errors = new List<string>();
        if (!double.IsFinite(Center) || !double.IsFinite(RangeMin) || !double.IsFinite(RangeMax))
        {
            errors.Add($"{label}: center and range values must be finite.");
            return errors;
        }

        if (RangeMax <= Center || Center <= RangeMin)
        {
            errors.Add($"{label}: range must satisfy RangeMin < Center < RangeMax.");
        }

        if (!double.IsFinite(Deadzone) || Deadzone is < 0 or >= 1)
        {
            errors.Add($"{label}: deadzone must be between 0 and 0.95.");
        }

        if (!double.IsFinite(AntiDeadzone) || AntiDeadzone is < 0 or >= 1)
        {
            errors.Add($"{label}: anti-deadzone must be between 0 and 0.95.");
        }

        if (!double.IsFinite(Saturation) || Saturation is <= 0 or > 1)
        {
            errors.Add($"{label}: saturation must be in (0, 1].");
        }

        if (!double.IsFinite(Sensitivity) || Sensitivity is < 0 or > 10)
        {
            errors.Add($"{label}: sensitivity must be between 0 and 10.");
        }

        if (ResponseCurve is null)
        {
            errors.Add($"{label}: response curve must not be null.");
        }
        else
        {
            errors.AddRange(ResponseCurve.Validate().Select(error => $"{label}: {error}"));
        }

        return errors;
    }
}

/// <summary>Calibration and response configuration for one analogue trigger.</summary>
public sealed class TriggerCalibration
{
    public double Center { get; init; }
    public double RangeMin { get; init; }
    public double RangeMax { get; init; } = 1.0;
    public bool Invert { get; init; }

    /// <summary>Minimum calibrated value that counts as pressed and starts output.</summary>
    public double Threshold { get; init; } = 0.02;

    public double Deadzone { get; init; }
    public double AntiDeadzone { get; init; }
    public double Sensitivity { get; init; } = 1.0;
    public double Saturation { get; init; } = 1.0;
    public ResponseCurveDefinition ResponseCurve { get; init; } = ResponseCurveDefinition.Linear();

    /// <summary>Converts a raw trigger reading into an unclamped calibrated normalized value.</summary>
    public double NormalizeRaw(double raw)
    {
        if (!double.IsFinite(raw))
        {
            return 0;
        }

        var span = RangeMax - RangeMin;
        var normalized = span > 1e-9 ? (raw - RangeMin) / span : 0;
        normalized = Math.Clamp(normalized, 0.0, 1.0);
        return Invert ? 1.0 - normalized : normalized;
    }

    /// <summary>Returns the calibrated trigger value in [0, 1], or 0 below the threshold.</summary>
    public double ProcessRaw(double raw)
    {
        var normalized = NormalizeRaw(raw);
        var threshold = Math.Clamp(Threshold, 0.0, 0.99);
        if (normalized <= threshold)
        {
            return 0;
        }

        var magnitude = threshold > 0
            ? (normalized - threshold) / (1.0 - threshold)
            : normalized;

        var deadzone = Math.Clamp(Deadzone, 0.0, 0.95);
        if (deadzone > 0)
        {
            if (magnitude <= deadzone)
            {
                return 0;
            }

            magnitude = (magnitude - deadzone) / (1.0 - deadzone);
        }

        magnitude = Math.Clamp(magnitude * Math.Max(0.0, Sensitivity), 0.0, 1.0);
        magnitude = ResponseCurve.EvaluateMagnitude(magnitude);

        var antiDeadzone = Math.Clamp(AntiDeadzone, 0.0, 0.95);
        if (antiDeadzone > 0 && magnitude > 0)
        {
            magnitude = antiDeadzone + ((1.0 - antiDeadzone) * magnitude);
        }

        magnitude = Math.Min(magnitude, Math.Clamp(Saturation, 0.01, 1.0));
        return Math.Clamp(magnitude, 0.0, 1.0);
    }

    public IReadOnlyList<string> Validate(string label)
    {
        var errors = new List<string>();
        if (!double.IsFinite(Center) || !double.IsFinite(RangeMin) || !double.IsFinite(RangeMax))
        {
            errors.Add($"{label}: center and range values must be finite.");
            return errors;
        }

        if (RangeMax <= RangeMin)
        {
            errors.Add($"{label}: trigger range must satisfy RangeMin < RangeMax.");
        }

        if (!double.IsFinite(Threshold) || Threshold is < 0 or >= 1)
        {
            errors.Add($"{label}: threshold must be between 0 and 0.99.");
        }

        if (!double.IsFinite(Deadzone) || Deadzone is < 0 or >= 1)
        {
            errors.Add($"{label}: deadzone must be between 0 and 0.95.");
        }

        if (!double.IsFinite(AntiDeadzone) || AntiDeadzone is < 0 or >= 1)
        {
            errors.Add($"{label}: anti-deadzone must be between 0 and 0.95.");
        }

        if (!double.IsFinite(Sensitivity) || Sensitivity is < 0 or > 10)
        {
            errors.Add($"{label}: sensitivity must be between 0 and 10.");
        }

        if (!double.IsFinite(Saturation) || Saturation is <= 0 or > 1)
        {
            errors.Add($"{label}: saturation must be in (0, 1].");
        }

        if (ResponseCurve is null)
        {
            errors.Add($"{label}: response curve must not be null.");
        }
        else
        {
            errors.AddRange(ResponseCurve.Validate().Select(error => $"{label}: {error}"));
        }

        return errors;
    }
}

/// <summary>Result of calibrating one two-axis stick sample.</summary>
public readonly record struct AnalogStickSample(
    double InputNormalizedX,
    double InputNormalizedY,
    double OutputX,
    double OutputY,
    double OutputMagnitude,
    StickBoundaryMode BoundaryMode)
{
    public short OutputRawX => (short)Math.Clamp(Math.Round(OutputX * (OutputX < 0 ? 32768.0 : 32767.0)), -32768, 32767);
    public short OutputRawY => (short)Math.Clamp(Math.Round(OutputY * (OutputY < 0 ? 32768.0 : 32767.0)), -32768, 32767);
}

/// <summary>Calibration and response configuration for one analogue stick (two axes).</summary>
public sealed class AnalogStickCalibration
{
    public AnalogAxisCalibration X { get; init; } = new();
    public AnalogAxisCalibration Y { get; init; } = new();

    /// <summary>Radial deadzone applied to the combined stick vector in [0, 1].</summary>
    public double RadialDeadzone { get; init; } = 0.05;

    /// <summary>Radial anti-deadzone (minimum active vector magnitude) in [0, 1].</summary>
    public double RadialAntiDeadzone { get; init; }

    public StickBoundaryMode BoundaryMode { get; init; } = StickBoundaryMode.Circular;

    /// <summary>Processes normalized raw readings in [-1, 1] with the configured boundary.</summary>
    public AnalogStickSample Process(double rawX, double rawY) =>
        ProcessWithBoundary(rawX, rawY, BoundaryMode);

    /// <summary>Processes 16-bit stick readings in [-32768, 32767].</summary>
    public AnalogStickSample ProcessRaw16(short rawX, short rawY)
    {
        var normalizedX = rawX / (rawX < 0 ? 32768.0 : 32767.0);
        var normalizedY = rawY / (rawY < 0 ? 32768.0 : 32767.0);
        return Process(normalizedX, normalizedY);
    }

    /// <summary>
    /// Processes normalized raw readings using an explicit boundary so the calibration lab
    /// can compare circular versus square behavior without changing the configuration.
    /// </summary>
    public AnalogStickSample ProcessWithBoundary(double rawX, double rawY, StickBoundaryMode boundaryMode)
    {
        var inputNormalizedX = X.NormalizeRaw(rawX);
        var inputNormalizedY = Y.NormalizeRaw(rawY);
        var normalizedX = inputNormalizedX;
        var normalizedY = inputNormalizedY;

        if (RadialDeadzone > 0)
        {
            var magnitude = Math.Sqrt((normalizedX * normalizedX) + (normalizedY * normalizedY));
            if (magnitude <= RadialDeadzone)
            {
                return new AnalogStickSample(inputNormalizedX, inputNormalizedY, 0, 0, 0, boundaryMode);
            }

            if (magnitude > 1e-12)
            {
                var scale = (magnitude - RadialDeadzone) / (1.0 - RadialDeadzone) / magnitude;
                normalizedX *= scale;
                normalizedY *= scale;
            }
        }

        if (RadialAntiDeadzone > 0)
        {
            var magnitude = Math.Sqrt((normalizedX * normalizedX) + (normalizedY * normalizedY));
            if (magnitude > 1e-12)
            {
                var floor = Math.Clamp(RadialAntiDeadzone, 0.0, 0.95);
                var target = floor + ((1.0 - floor) * Math.Clamp(magnitude, 0.0, 1.0));
                var scale = target / magnitude;
                normalizedX *= scale;
                normalizedY *= scale;
            }
        }

        // Boundary handling happens before the per-axis response so diagonal magnitudes are
        // bounded consistently regardless of response curve.
        ApplyBoundary(ref normalizedX, ref normalizedY, boundaryMode);

        var outputX = X.ProcessNormalized(normalizedX);
        var outputY = Y.ProcessNormalized(normalizedY);

        // A custom response curve can change the relationship between X and Y; enforce the
        // output boundary again so publication always satisfies the shape contract.
        ApplyBoundary(ref outputX, ref outputY, boundaryMode);
        outputX = Math.Clamp(outputX, -1.0, 1.0);
        outputY = Math.Clamp(outputY, -1.0, 1.0);

        var outputMagnitude = Math.Sqrt((outputX * outputX) + (outputY * outputY));
        return new AnalogStickSample(
            inputNormalizedX,
            inputNormalizedY,
            outputX,
            outputY,
            boundaryMode == StickBoundaryMode.Square
                ? Math.Max(Math.Abs(outputX), Math.Abs(outputY))
                : Math.Min(outputMagnitude, 1.0),
            boundaryMode);
    }

    public IReadOnlyList<string> Validate(string label)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(BoundaryMode))
        {
            errors.Add($"{label}: unknown boundary mode '{BoundaryMode}'.");
        }

        if (!double.IsFinite(RadialDeadzone) || RadialDeadzone is < 0 or >= 1)
        {
            errors.Add($"{label}: radial deadzone must be between 0 and 0.95.");
        }

        if (!double.IsFinite(RadialAntiDeadzone) || RadialAntiDeadzone is < 0 or >= 1)
        {
            errors.Add($"{label}: radial anti-deadzone must be between 0 and 0.95.");
        }

        if (X is null)
        {
            errors.Add($"{label}: X axis calibration is missing.");
        }
        else
        {
            errors.AddRange(X.Validate($"{label} X"));
        }

        if (Y is null)
        {
            errors.Add($"{label}: Y axis calibration is missing.");
        }
        else
        {
            errors.AddRange(Y.Validate($"{label} Y"));
        }

        return errors;
    }

    private static void ApplyBoundary(ref double x, ref double y, StickBoundaryMode mode)
    {
        if (mode == StickBoundaryMode.Square)
        {
            x = Math.Clamp(x, -1.0, 1.0);
            y = Math.Clamp(y, -1.0, 1.0);
            return;
        }

        var magnitude = Math.Sqrt((x * x) + (y * y));
        if (magnitude > 1.0 && magnitude > 1e-12)
        {
            var scale = 1.0 / magnitude;
            x *= scale;
            y *= scale;
        }
    }
}

/// <summary>Complete software calibration set for a virtual controller.</summary>
public sealed class AnalogCalibrationProfile
{
    public AnalogStickCalibration LeftStick { get; init; } = new();
    public AnalogStickCalibration RightStick { get; init; } = new();
    public TriggerCalibration LeftTrigger { get; init; } = new();
    public TriggerCalibration RightTrigger { get; init; } = new();

    public AnalogStickCalibration GetStick(AnalogStickId stick) =>
        stick == AnalogStickId.Left ? LeftStick : RightStick;

    public TriggerCalibration GetTrigger(bool right) =>
        right ? RightTrigger : LeftTrigger;

    /// <summary>Converts a normalized stick sample into 16-bit signed output values.</summary>
    public (short X, short Y) ProcessStick(AnalogStickId stick, double rawX, double rawY)
    {
        var sample = GetStick(stick).Process(rawX, rawY);
        return (sample.OutputRawX, sample.OutputRawY);
    }

    /// <summary>Converts a normalized trigger reading into a 0-255 output value.</summary>
    public byte ProcessTrigger(bool right, double raw)
    {
        var value = GetTrigger(right).ProcessRaw(raw);
        return (byte)Math.Clamp(Math.Round(value * byte.MaxValue), 0, byte.MaxValue);
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (LeftStick is null)
        {
            errors.Add("Left stick calibration is missing.");
        }
        else
        {
            errors.AddRange(LeftStick.Validate("Left stick"));
        }

        if (RightStick is null)
        {
            errors.Add("Right stick calibration is missing.");
        }
        else
        {
            errors.AddRange(RightStick.Validate("Right stick"));
        }

        if (LeftTrigger is null)
        {
            errors.Add("Left trigger calibration is missing.");
        }
        else
        {
            errors.AddRange(LeftTrigger.Validate("Left trigger"));
        }

        if (RightTrigger is null)
        {
            errors.Add("Right trigger calibration is missing.");
        }
        else
        {
            errors.AddRange(RightTrigger.Validate("Right trigger"));
        }

        return errors;
    }

    public static AnalogCalibrationProfile Default => new();
}

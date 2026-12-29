namespace Bread.Core.Analog;

/// <summary>Built-in response curve shapes plus a user defined piecewise curve.</summary>
public enum ResponseCurveKind
{
    Linear,
    Exponential,
    Sqrt,
    Smooth,
    Custom,
}

/// <summary>A normalized point on a custom response curve.</summary>
public readonly record struct ResponseCurvePoint(double X, double Y);

/// <summary>
/// A monotonic-input response curve mapping a normalized input magnitude in [0, 1] to a
/// normalized output magnitude. Pure and deterministic; used by both analogue calibration
/// and mouse-to-stick processing.
/// </summary>
public sealed class ResponseCurveDefinition
{
    public ResponseCurveKind Kind { get; init; } = ResponseCurveKind.Linear;

    /// <summary>
    /// Piecewise-linear control points used when <see cref="Kind"/> is
    /// <see cref="ResponseCurveKind.Custom"/>. Points must be ordered by strictly increasing X.
    /// </summary>
    public IReadOnlyList<ResponseCurvePoint> Points { get; init; } = Array.Empty<ResponseCurvePoint>();

    public static ResponseCurveDefinition Linear() => new() { Kind = ResponseCurveKind.Linear };

    public static ResponseCurveDefinition Exponential() => new() { Kind = ResponseCurveKind.Exponential };

    public static ResponseCurveDefinition Sqrt() => new() { Kind = ResponseCurveKind.Sqrt };

    public static ResponseCurveDefinition Smooth() => new() { Kind = ResponseCurveKind.Smooth };

    public static ResponseCurveDefinition Custom(params ResponseCurvePoint[] points) =>
        new() { Kind = ResponseCurveKind.Custom, Points = points };

    /// <summary>Evaluates the curve for an unsigned input magnitude, clamped to [0, 1].</summary>
    public double EvaluateMagnitude(double magnitude)
    {
        var input = Math.Clamp(double.IsFinite(magnitude) ? magnitude : 0.0, 0.0, 1.0);
        return Kind switch
        {
            ResponseCurveKind.Exponential => input * input,
            ResponseCurveKind.Sqrt => Math.Sqrt(input),
            ResponseCurveKind.Smooth => input * input * (3.0 - 2.0 * input),
            ResponseCurveKind.Custom => EvaluateCustom(input),
            _ => input,
        };
    }

    /// <summary>Evaluates the curve for a signed input in [-1, 1], preserving the sign.</summary>
    public double Evaluate(double input)
    {
        var clamped = Math.Clamp(double.IsFinite(input) ? input : 0.0, -1.0, 1.0);
        if (clamped == 0)
        {
            return 0;
        }

        return Math.Sign(clamped) * EvaluateMagnitude(Math.Abs(clamped));
    }

    /// <summary>Returns samples across [0, 1] for curve editors and diagnostics.</summary>
    public IReadOnlyList<ResponseCurvePoint> Sample(int count = 32)
    {
        count = Math.Clamp(count, 2, 512);
        var samples = new List<ResponseCurvePoint>(count);
        for (var i = 0; i < count; i++)
        {
            var x = i / (double)(count - 1);
            samples.Add(new ResponseCurvePoint(x, EvaluateMagnitude(x)));
        }

        return samples;
    }

    /// <summary>Validates the curve configuration.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Kind))
        {
            errors.Add($"Unknown response curve kind '{Kind}'.");
        }

        if (Kind == ResponseCurveKind.Custom)
        {
            if (Points.Count < 2)
            {
                errors.Add("A custom response curve needs at least two points.");
                return errors;
            }

            var previousX = double.NegativeInfinity;
            for (var i = 0; i < Points.Count; i++)
            {
                var point = Points[i];
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                {
                    errors.Add($"Custom response curve point {i} has a non-finite value.");
                    continue;
                }

                if (point.X is < 0 or > 1 || point.Y is < 0 or > 1)
                {
                    errors.Add($"Custom response curve point {i} ({point.X}, {point.Y}) is outside [0, 1].");
                }

                if (point.X <= previousX)
                {
                    errors.Add($"Custom response curve point {i} must have a strictly increasing X value.");
                }

                previousX = point.X;
            }
        }

        return errors;
    }

    private double EvaluateCustom(double input)
    {
        if (Points.Count == 0)
        {
            return input;
        }

        var ordered = Points
            .Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y))
            .OrderBy(p => p.X)
            .ToList();
        if (ordered.Count == 0)
        {
            return input;
        }

        if (input <= ordered[0].X)
        {
            return Math.Clamp(ordered[0].Y, 0.0, 1.0);
        }

        if (input >= ordered[^1].X)
        {
            return Math.Clamp(ordered[^1].Y, 0.0, 1.0);
        }

        for (var i = 1; i < ordered.Count; i++)
        {
            var left = ordered[i - 1];
            var right = ordered[i];
            if (input > right.X)
            {
                continue;
            }

            var span = right.X - left.X;
            if (span <= 0)
            {
                return Math.Clamp(right.Y, 0.0, 1.0);
            }

            var t = (input - left.X) / span;
            return Math.Clamp(left.Y + ((right.Y - left.Y) * t), 0.0, 1.0);
        }

        return Math.Clamp(ordered[^1].Y, 0.0, 1.0);
    }
}

namespace Bread.Core.Tests;

using Bread.Core.Analog;

public class AnalogCalibrationTests
{
    private static AnalogStickCalibration Stick(
        double radialDeadzone = 0,
        StickBoundaryMode boundary = StickBoundaryMode.Circular,
        AnalogAxisCalibration? x = null,
        AnalogAxisCalibration? y = null,
        double radialAntiDeadzone = 0) =>
        new()
        {
            RadialDeadzone = radialDeadzone,
            RadialAntiDeadzone = radialAntiDeadzone,
            BoundaryMode = boundary,
            X = x ?? new AnalogAxisCalibration(),
            Y = y ?? new AnalogAxisCalibration(),
        };

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.25, 0.25)]
    [InlineData(0.5, 0.5)]
    [InlineData(1.0, 1.0)]
    public void ResponseCurve_Linear_ReturnsInput(double input, double expected)
    {
        Assert.Equal(expected, ResponseCurveDefinition.Linear().EvaluateMagnitude(input), 6);
    }

    [Fact]
    public void ResponseCurve_Shapes_AreBoundedMonotonicAndSigned()
    {
        var curves = new[]
        {
            ResponseCurveDefinition.Exponential(),
            ResponseCurveDefinition.Sqrt(),
            ResponseCurveDefinition.Smooth(),
            ResponseCurveDefinition.Custom(new ResponseCurvePoint(0, 0), new ResponseCurvePoint(0.4, 0.7), new ResponseCurvePoint(1, 1)),
        };

        foreach (var curve in curves)
        {
            Assert.Empty(curve.Validate());
            var previous = -1.0;
            for (var i = 0; i <= 20; i++)
            {
                var input = i / 20.0;
                var output = curve.EvaluateMagnitude(input);
                Assert.InRange(output, 0.0, 1.0);
                Assert.True(output >= previous - 1e-9, $"{curve.Kind} must be monotonic at {input}");
                previous = output;
                Assert.Equal(-output, curve.Evaluate(-input), 9);
            }

            Assert.Equal(0, curve.Evaluate(double.NaN));
            Assert.Equal(1, curve.Evaluate(50));
            Assert.Equal(-1, curve.Evaluate(-50));
        }

        Assert.Equal(0.25, ResponseCurveDefinition.Exponential().EvaluateMagnitude(0.5), 6);
        Assert.Equal(Math.Sqrt(0.5), ResponseCurveDefinition.Sqrt().EvaluateMagnitude(0.5), 6);
        Assert.Equal(0.5, ResponseCurveDefinition.Smooth().EvaluateMagnitude(0.5), 6);
        Assert.Equal(0.35, ResponseCurveDefinition.Custom(
            new ResponseCurvePoint(0, 0),
            new ResponseCurvePoint(0.5, 0.5),
            new ResponseCurvePoint(1, 1)).EvaluateMagnitude(0.35), 5);
    }

    [Fact]
    public void ResponseCurve_Custom_ValidationRejectsInvalidPoints()
    {
        Assert.NotEmpty(ResponseCurveDefinition.Custom(new ResponseCurvePoint(0, 0)).Validate());
        Assert.NotEmpty(ResponseCurveDefinition.Custom(
            new ResponseCurvePoint(0.6, 0),
            new ResponseCurvePoint(0.4, 1)).Validate());
        Assert.NotEmpty(ResponseCurveDefinition.Custom(
            new ResponseCurvePoint(0, -0.1),
            new ResponseCurvePoint(1, 1)).Validate());
        Assert.NotEmpty(ResponseCurveDefinition.Custom(
            new ResponseCurvePoint(0, 0),
            new ResponseCurvePoint(double.NaN, 1)).Validate());
    }

    [Fact]
    public void AxisCalibration_NormalizesCenterAndRangeWithInversion()
    {
        var axis = new AnalogAxisCalibration
        {
            Center = 0.1,
            RangeMin = -0.8,
            RangeMax = 0.9,
        };

        Assert.Equal(0, axis.NormalizeRaw(0.1), 6);
        Assert.Equal(1, axis.NormalizeRaw(0.9), 6);
        Assert.Equal(-1, axis.NormalizeRaw(-0.8), 6);
        Assert.Equal(0.5, axis.NormalizeRaw(0.5), 6);
        Assert.Equal(-0.5, axis.NormalizeRaw(-0.35), 6);

        var inverted = new AnalogAxisCalibration
        {
            Center = 0.1,
            RangeMin = -0.8,
            RangeMax = 0.9,
            Invert = true,
        };
        Assert.Equal(-1, inverted.NormalizeRaw(0.9), 6);
        Assert.Equal(1, inverted.NormalizeRaw(-0.8), 6);
    }

    [Fact]
    public void AxisCalibration_AppliesDeadzoneAntiDeadzoneSensitivityCurveAndSaturation()
    {
        var deadzoned = new AnalogAxisCalibration { Deadzone = 0.2 };
        Assert.Equal(0, deadzoned.ProcessNormalized(0.1));
        Assert.Equal(0, deadzoned.ProcessNormalized(0.2));
        Assert.Equal(0.5, deadzoned.ProcessNormalized(0.6), 5);

        var anti = new AnalogAxisCalibration { AntiDeadzone = 0.25 };
        Assert.Equal(0, anti.ProcessNormalized(0), 6);
        Assert.Equal(0.250075, anti.ProcessNormalized(0.0001), 6);
        Assert.Equal(0.625, anti.ProcessNormalized(0.5), 5);

        var sensitive = new AnalogAxisCalibration
        {
            Sensitivity = 2,
            ResponseCurve = ResponseCurveDefinition.Exponential(),
            Saturation = 0.8,
        };
        Assert.Equal(0.8, sensitive.ProcessNormalized(1.0), 5);
        Assert.Equal(0.8, sensitive.ProcessNormalized(0.5), 5);
        Assert.Equal(0.25, new AnalogAxisCalibration
        {
            ResponseCurve = ResponseCurveDefinition.Exponential(),
            Saturation = 0.8,
        }.ProcessNormalized(0.5), 5);

        var clamped = new AnalogAxisCalibration { Saturation = 0.5 };
        Assert.Equal(-0.5, clamped.ProcessNormalized(-2.0), 5);
        Assert.Equal(0, clamped.ProcessNormalized(double.NaN));
    }

    [Fact]
    public void StickCalibration_RadialDeadzoneAndBoundaryClampDeflection()
    {
        var circular = Stick(radialDeadzone: 0.2);
        Assert.Equal(0, circular.Process(0.1, 0.1).OutputMagnitude);

        var diagonal = circular.Process(1, 1);
        Assert.InRange(diagonal.OutputMagnitude, 0.0, 1.0 + 1e-9);
        Assert.Equal(diagonal.OutputX, diagonal.OutputY, 6);

        var square = Stick(boundary: StickBoundaryMode.Square).Process(1, 1);
        Assert.Equal(1, square.OutputX, 6);
        Assert.Equal(1, square.OutputY, 6);
        Assert.Equal(1, square.OutputMagnitude, 6);
        Assert.Equal(1.4142, Math.Sqrt(square.OutputX * square.OutputX + square.OutputY * square.OutputY), 3);
    }

    [Fact]
    public void StickCalibration_RadialAntiDeadzoneLiftsCenter()
    {
        var stick = Stick(radialDeadzone: 0.1, radialAntiDeadzone: 0.3);
        var sample = stick.Process(0.4, 0);
        Assert.Equal(0.3 + (0.7 * ((0.4 - 0.1) / 0.9)), sample.OutputX, 5);
        Assert.Equal(0, sample.OutputY, 6);
    }

    [Fact]
    public void StickCalibration_ProcessWithBoundary_AllowsLabComparison()
    {
        var stick = Stick();
        var (circular, square) = (stick.ProcessWithBoundary(1, 1, StickBoundaryMode.Circular),
            stick.ProcessWithBoundary(1, 1, StickBoundaryMode.Square));
        Assert.True(circular.OutputMagnitude <= 1.0);
        Assert.True(Math.Abs(square.OutputX) > Math.Abs(circular.OutputX));
    }

    [Fact]
    public void StickCalibration_ProcessRaw16MatchesSignedScaling()
    {
        var sample = Stick(boundary: StickBoundaryMode.Square).ProcessRaw16(short.MinValue, short.MaxValue);
        Assert.Equal(-1, sample.OutputX, 5);
        Assert.Equal(1, sample.OutputY, 5);
        Assert.Equal(short.MinValue, sample.OutputRawX);
        Assert.Equal(short.MaxValue, sample.OutputRawY);
    }

    [Fact]
    public void TriggerCalibration_AppliesThresholdDeadzoneCurveAndInversion()
    {
        var trigger = new TriggerCalibration
        {
            Center = 0,
            RangeMin = 0,
            RangeMax = 1,
            Threshold = 0.1,
        };
        Assert.Equal(0, trigger.ProcessRaw(0.05));
        Assert.Equal(0, trigger.ProcessRaw(0.1));
        Assert.Equal(0.5, trigger.ProcessRaw(0.55), 5);
        Assert.Equal(1, trigger.ProcessRaw(1), 5);

        var inverted = new TriggerCalibration
        {
            RangeMin = 0,
            RangeMax = 1,
            Invert = true,
            Threshold = 0,
        };
        Assert.Equal(1, inverted.ProcessRaw(0), 5);
        Assert.Equal(0, inverted.ProcessRaw(1), 5);
    }

    [Fact]
    public void CalibrationProfile_ConvertsSticksAndTriggersToDeviceUnits()
    {
        var profile = new AnalogCalibrationProfile
        {
            RightStick = Stick(boundary: StickBoundaryMode.Square, x: new AnalogAxisCalibration { Invert = true }),
            RightTrigger = new TriggerCalibration { RangeMin = 0, RangeMax = 1 },
        };

        var (x, y) = profile.ProcessStick(AnalogStickId.Right, 1, -1);
        Assert.Equal(short.MinValue, x);
        Assert.Equal(short.MinValue, y);
        Assert.Equal(255, profile.ProcessTrigger(true, 1));
        Assert.Equal(0, profile.ProcessTrigger(false, 0));
    }

    [Fact]
    public void CalibrationProfile_ValidationReportsInvalidRanges()
    {
        var invalid = new AnalogCalibrationProfile
        {
            LeftStick = Stick(radialDeadzone: 1.0, x: new AnalogAxisCalibration { Center = 1, RangeMin = 0, RangeMax = 2 }),
            LeftTrigger = new TriggerCalibration { RangeMin = 1, RangeMax = 1, Threshold = 2 },
        };

        Assert.NotEmpty(invalid.Validate());
        Assert.Empty(AnalogCalibrationProfile.Default.Validate());
    }
}

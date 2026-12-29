namespace Bread.Core.Analog;

/// <summary>
/// Deep clone helpers for the immutable analogue calibration model. Reusable analogue
/// configurations and resolved profile previews must never alias a profile's calibration
/// instance, otherwise editing a preview would silently mutate the authored profile.
/// </summary>
public static class AnalogCalibrationCloning
{
    public static AnalogCalibrationProfile Clone(AnalogCalibrationProfile? source)
    {
        source ??= new AnalogCalibrationProfile();
        return new AnalogCalibrationProfile
        {
            LeftStick = Clone(source.LeftStick),
            RightStick = Clone(source.RightStick),
            LeftTrigger = Clone(source.LeftTrigger),
            RightTrigger = Clone(source.RightTrigger),
        };
    }

    public static AnalogStickCalibration Clone(AnalogStickCalibration? source)
    {
        source ??= new AnalogStickCalibration();
        return new AnalogStickCalibration
        {
            X = Clone(source.X),
            Y = Clone(source.Y),
            RadialDeadzone = source.RadialDeadzone,
            RadialAntiDeadzone = source.RadialAntiDeadzone,
            BoundaryMode = source.BoundaryMode,
        };
    }

    public static AnalogAxisCalibration Clone(AnalogAxisCalibration? source)
    {
        source ??= new AnalogAxisCalibration();
        return new AnalogAxisCalibration
        {
            Center = source.Center,
            RangeMin = source.RangeMin,
            RangeMax = source.RangeMax,
            Invert = source.Invert,
            Deadzone = source.Deadzone,
            AntiDeadzone = source.AntiDeadzone,
            Saturation = source.Saturation,
            Sensitivity = source.Sensitivity,
            ResponseCurve = Clone(source.ResponseCurve),
        };
    }

    public static TriggerCalibration Clone(TriggerCalibration? source)
    {
        source ??= new TriggerCalibration();
        return new TriggerCalibration
        {
            Center = source.Center,
            RangeMin = source.RangeMin,
            RangeMax = source.RangeMax,
            Invert = source.Invert,
            Threshold = source.Threshold,
            Deadzone = source.Deadzone,
            AntiDeadzone = source.AntiDeadzone,
            Sensitivity = source.Sensitivity,
            Saturation = source.Saturation,
            ResponseCurve = Clone(source.ResponseCurve),
        };
    }

    public static ResponseCurveDefinition Clone(ResponseCurveDefinition? source)
    {
        source ??= ResponseCurveDefinition.Linear();
        return new ResponseCurveDefinition
        {
            Kind = source.Kind,
            Points = source.Points?.ToArray() ?? Array.Empty<ResponseCurvePoint>(),
        };
    }
}

namespace Bread.Core.Input;

using Bread.Core.Analog;

internal sealed class ResponseCurveDto
{
    public ResponseCurveKind Kind { get; set; } = ResponseCurveKind.Linear;
    public List<ResponseCurvePointDto> Points { get; set; } = new();

    public static ResponseCurveDto FromModel(ResponseCurveDefinition? definition)
    {
        definition ??= ResponseCurveDefinition.Linear();
        return new ResponseCurveDto
        {
            Kind = definition.Kind,
            Points = definition.Points.Select(p => new ResponseCurvePointDto { X = p.X, Y = p.Y }).ToList(),
        };
    }

    public ResponseCurveDefinition ToModel() =>
        new()
        {
            Kind = Kind,
            Points = Points?.Select(p => new ResponseCurvePoint(p.X, p.Y)).ToList()
                ?? new List<ResponseCurvePoint>(),
        };
}

internal sealed class ResponseCurvePointDto
{
    public double X { get; set; }
    public double Y { get; set; }
}

internal sealed class AnalogAxisCalibrationDto
{
    public double Center { get; set; }
    public double RangeMin { get; set; } = -1.0;
    public double RangeMax { get; set; } = 1.0;
    public bool Invert { get; set; }
    public double Deadzone { get; set; }
    public double AntiDeadzone { get; set; }
    public double Saturation { get; set; } = 1.0;
    public double Sensitivity { get; set; } = 1.0;
    public ResponseCurveDto ResponseCurve { get; set; } = ResponseCurveDto.FromModel(null);

    public static AnalogAxisCalibrationDto FromModel(AnalogAxisCalibration axis) => new()
    {
        Center = axis.Center,
        RangeMin = axis.RangeMin,
        RangeMax = axis.RangeMax,
        Invert = axis.Invert,
        Deadzone = axis.Deadzone,
        AntiDeadzone = axis.AntiDeadzone,
        Saturation = axis.Saturation,
        Sensitivity = axis.Sensitivity,
        ResponseCurve = ResponseCurveDto.FromModel(axis.ResponseCurve),
    };

    public AnalogAxisCalibration ToModel() => new()
    {
        Center = Center,
        RangeMin = RangeMin,
        RangeMax = RangeMax,
        Invert = Invert,
        Deadzone = Deadzone,
        AntiDeadzone = AntiDeadzone,
        Saturation = Saturation,
        Sensitivity = Sensitivity,
        ResponseCurve = ResponseCurve?.ToModel() ?? ResponseCurveDefinition.Linear(),
    };
}

internal sealed class TriggerCalibrationDto
{
    public double Center { get; set; }
    public double RangeMin { get; set; }
    public double RangeMax { get; set; } = 1.0;
    public bool Invert { get; set; }
    public double Threshold { get; set; } = 0.02;
    public double Deadzone { get; set; }
    public double AntiDeadzone { get; set; }
    public double Sensitivity { get; set; } = 1.0;
    public double Saturation { get; set; } = 1.0;
    public ResponseCurveDto ResponseCurve { get; set; } = ResponseCurveDto.FromModel(null);

    public static TriggerCalibrationDto FromModel(TriggerCalibration trigger) => new()
    {
        Center = trigger.Center,
        RangeMin = trigger.RangeMin,
        RangeMax = trigger.RangeMax,
        Invert = trigger.Invert,
        Threshold = trigger.Threshold,
        Deadzone = trigger.Deadzone,
        AntiDeadzone = trigger.AntiDeadzone,
        Sensitivity = trigger.Sensitivity,
        Saturation = trigger.Saturation,
        ResponseCurve = ResponseCurveDto.FromModel(trigger.ResponseCurve),
    };

    public TriggerCalibration ToModel() => new()
    {
        Center = Center,
        RangeMin = RangeMin,
        RangeMax = RangeMax,
        Invert = Invert,
        Threshold = Threshold,
        Deadzone = Deadzone,
        AntiDeadzone = AntiDeadzone,
        Sensitivity = Sensitivity,
        Saturation = Saturation,
        ResponseCurve = ResponseCurve?.ToModel() ?? ResponseCurveDefinition.Linear(),
    };
}

internal sealed class AnalogStickCalibrationDto
{
    public AnalogAxisCalibrationDto X { get; set; } = AnalogAxisCalibrationDto.FromModel(new AnalogAxisCalibration());
    public AnalogAxisCalibrationDto Y { get; set; } = AnalogAxisCalibrationDto.FromModel(new AnalogAxisCalibration());
    public double RadialDeadzone { get; set; } = 0.05;
    public double RadialAntiDeadzone { get; set; }
    public StickBoundaryMode BoundaryMode { get; set; } = StickBoundaryMode.Circular;

    public static AnalogStickCalibrationDto FromModel(AnalogStickCalibration stick) => new()
    {
        X = AnalogAxisCalibrationDto.FromModel(stick.X),
        Y = AnalogAxisCalibrationDto.FromModel(stick.Y),
        RadialDeadzone = stick.RadialDeadzone,
        RadialAntiDeadzone = stick.RadialAntiDeadzone,
        BoundaryMode = stick.BoundaryMode,
    };

    public AnalogStickCalibration ToModel() => new()
    {
        X = X?.ToModel() ?? new AnalogAxisCalibration(),
        Y = Y?.ToModel() ?? new AnalogAxisCalibration(),
        RadialDeadzone = RadialDeadzone,
        RadialAntiDeadzone = RadialAntiDeadzone,
        BoundaryMode = BoundaryMode,
    };
}

internal sealed class AnalogCalibrationProfileDto
{
    public AnalogStickCalibrationDto LeftStick { get; set; } = AnalogStickCalibrationDto.FromModel(new AnalogStickCalibration());
    public AnalogStickCalibrationDto RightStick { get; set; } = AnalogStickCalibrationDto.FromModel(new AnalogStickCalibration());
    public TriggerCalibrationDto LeftTrigger { get; set; } = TriggerCalibrationDto.FromModel(new TriggerCalibration());
    public TriggerCalibrationDto RightTrigger { get; set; } = TriggerCalibrationDto.FromModel(new TriggerCalibration());

    public static AnalogCalibrationProfileDto FromModel(AnalogCalibrationProfile profile) => new()
    {
        LeftStick = AnalogStickCalibrationDto.FromModel(profile.LeftStick),
        RightStick = AnalogStickCalibrationDto.FromModel(profile.RightStick),
        LeftTrigger = TriggerCalibrationDto.FromModel(profile.LeftTrigger),
        RightTrigger = TriggerCalibrationDto.FromModel(profile.RightTrigger),
    };

    public AnalogCalibrationProfile ToModel() => new()
    {
        LeftStick = LeftStick?.ToModel() ?? new AnalogStickCalibration(),
        RightStick = RightStick?.ToModel() ?? new AnalogStickCalibration(),
        LeftTrigger = LeftTrigger?.ToModel() ?? new TriggerCalibration(),
        RightTrigger = RightTrigger?.ToModel() ?? new TriggerCalibration(),
    };
}

internal sealed class StickArbitrationSettingsDto
{
    public AnalogArbitrationMode Mode { get; set; } = AnalogArbitrationMode.Priority;
    public Dictionary<AnalogSourceKind, int>? Priorities { get; set; }
    public Dictionary<AnalogSourceKind, double>? BlendWeights { get; set; }

    public static StickArbitrationSettingsDto FromModel(StickArbitrationSettings settings) => new()
    {
        Mode = settings.Mode,
        Priorities = settings.Priorities?.ToDictionary(pair => pair.Key, pair => pair.Value),
        BlendWeights = settings.BlendWeights?.ToDictionary(pair => pair.Key, pair => pair.Value),
    };

    public StickArbitrationSettings ToModel() => new()
    {
        Mode = Mode,
        Priorities = Priorities is { Count: > 0 }
            ? new Dictionary<AnalogSourceKind, int>(Priorities)
            : StickArbitrationSettings.DefaultPriorities,
        BlendWeights = BlendWeights is { Count: > 0 }
            ? new Dictionary<AnalogSourceKind, double>(BlendWeights)
            : StickArbitrationSettings.DefaultWeights,
    };
}

internal sealed class AnalogArbitrationProfileDto
{
    public StickArbitrationSettingsDto LeftStick { get; set; } = StickArbitrationSettingsDto.FromModel(new StickArbitrationSettings());
    public StickArbitrationSettingsDto RightStick { get; set; } = StickArbitrationSettingsDto.FromModel(new StickArbitrationSettings());

    public static AnalogArbitrationProfileDto FromModel(AnalogArbitrationProfile profile) => new()
    {
        LeftStick = StickArbitrationSettingsDto.FromModel(profile.LeftStick),
        RightStick = StickArbitrationSettingsDto.FromModel(profile.RightStick),
    };

    public AnalogArbitrationProfile ToModel() => new()
    {
        LeftStick = LeftStick?.ToModel() ?? new StickArbitrationSettings(),
        RightStick = RightStick?.ToModel() ?? new StickArbitrationSettings(),
    };
}

internal sealed class MouseStickOptionsDto
{
    public bool Enabled { get; set; } = true;
    public MouseStickMode Mode { get; set; } = MouseStickMode.Processed;
    public AnalogStickId TargetStick { get; set; } = AnalogStickId.Right;
    public double SensitivityX { get; set; } = 1.0;
    public double SensitivityY { get; set; } = 1.0;
    public double MultiplierX { get; set; } = 1.0;
    public double MultiplierY { get; set; } = 1.0;
    public bool InvertX { get; set; }
    public bool InvertY { get; set; }
    public MouseStickResponseCurve ResponseCurve { get; set; } = MouseStickResponseCurve.Linear;
    public ResponseCurveDto ResponseCurveDefinition { get; set; } = ResponseCurveDto.FromModel(null);
    public double Deadzone { get; set; } = 1.0;
    public double AntiDeadzone { get; set; }
    public double Saturation { get; set; } = 1.0;
    public bool AccelerationEnabled { get; set; }
    public double AccelerationRate { get; set; } = 1.0;
    public double AccelerationExponent { get; set; } = 1.5;
    public double MaxAccelerationMultiplier { get; set; } = 2.0;
    public ResponseCurveDto AccelerationCurve { get; set; } = ResponseCurveDto.FromModel(null);
    public double Smoothing { get; set; }
    public double MaxSpeedX { get; set; }
    public double MaxSpeedY { get; set; }
    public double CenterDecay { get; set; } = 0.5;
    public double HipFireSensitivity { get; set; } = 1.0;
    public double AdsSensitivity { get; set; } = 1.0;

    public static MouseStickOptionsDto FromModel(MouseStickOptions options) => new()
    {
        Enabled = options.Enabled,
        Mode = options.Mode,
        TargetStick = options.TargetStick,
        SensitivityX = options.SensitivityX,
        SensitivityY = options.SensitivityY,
        MultiplierX = options.MultiplierX,
        MultiplierY = options.MultiplierY,
        InvertX = options.InvertX,
        InvertY = options.InvertY,
        ResponseCurve = options.ResponseCurve,
        ResponseCurveDefinition = ResponseCurveDto.FromModel(options.ResponseCurveDefinition),
        Deadzone = options.Deadzone,
        AntiDeadzone = options.AntiDeadzone,
        Saturation = options.Saturation,
        AccelerationEnabled = options.AccelerationEnabled,
        AccelerationRate = options.AccelerationRate,
        AccelerationExponent = options.AccelerationExponent,
        MaxAccelerationMultiplier = options.MaxAccelerationMultiplier,
        AccelerationCurve = ResponseCurveDto.FromModel(options.AccelerationCurve),
        Smoothing = options.Smoothing,
        MaxSpeedX = options.MaxSpeedX,
        MaxSpeedY = options.MaxSpeedY,
        CenterDecay = options.CenterDecay,
        HipFireSensitivity = options.HipFireSensitivity,
        AdsSensitivity = options.AdsSensitivity,
    };

    public MouseStickOptions ToModel() => new()
    {
        Enabled = Enabled,
        Mode = Mode,
        TargetStick = TargetStick,
        SensitivityX = SensitivityX,
        SensitivityY = SensitivityY,
        MultiplierX = MultiplierX,
        MultiplierY = MultiplierY,
        InvertX = InvertX,
        InvertY = InvertY,
        ResponseCurve = ResponseCurve,
        ResponseCurveDefinition = ResponseCurveDefinition?.ToModel() ?? Bread.Core.Analog.ResponseCurveDefinition.Linear(),
        Deadzone = Deadzone,
        AntiDeadzone = AntiDeadzone,
        Saturation = Saturation,
        AccelerationEnabled = AccelerationEnabled,
        AccelerationRate = AccelerationRate,
        AccelerationExponent = AccelerationExponent,
        MaxAccelerationMultiplier = MaxAccelerationMultiplier,
        AccelerationCurve = AccelerationCurve?.ToModel() ?? Bread.Core.Analog.ResponseCurveDefinition.Linear(),
        Smoothing = Smoothing,
        MaxSpeedX = MaxSpeedX,
        MaxSpeedY = MaxSpeedY,
        CenterDecay = CenterDecay,
        HipFireSensitivity = HipFireSensitivity,
        AdsSensitivity = AdsSensitivity,
    };
}

internal sealed class MouseLayoutDto
{
    public Dictionary<string, string>? PartOverrides { get; set; }
    public List<string>? HiddenControls { get; set; }

    public static MouseLayoutDto? FromModel(MouseLayoutProfile? profile)
    {
        if (profile is null || (profile.PartOverrides.Count == 0 && profile.HiddenControls.Count == 0))
        {
            return null;
        }

        return new MouseLayoutDto
        {
            PartOverrides = profile.PartOverrides.Count == 0
                ? null
                : profile.PartOverrides.ToDictionary(pair => pair.Key, pair => pair.Value),
            HiddenControls = profile.HiddenControls.Count == 0
                ? null
                : profile.HiddenControls.ToList(),
        };
    }

    public MouseLayoutProfile ToModel()
    {
        var profile = new MouseLayoutProfile();
        if (PartOverrides is not null)
        {
            foreach (var pair in PartOverrides)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                {
                    profile.PartOverrides[pair.Key] = pair.Value;
                }
            }
        }

        if (HiddenControls is not null)
        {
            foreach (var id in HiddenControls)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    profile.HiddenControls.Add(id);
                }
            }
        }

        return profile;
    }
}



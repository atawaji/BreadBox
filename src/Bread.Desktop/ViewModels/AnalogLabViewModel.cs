namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using Bread.Application;
using Bread.Core.Analog;
using Bread.Core.Common;
using Bread.Core.Input;
using Bread.Desktop.Commands;

/// <summary>The calibration/lab target currently selected for editing.</summary>
public enum AnalogCalibrationTarget
{
    LeftStickX,
    LeftStickY,
    RightStickX,
    RightStickY,
    LeftTrigger,
    RightTrigger,
}

/// <summary>Display entry for the calibration target selector.</summary>
public sealed record CalibrationTargetOption(AnalogCalibrationTarget Value, string Label);

/// <summary>
/// View model for the Analog Lab page. Edits software calibration, response curves, source
/// arbitration and mouse-to-stick tuning on the active mapping profile, and reports live
/// virtual-controller output. Calibration is explicitly software-only: it transforms values
/// inside Bread and never modifies physical device firmware or OS calibration.
/// </summary>
public sealed class AnalogLabViewModel : ObservableObject, IDisposable
{
    public const string DefaultBackendLabel = "Default (all backends)";
    public const string HidMaestroBackendId = "hidmaestro";
    public const string DefaultMouseProfileLabel = "Default";
    public const string DefaultCurvePointsText = "0,0; 0.5,0.5; 1,1";

    private static readonly AnalogSourceKind[] ArbitrationSources =
    {
        AnalogSourceKind.Trajectory,
        AnalogSourceKind.Keyboard,
        AnalogSourceKind.Mouse,
        AnalogSourceKind.External,
    };

    private static readonly string[] CalibrationDraftProperties =
    {
        nameof(AxisCenter),
        nameof(AxisRangeMin),
        nameof(AxisRangeMax),
        nameof(AxisInvert),
        nameof(AxisDeadzone),
        nameof(AxisAntiDeadzone),
        nameof(AxisSaturation),
        nameof(AxisSensitivity),
        nameof(StickRadialDeadzone),
        nameof(StickRadialAntiDeadzone),
        nameof(StickBoundaryMode),
        nameof(TriggerThreshold),
        nameof(CurveKind),
        nameof(CustomCurvePointsText),
        nameof(CurveValidationMessage),
        nameof(CurvePreviewPoints),
        nameof(LabRawX),
        nameof(LabRawY),
    };

    private static readonly string[] MouseDraftProperties =
    {
        nameof(MouseEnabled),
        nameof(MouseMode),
        nameof(MouseTargetStick),
        nameof(MouseSensitivityX),
        nameof(MouseSensitivityY),
        nameof(MouseMultiplierX),
        nameof(MouseMultiplierY),
        nameof(MouseInvertX),
        nameof(MouseInvertY),
        nameof(MouseDeadzone),
        nameof(MouseAntiDeadzone),
        nameof(MouseSaturation),
        nameof(MouseCurveKind),
        nameof(MouseCurvePointsText),
        nameof(MouseCurveValidationMessage),
        nameof(MouseCurvePreviewPoints),
        nameof(MouseAccelerationEnabled),
        nameof(MouseAccelerationRate),
        nameof(MouseAccelerationExponent),
        nameof(MouseMaxAccelerationMultiplier),
        nameof(MouseAccelerationCurveKind),
        nameof(MouseAccelerationPointsText),
        nameof(MouseAccelerationValidationMessage),
        nameof(MouseAccelerationCurvePreviewPoints),
        nameof(MouseSmoothing),
        nameof(MouseMaxSpeedX),
        nameof(MouseMaxSpeedY),
        nameof(MouseCenterDecay),
        nameof(MouseHipFireSensitivity),
        nameof(MouseAdsSensitivity),
    };

    private static readonly string[] ArbitrationDraftProperties =
    {
        nameof(ArbitrationMode),
        nameof(TrajectoryPriority),
        nameof(KeyboardPriority),
        nameof(MousePriority),
        nameof(ExternalPriority),
        nameof(TrajectoryWeight),
        nameof(KeyboardWeight),
        nameof(MouseWeight),
        nameof(ExternalWeight),
    };

    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly MappingProfile _profile;

    private AnalogCalibrationProfile _calibration;
    private bool _loadingCalibration;
    private bool _loadingMouse;
    private bool _loadingArbitration;
    private bool _hasUnsavedChanges;
    private string _statusMessage = "Ready.";
    private AnalogCalibrationTarget _selectedTarget = AnalogCalibrationTarget.LeftStickX;
    private string _selectedBackend = DefaultBackendLabel;

    // Calibration draft fields.
    private double _axisCenter;
    private double _axisRangeMin = -1.0;
    private double _axisRangeMax = 1.0;
    private bool _axisInvert;
    private double _axisDeadzone;
    private double _axisAntiDeadzone;
    private double _axisSaturation = 1.0;
    private double _axisSensitivity = 1.0;
    private double _stickRadialDeadzone = 0.05;
    private double _stickRadialAntiDeadzone;
    private StickBoundaryMode _stickBoundaryMode = StickBoundaryMode.Circular;
    private double _triggerThreshold = 0.02;
    private ResponseCurveKind _curveKind = ResponseCurveKind.Linear;
    private string _customCurvePointsText = DefaultCurvePointsText;
    private string _curveValidationMessage = string.Empty;
    private ResponseCurveDefinition _draftCurve = ResponseCurveDefinition.Linear();
    private IReadOnlyList<ResponseCurvePoint> _curvePreviewPoints = Array.Empty<ResponseCurvePoint>();

    // Calibration laboratory test inputs/outputs.
    private double _labRawX = 0.5;
    private double _labRawY;
    private double _labNormalizedX;
    private double _labNormalizedY;
    private string _labCircularOutput = string.Empty;
    private string _labSquareOutput = string.Empty;
    private string _labSelectedOutput = string.Empty;
    private string _labTriggerOutput = string.Empty;

    // Mouse-to-stick draft fields.
    private string _selectedMouseProfile = DefaultMouseProfileLabel;
    private bool _mouseEnabled = true;
    private MouseStickMode _mouseMode = MouseStickMode.Processed;
    private AnalogStickId _mouseTargetStick = AnalogStickId.Right;
    private double _mouseSensitivityX = 1.0;
    private double _mouseSensitivityY = 1.0;
    private double _mouseMultiplierX = 1.0;
    private double _mouseMultiplierY = 1.0;
    private bool _mouseInvertX;
    private bool _mouseInvertY;
    private double _mouseDeadzone = 1.0;
    private double _mouseAntiDeadzone;
    private double _mouseSaturation = 1.0;
    private ResponseCurveKind _mouseCurveKind = ResponseCurveKind.Linear;
    private string _mouseCurvePointsText = DefaultCurvePointsText;
    private string _mouseCurveValidationMessage = string.Empty;
    private ResponseCurveDefinition _mouseCurve = ResponseCurveDefinition.Linear();
    private IReadOnlyList<ResponseCurvePoint> _mouseCurvePreviewPoints = Array.Empty<ResponseCurvePoint>();
    private bool _mouseAccelerationEnabled;
    private double _mouseAccelerationRate = 1.0;
    private double _mouseAccelerationExponent = 1.5;
    private double _mouseMaxAccelerationMultiplier = 2.0;
    private ResponseCurveKind _mouseAccelerationCurveKind = ResponseCurveKind.Linear;
    private string _mouseAccelerationPointsText = DefaultCurvePointsText;
    private string _mouseAccelerationValidationMessage = string.Empty;
    private ResponseCurveDefinition _mouseAccelerationCurve = ResponseCurveDefinition.Linear();
    private IReadOnlyList<ResponseCurvePoint> _mouseAccelerationCurvePreviewPoints = Array.Empty<ResponseCurvePoint>();
    private double _mouseSmoothing;
    private double _mouseMaxSpeedX;
    private double _mouseMaxSpeedY;
    private double _mouseCenterDecay = 0.5;
    private double _mouseHipFireSensitivity = 1.0;
    private double _mouseAdsSensitivity = 1.0;
    private double _temporarySensitivity = 0.5;
    private double _temporarySensitivitySeconds;
    private bool _adsSimulationActive;

    // Arbitration draft fields.
    private AnalogStickId _selectedArbitrationStick = AnalogStickId.Left;
    private AnalogArbitrationMode _arbitrationMode = AnalogArbitrationMode.Priority;
    private int _trajectoryPriority = 300;
    private int _keyboardPriority = 200;
    private int _mousePriority = 100;
    private int _externalPriority = 150;
    private double _trajectoryWeight = 1.0;
    private double _keyboardWeight = 1.0;
    private double _mouseWeight = 1.0;
    private double _externalWeight = 1.0;

    // Live monitor fields.
    private double _leftVisualX;
    private double _leftVisualY;
    private double _rightVisualX;
    private double _rightVisualY;
    private string _leftLiveText = "No output yet.";
    private string _rightLiveText = "No output yet.";
    private string _leftOwnerText = "Neutral";
    private string _rightOwnerText = "Neutral";
    private string _liveStatusText = "Emulation stopped - start emulation to publish live output.";
    private string _liveAdsText = "Hip-fire";
    private double _leftThumbX = 60;
    private double _leftThumbY = 60;
    private double _rightThumbX = 60;
    private double _rightThumbY = 60;
    private long _liveFrameTimestamp;

    public AnalogLabViewModel(BreadHost host, StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        _profile = host.ActiveMappingProfile;

        CalibrationTargets = new[]
        {
            new CalibrationTargetOption(AnalogCalibrationTarget.LeftStickX, "Left stick - X axis"),
            new CalibrationTargetOption(AnalogCalibrationTarget.LeftStickY, "Left stick - Y axis"),
            new CalibrationTargetOption(AnalogCalibrationTarget.RightStickX, "Right stick - X axis"),
            new CalibrationTargetOption(AnalogCalibrationTarget.RightStickY, "Right stick - Y axis"),
            new CalibrationTargetOption(AnalogCalibrationTarget.LeftTrigger, "Left trigger"),
            new CalibrationTargetOption(AnalogCalibrationTarget.RightTrigger, "Right trigger"),
        };

        AvailableBackends = new ObservableCollection<string>();
        RefreshAvailableBackends();
        _calibration = _profile.GetAnalogCalibration(null);

        MouseProfileOptions = new ObservableCollection<string>();
        RefreshMouseProfileOptions(DefaultMouseProfileLabel);
        var initialMouse = _profile.ResolveMouseStick(null);
        LoadMouseOptionsDraft(initialMouse);
        LoadArbitrationDraft();

        SaveProfileCommand = new RelayCommand(SaveProfile);
        ResetCalibrationCommand = new RelayCommand(ResetCalibration);
        ClearBackendOverrideCommand = new RelayCommand(ClearBackendOverride, CanClearBackendOverride);
        ClearMouseOverrideCommand = new RelayCommand(ClearMouseOverride, () => IsMouseOverride);
        ResetMouseProfileCommand = new RelayCommand(ResetMouseProfile);
        ResetArbitrationCommand = new RelayCommand(ResetArbitration);
        ApplyTemporarySensitivityCommand = new RelayCommand(ApplyTemporarySensitivity);
        ClearTemporarySensitivityCommand = new RelayCommand(ClearTemporarySensitivity);

        LoadCalibrationDraft();
        RefreshLive();

        _host.PropertyChanged += OnHostPropertyChanged;
        _host.ProfilesChanged += OnHostProfilesChanged;
    }

    public string ProfileName => _profile.Name;

    public IReadOnlyList<CalibrationTargetOption> CalibrationTargets { get; }

    public ObservableCollection<string> AvailableBackends { get; }

    public ObservableCollection<string> MouseProfileOptions { get; }

    public IReadOnlyList<ResponseCurveKind> CurveKinds { get; } = Enum.GetValues<ResponseCurveKind>();

    public IReadOnlyList<ResponseCurveKind> MouseCurveKinds { get; } = Enum.GetValues<ResponseCurveKind>();

    public IReadOnlyList<MouseStickMode> MouseModes { get; } = Enum.GetValues<MouseStickMode>();

    public IReadOnlyList<AnalogStickId> StickIds { get; } = Enum.GetValues<AnalogStickId>();

    public IReadOnlyList<AnalogArbitrationMode> ArbitrationModes { get; } = Enum.GetValues<AnalogArbitrationMode>();

    public IReadOnlyList<StickBoundaryMode> BoundaryModes { get; } = Enum.GetValues<StickBoundaryMode>();

    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand ResetCalibrationCommand { get; }
    public RelayCommand ClearBackendOverrideCommand { get; }
    public RelayCommand ClearMouseOverrideCommand { get; }
    public RelayCommand ResetMouseProfileCommand { get; }
    public RelayCommand ResetArbitrationCommand { get; }
    public RelayCommand ApplyTemporarySensitivityCommand { get; }
    public RelayCommand ClearTemporarySensitivityCommand { get; }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }

    // ---------------------------------------------------------------------
    // Calibration target / backend selection
    // ---------------------------------------------------------------------

    public AnalogCalibrationTarget SelectedTarget
    {
        get => _selectedTarget;
        set
        {
            if (SetProperty(ref _selectedTarget, value))
            {
                LoadCalibrationDraft();
                OnPropertyChanged(nameof(IsStickTarget));
                OnPropertyChanged(nameof(IsTriggerTarget));
                OnPropertyChanged(nameof(TargetDisplayName));
            }
        }
    }

    public bool IsStickTarget => _selectedTarget is
        AnalogCalibrationTarget.LeftStickX or
        AnalogCalibrationTarget.LeftStickY or
        AnalogCalibrationTarget.RightStickX or
        AnalogCalibrationTarget.RightStickY;

    public bool IsTriggerTarget => !IsStickTarget;

    public string TargetDisplayName => _selectedTarget switch
    {
        AnalogCalibrationTarget.LeftStickX => "Left stick - X axis",
        AnalogCalibrationTarget.LeftStickY => "Left stick - Y axis",
        AnalogCalibrationTarget.RightStickX => "Right stick - X axis",
        AnalogCalibrationTarget.RightStickY => "Right stick - Y axis",
        AnalogCalibrationTarget.LeftTrigger => "Left trigger",
        _ => "Right trigger",
    };

    public string SelectedBackend
    {
        get => _selectedBackend;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || SetProperty(ref _selectedBackend, value))
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return;
                }

                _calibration = _profile.GetAnalogCalibration(BackendId);
                LoadCalibrationDraft();
                ClearBackendOverrideCommand.RaiseCanExecuteChanged();
                StatusMessage = BackendId is null
                    ? "Editing calibration shared by all output backends."
                    : $"Editing calibration override for backend '{BackendId}'.";
            }
        }
    }

    private string? BackendId => _selectedBackend == DefaultBackendLabel ? null : _selectedBackend;

    public string CalibrationScopeNote => BackendId is null
        ? "Software calibration for the virtual controller. No physical device firmware or OS calibration is changed."
        : $"Software calibration override for backend '{BackendId}'. Falls back to the default calibration until edited.";

    // ---------------------------------------------------------------------
    // Calibration draft properties
    // ---------------------------------------------------------------------

    public double AxisCenter
    {
        get => _axisCenter;
        set => SetCalibrationField(ref _axisCenter, Sanitize(value, -1000, 1000, 0));
    }

    public double AxisRangeMin
    {
        get => _axisRangeMin;
        set => SetCalibrationField(ref _axisRangeMin, Sanitize(value, -1000, 1000, -1));
    }

    public double AxisRangeMax
    {
        get => _axisRangeMax;
        set => SetCalibrationField(ref _axisRangeMax, Sanitize(value, -1000, 1000, 1));
    }

    public bool AxisInvert
    {
        get => _axisInvert;
        set => SetCalibrationField(ref _axisInvert, value);
    }

    public double AxisDeadzone
    {
        get => _axisDeadzone;
        set => SetCalibrationField(ref _axisDeadzone, Sanitize(value, 0, 0.95, 0));
    }

    public double AxisAntiDeadzone
    {
        get => _axisAntiDeadzone;
        set => SetCalibrationField(ref _axisAntiDeadzone, Sanitize(value, 0, 0.95, 0));
    }

    public double AxisSaturation
    {
        get => _axisSaturation;
        set => SetCalibrationField(ref _axisSaturation, Sanitize(value, 0.01, 1, 1));
    }

    public double AxisSensitivity
    {
        get => _axisSensitivity;
        set => SetCalibrationField(ref _axisSensitivity, Sanitize(value, 0, 10, 1));
    }

    public double StickRadialDeadzone
    {
        get => _stickRadialDeadzone;
        set => SetCalibrationField(ref _stickRadialDeadzone, Sanitize(value, 0, 0.95, 0));
    }

    public double StickRadialAntiDeadzone
    {
        get => _stickRadialAntiDeadzone;
        set => SetCalibrationField(ref _stickRadialAntiDeadzone, Sanitize(value, 0, 0.95, 0));
    }

    public StickBoundaryMode StickBoundaryMode
    {
        get => _stickBoundaryMode;
        set => SetCalibrationField(ref _stickBoundaryMode, value);
    }

    public double TriggerThreshold
    {
        get => _triggerThreshold;
        set => SetCalibrationField(ref _triggerThreshold, Sanitize(value, 0, 0.99, 0.02));
    }

    public ResponseCurveKind CurveKind
    {
        get => _curveKind;
        set
        {
            if (!SetProperty(ref _curveKind, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsCustomCurve));
            if (_loadingCalibration)
            {
                return;
            }

            if (TryBuildCurve(_curveKind, _customCurvePointsText, out var curve, out var error))
            {
                _draftCurve = curve;
                _curveValidationMessage = string.Empty;
                _curvePreviewPoints = curve.Sample(32);
                OnPropertyChanged(nameof(CurveValidationMessage));
                OnPropertyChanged(nameof(CurvePreviewPoints));
                ApplyCalibrationDraft();
            }
            else
            {
                _curveValidationMessage = error ?? "Invalid response curve.";
                OnPropertyChanged(nameof(CurveValidationMessage));
            }
        }
    }

    /// <summary>Whether the calibration response curve uses custom control points.</summary>
    public bool IsCustomCurve => _curveKind == ResponseCurveKind.Custom;

    public string CustomCurvePointsText
    {
        get => _customCurvePointsText;
        set
        {
            var next = value ?? string.Empty;
            if (!SetProperty(ref _customCurvePointsText, next))
            {
                return;
            }

            if (_loadingCalibration)
            {
                return;
            }

            if (TryBuildCurve(_curveKind, next, out var curve, out var error))
            {
                _draftCurve = curve;
                _curveValidationMessage = string.Empty;
                _curvePreviewPoints = curve.Sample(32);
                OnPropertyChanged(nameof(CurveValidationMessage));
                OnPropertyChanged(nameof(CurvePreviewPoints));
                OnPropertyChanged(nameof(CurvePreviewText));
                if (_curveKind == ResponseCurveKind.Custom)
                {
                    ApplyCalibrationDraft();
                }
            }
            else
            {
                _curveValidationMessage = error ?? "Invalid response curve.";
                OnPropertyChanged(nameof(CurveValidationMessage));
            }
        }
    }

    public string CurveValidationMessage
    {
        get => _curveValidationMessage;
        private set => SetProperty(ref _curveValidationMessage, value);
    }

    public IReadOnlyList<ResponseCurvePoint> CurvePreviewPoints
    {
        get => _curvePreviewPoints;
        private set => SetProperty(ref _curvePreviewPoints, value);
    }

    /// <summary>Compact sample of the edited response curve for display.</summary>
    public string CurvePreviewText => FormatPreview(_curvePreviewPoints);

    // ---------------------------------------------------------------------
    // Calibration laboratory test sample
    // ---------------------------------------------------------------------

    public double LabRawX
    {
        get => _labRawX;
        set
        {
            if (SetProperty(ref _labRawX, Sanitize(value, -1000, 1000, 0)))
            {
                UpdateLabOutput();
            }
        }
    }

    public double LabRawY
    {
        get => _labRawY;
        set
        {
            if (SetProperty(ref _labRawY, Sanitize(value, -1000, 1000, 0)))
            {
                UpdateLabOutput();
            }
        }
    }

    public double LabNormalizedX
    {
        get => _labNormalizedX;
        private set => SetProperty(ref _labNormalizedX, value);
    }

    public double LabNormalizedY
    {
        get => _labNormalizedY;
        private set => SetProperty(ref _labNormalizedY, value);
    }

    public string LabCircularOutput
    {
        get => _labCircularOutput;
        private set => SetProperty(ref _labCircularOutput, value);
    }

    public string LabSquareOutput
    {
        get => _labSquareOutput;
        private set => SetProperty(ref _labSquareOutput, value);
    }

    public string LabSelectedOutput
    {
        get => _labSelectedOutput;
        private set => SetProperty(ref _labSelectedOutput, value);
    }

    public string LabTriggerOutput
    {
        get => _labTriggerOutput;
        private set => SetProperty(ref _labTriggerOutput, value);
    }

    // ---------------------------------------------------------------------
    // Mouse-to-stick editor
    // ---------------------------------------------------------------------

    public string SelectedMouseProfile
    {
        get => _selectedMouseProfile;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || SetProperty(ref _selectedMouseProfile, value))
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return;
                }

                var key = value == DefaultMouseProfileLabel ? null : value;
                LoadMouseOptionsDraft(_profile.ResolveMouseStick(key));
                UpdateMouseProfileDerived();
                StatusMessage = key is null
                    ? "Editing the profile default mouse-to-stick configuration."
                    : $"Editing mouse-to-stick override for '{key}'.";
            }
        }
    }

    public bool IsMouseOverride =>
        _selectedMouseProfile != DefaultMouseProfileLabel
        && _profile.GameMouseStickProfiles.ContainsKey(_selectedMouseProfile);

    public string MouseProfileDescription
    {
        get
        {
            if (_selectedMouseProfile == DefaultMouseProfileLabel)
            {
                var active = _host.ActiveGameProfile?.Name;
                return string.IsNullOrWhiteSpace(active)
                    ? "Default configuration used when no game override matches."
                    : $"Default configuration (active game profile '{active}' may override it below).";
            }

            return IsMouseOverride
                ? $"Saved override for '{_selectedMouseProfile}'."
                : $"Editing '{_selectedMouseProfile}' - the first change creates a saved override.";
        }
    }

    public bool MouseEnabled
    {
        get => _mouseEnabled;
        set => SetMouseField(ref _mouseEnabled, value);
    }

    public MouseStickMode MouseMode
    {
        get => _mouseMode;
        set => SetMouseField(ref _mouseMode, value);
    }

    public AnalogStickId MouseTargetStick
    {
        get => _mouseTargetStick;
        set => SetMouseField(ref _mouseTargetStick, value);
    }

    public double MouseSensitivityX
    {
        get => _mouseSensitivityX;
        set => SetMouseField(ref _mouseSensitivityX, Sanitize(value, 0, 10, 1));
    }

    public double MouseSensitivityY
    {
        get => _mouseSensitivityY;
        set => SetMouseField(ref _mouseSensitivityY, Sanitize(value, 0, 10, 1));
    }

    public double MouseMultiplierX
    {
        get => _mouseMultiplierX;
        set => SetMouseField(ref _mouseMultiplierX, Sanitize(value, 0, 10, 1));
    }

    public double MouseMultiplierY
    {
        get => _mouseMultiplierY;
        set => SetMouseField(ref _mouseMultiplierY, Sanitize(value, 0, 10, 1));
    }

    public bool MouseInvertX
    {
        get => _mouseInvertX;
        set => SetMouseField(ref _mouseInvertX, value);
    }

    public bool MouseInvertY
    {
        get => _mouseInvertY;
        set => SetMouseField(ref _mouseInvertY, value);
    }

    public double MouseDeadzone
    {
        get => _mouseDeadzone;
        set => SetMouseField(ref _mouseDeadzone, Sanitize(value, 0, 10000, 1));
    }

    public double MouseAntiDeadzone
    {
        get => _mouseAntiDeadzone;
        set => SetMouseField(ref _mouseAntiDeadzone, Sanitize(value, 0, 0.95, 0));
    }

    public double MouseSaturation
    {
        get => _mouseSaturation;
        set => SetMouseField(ref _mouseSaturation, Sanitize(value, 0.01, 1, 1));
    }

    public ResponseCurveKind MouseCurveKind
    {
        get => _mouseCurveKind;
        set
        {
            if (!SetProperty(ref _mouseCurveKind, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsMouseCustomCurve));
            if (_loadingMouse)
            {
                return;
            }

            if (TryBuildCurve(_mouseCurveKind, _mouseCurvePointsText, out var curve, out var error))
            {
                _mouseCurve = curve;
                _mouseCurvePreviewPoints = curve.Sample(32);
                MouseCurveValidationMessage = string.Empty;
                OnPropertyChanged(nameof(MouseCurvePreviewPoints));
                OnPropertyChanged(nameof(MouseCurvePreviewText));
                ApplyMouseOptionsDraft();
            }
            else
            {
                MouseCurveValidationMessage = error ?? "Invalid response curve.";
            }
        }
    }

    /// <summary>Whether the mouse response curve uses custom control points.</summary>
    public bool IsMouseCustomCurve => _mouseCurveKind == ResponseCurveKind.Custom;

    public string MouseCurvePointsText
    {
        get => _mouseCurvePointsText;
        set
        {
            var next = value ?? string.Empty;
            if (!SetProperty(ref _mouseCurvePointsText, next) || _loadingMouse)
            {
                return;
            }

            if (TryBuildCurve(_mouseCurveKind, next, out var curve, out var error))
            {
                _mouseCurvePreviewPoints = curve.Sample(32);
                OnPropertyChanged(nameof(MouseCurvePreviewPoints));
                OnPropertyChanged(nameof(MouseCurvePreviewText));
                MouseCurveValidationMessage = string.Empty;
                if (_mouseCurveKind == ResponseCurveKind.Custom)
                {
                    _mouseCurve = curve;
                    ApplyMouseOptionsDraft();
                }
            }
            else
            {
                MouseCurveValidationMessage = error ?? "Invalid response curve.";
            }
        }
    }

    public string MouseCurveValidationMessage
    {
        get => _mouseCurveValidationMessage;
        private set => SetProperty(ref _mouseCurveValidationMessage, value);
    }

    public IReadOnlyList<ResponseCurvePoint> MouseCurvePreviewPoints
    {
        get => _mouseCurvePreviewPoints;
        private set => SetProperty(ref _mouseCurvePreviewPoints, value);
    }

    public bool MouseAccelerationEnabled
    {
        get => _mouseAccelerationEnabled;
        set => SetMouseField(ref _mouseAccelerationEnabled, value);
    }

    public double MouseAccelerationRate
    {
        get => _mouseAccelerationRate;
        set => SetMouseField(ref _mouseAccelerationRate, Sanitize(value, 0, 10, 1));
    }

    public double MouseAccelerationExponent
    {
        get => _mouseAccelerationExponent;
        set => SetMouseField(ref _mouseAccelerationExponent, Sanitize(value, 0.1, 4, 1.5));
    }

    public double MouseMaxAccelerationMultiplier
    {
        get => _mouseMaxAccelerationMultiplier;
        set => SetMouseField(ref _mouseMaxAccelerationMultiplier, Sanitize(value, 1, 10, 2));
    }

    public ResponseCurveKind MouseAccelerationCurveKind
    {
        get => _mouseAccelerationCurveKind;
        set
        {
            if (!SetProperty(ref _mouseAccelerationCurveKind, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsMouseAccelerationCustomCurve));
            if (_loadingMouse)
            {
                return;
            }

            if (TryBuildCurve(_mouseAccelerationCurveKind, _mouseAccelerationPointsText, out var curve, out var error))
            {
                _mouseAccelerationCurve = curve;
                _mouseAccelerationCurvePreviewPoints = curve.Sample(32);
                MouseAccelerationValidationMessage = string.Empty;
                OnPropertyChanged(nameof(MouseAccelerationCurvePreviewPoints));
                OnPropertyChanged(nameof(MouseAccelerationCurvePreviewText));
                ApplyMouseOptionsDraft();
            }
            else
            {
                MouseAccelerationValidationMessage = error ?? "Invalid acceleration curve.";
            }
        }
    }

    /// <summary>Whether the mouse acceleration curve uses custom control points.</summary>
    public bool IsMouseAccelerationCustomCurve => _mouseAccelerationCurveKind == ResponseCurveKind.Custom;

    public string MouseAccelerationPointsText
    {
        get => _mouseAccelerationPointsText;
        set
        {
            var next = value ?? string.Empty;
            if (!SetProperty(ref _mouseAccelerationPointsText, next) || _loadingMouse)
            {
                return;
            }

            if (TryBuildCurve(_mouseAccelerationCurveKind, next, out var curve, out var error))
            {
                _mouseAccelerationCurvePreviewPoints = curve.Sample(32);
                OnPropertyChanged(nameof(MouseAccelerationCurvePreviewPoints));
                OnPropertyChanged(nameof(MouseAccelerationCurvePreviewText));
                MouseAccelerationValidationMessage = string.Empty;
                if (_mouseAccelerationCurveKind == ResponseCurveKind.Custom)
                {
                    _mouseAccelerationCurve = curve;
                    ApplyMouseOptionsDraft();
                }
            }
            else
            {
                MouseAccelerationValidationMessage = error ?? "Invalid acceleration curve.";
            }
        }
    }

    public string MouseAccelerationValidationMessage
    {
        get => _mouseAccelerationValidationMessage;
        private set => SetProperty(ref _mouseAccelerationValidationMessage, value);
    }

    public IReadOnlyList<ResponseCurvePoint> MouseAccelerationCurvePreviewPoints
    {
        get => _mouseAccelerationCurvePreviewPoints;
        private set => SetProperty(ref _mouseAccelerationCurvePreviewPoints, value);
    }

    /// <summary>Compact sample of the edited mouse response curve for display.</summary>
    public string MouseCurvePreviewText => FormatPreview(_mouseCurvePreviewPoints);

    /// <summary>Compact sample of the edited mouse acceleration curve for display.</summary>
    public string MouseAccelerationCurvePreviewText => FormatPreview(_mouseAccelerationCurvePreviewPoints);

    public double MouseSmoothing
    {
        get => _mouseSmoothing;
        set => SetMouseField(ref _mouseSmoothing, Sanitize(value, 0, 0.95, 0));
    }

    public double MouseMaxSpeedX
    {
        get => _mouseMaxSpeedX;
        set => SetMouseField(ref _mouseMaxSpeedX, Sanitize(value, 0, 100000, 0));
    }

    public double MouseMaxSpeedY
    {
        get => _mouseMaxSpeedY;
        set => SetMouseField(ref _mouseMaxSpeedY, Sanitize(value, 0, 100000, 0));
    }

    public double MouseCenterDecay
    {
        get => _mouseCenterDecay;
        set => SetMouseField(ref _mouseCenterDecay, Sanitize(value, 0, 1, 0.5));
    }

    public double MouseHipFireSensitivity
    {
        get => _mouseHipFireSensitivity;
        set => SetMouseField(ref _mouseHipFireSensitivity, Sanitize(value, 0, 10, 1));
    }

    public double MouseAdsSensitivity
    {
        get => _mouseAdsSensitivity;
        set => SetMouseField(ref _mouseAdsSensitivity, Sanitize(value, 0, 10, 1));
    }

    public double TemporarySensitivity
    {
        get => _temporarySensitivity;
        set => SetProperty(ref _temporarySensitivity, Sanitize(value, 0, 10, 0.5));
    }

    public double TemporarySensitivitySeconds
    {
        get => _temporarySensitivitySeconds;
        set => SetProperty(ref _temporarySensitivitySeconds, Sanitize(value, 0, 3600, 0));
    }

    public bool AdsSimulationActive
    {
        get => _adsSimulationActive;
        set
        {
            if (SetProperty(ref _adsSimulationActive, value))
            {
                _host.AnalogRuntime.SetAdsActive(value);
                StatusMessage = value
                    ? "ADS sensitivity active for live mouse-to-stick testing."
                    : "Hip-fire sensitivity active for live mouse-to-stick testing.";
            }
        }
    }

    // ---------------------------------------------------------------------
    // Arbitration editor
    // ---------------------------------------------------------------------

    public AnalogStickId SelectedArbitrationStick
    {
        get => _selectedArbitrationStick;
        set
        {
            if (SetProperty(ref _selectedArbitrationStick, value))
            {
                LoadArbitrationDraft();
                StatusMessage = $"Editing arbitration for the {value.ToString().ToLowerInvariant()} stick.";
            }
        }
    }

    public AnalogArbitrationMode ArbitrationMode
    {
        get => _arbitrationMode;
        set => SetArbitrationField(ref _arbitrationMode, value);
    }

    public int TrajectoryPriority
    {
        get => _trajectoryPriority;
        set => SetArbitrationField(ref _trajectoryPriority, value);
    }

    public int KeyboardPriority
    {
        get => _keyboardPriority;
        set => SetArbitrationField(ref _keyboardPriority, value);
    }

    public int MousePriority
    {
        get => _mousePriority;
        set => SetArbitrationField(ref _mousePriority, value);
    }

    public int ExternalPriority
    {
        get => _externalPriority;
        set => SetArbitrationField(ref _externalPriority, value);
    }

    public double TrajectoryWeight
    {
        get => _trajectoryWeight;
        set => SetArbitrationField(ref _trajectoryWeight, Sanitize(value, 0, 100, 1));
    }

    public double KeyboardWeight
    {
        get => _keyboardWeight;
        set => SetArbitrationField(ref _keyboardWeight, Sanitize(value, 0, 100, 1));
    }

    public double MouseWeight
    {
        get => _mouseWeight;
        set => SetArbitrationField(ref _mouseWeight, Sanitize(value, 0, 100, 1));
    }

    public double ExternalWeight
    {
        get => _externalWeight;
        set => SetArbitrationField(ref _externalWeight, Sanitize(value, 0, 100, 1));
    }

    // ---------------------------------------------------------------------
    // Live output monitor
    // ---------------------------------------------------------------------

    public double LeftVisualX
    {
        get => _leftVisualX;
        private set => SetProperty(ref _leftVisualX, value);
    }

    public double LeftVisualY
    {
        get => _leftVisualY;
        private set => SetProperty(ref _leftVisualY, value);
    }

    public double RightVisualX
    {
        get => _rightVisualX;
        private set => SetProperty(ref _rightVisualX, value);
    }

    public double RightVisualY
    {
        get => _rightVisualY;
        private set => SetProperty(ref _rightVisualY, value);
    }

    public string LeftLiveText
    {
        get => _leftLiveText;
        private set => SetProperty(ref _leftLiveText, value);
    }

    public string RightLiveText
    {
        get => _rightLiveText;
        private set => SetProperty(ref _rightLiveText, value);
    }

    public string LeftOwnerText
    {
        get => _leftOwnerText;
        private set => SetProperty(ref _leftOwnerText, value);
    }

    public string RightOwnerText
    {
        get => _rightOwnerText;
        private set => SetProperty(ref _rightOwnerText, value);
    }

    public string LiveStatusText
    {
        get => _liveStatusText;
        private set => SetProperty(ref _liveStatusText, value);
    }

    public string LiveAdsText
    {
        get => _liveAdsText;
        private set => SetProperty(ref _liveAdsText, value);
    }

    public long LiveFrameTimestamp
    {
        get => _liveFrameTimestamp;
        private set => SetProperty(ref _liveFrameTimestamp, value);
    }

    /// <summary>Left stick thumb X position in a 120x120 monitor canvas.</summary>
    public double LeftThumbX
    {
        get => _leftThumbX;
        private set => SetProperty(ref _leftThumbX, value);
    }

    /// <summary>Left stick thumb Y position in a 120x120 monitor canvas.</summary>
    public double LeftThumbY
    {
        get => _leftThumbY;
        private set => SetProperty(ref _leftThumbY, value);
    }

    /// <summary>Right stick thumb X position in a 120x120 monitor canvas.</summary>
    public double RightThumbX
    {
        get => _rightThumbX;
        private set => SetProperty(ref _rightThumbX, value);
    }

    /// <summary>Right stick thumb Y position in a 120x120 monitor canvas.</summary>
    public double RightThumbY
    {
        get => _rightThumbY;
        private set => SetProperty(ref _rightThumbY, value);
    }

    /// <summary>
    /// Copies the latest authoritative frame from the analogue runtime into bindable monitor
    /// properties. Safe to call periodically from the page timer and from tests.
    /// </summary>
    public void RefreshLive()
    {
        var frame = _host.AnalogRuntime.LastFrame;
        var left = frame.LeftSample;
        var right = frame.RightSample;
        LeftVisualX = ClampUnit(left.OutputX);
        LeftVisualY = ClampUnit(left.OutputY);
        RightVisualX = ClampUnit(right.OutputX);
        RightVisualY = ClampUnit(right.OutputY);
        LeftThumbX = 50 + (LeftVisualX * 40);
        LeftThumbY = 50 - (LeftVisualY * 40);
        RightThumbX = 50 + (RightVisualX * 40);
        RightThumbY = 50 - (RightVisualY * 40);
        LeftLiveText = DescribeSample(left);
        RightLiveText = DescribeSample(right);
        LeftOwnerText = DescribeSource(frame.Motion.LeftStick);
        RightOwnerText = DescribeSource(frame.Motion.RightStick);
        LiveFrameTimestamp = frame.TimestampTicks;
        LiveStatusText = _host.IsEmulationStarted
            ? "Emulation running - live virtual controller output."
            : "Emulation stopped - start emulation to publish live output.";
        LiveAdsText = _host.AnalogRuntime.AdsActive ? "ADS" : "Hip-fire";
    }

    // ---------------------------------------------------------------------
    // Load/apply helpers
    // ---------------------------------------------------------------------

    private void RefreshAvailableBackends()
    {
        var desired = new List<string> { DefaultBackendLabel };
        foreach (var key in _profile.BackendAnalogCalibrations.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (!desired.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                desired.Add(key);
            }
        }

        if (!desired.Contains(HidMaestroBackendId, StringComparer.OrdinalIgnoreCase))
        {
            desired.Add(HidMaestroBackendId);
        }

        foreach (var item in desired)
        {
            if (!AvailableBackends.Contains(item))
            {
                AvailableBackends.Add(item);
            }
        }

        for (var i = AvailableBackends.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(AvailableBackends[i]))
            {
                AvailableBackends.RemoveAt(i);
            }
        }
    }

    private void LoadCalibrationDraft()
    {
        _loadingCalibration = true;
        try
        {
            if (IsStickTarget)
            {
                var (stickId, isY) = GetSelectedStickAxis();
                var stick = _calibration.GetStick(stickId);
                var axis = isY ? stick.Y : stick.X;
                LoadAxisFields(axis);
                _stickRadialDeadzone = Sanitize(stick.RadialDeadzone, 0, 0.95, 0.05);
                _stickRadialAntiDeadzone = Sanitize(stick.RadialAntiDeadzone, 0, 0.95, 0);
                _stickBoundaryMode = stick.BoundaryMode;
                _triggerThreshold = 0.02;
            }
            else
            {
                var trigger = _calibration.GetTrigger(_selectedTarget == AnalogCalibrationTarget.RightTrigger);
                LoadAxisFields(new AnalogAxisCalibration
                {
                    Center = trigger.Center,
                    RangeMin = trigger.RangeMin,
                    RangeMax = trigger.RangeMax,
                    Invert = trigger.Invert,
                    Deadzone = trigger.Deadzone,
                    AntiDeadzone = trigger.AntiDeadzone,
                    Saturation = trigger.Saturation,
                    Sensitivity = trigger.Sensitivity,
                    ResponseCurve = trigger.ResponseCurve,
                });
                _triggerThreshold = Sanitize(trigger.Threshold, 0, 0.99, 0.02);
                var leftStick = _calibration.LeftStick;
                _stickRadialDeadzone = Sanitize(leftStick.RadialDeadzone, 0, 0.95, 0.05);
                _stickRadialAntiDeadzone = Sanitize(leftStick.RadialAntiDeadzone, 0, 0.95, 0);
                _stickBoundaryMode = leftStick.BoundaryMode;
            }

            _customCurvePointsText = FormatCurvePoints(_draftCurve);
            _curveValidationMessage = string.Empty;
            _curvePreviewPoints = _draftCurve.Sample(32);
        }
        finally
        {
            _loadingCalibration = false;
        }

        foreach (var property in CalibrationDraftProperties)
        {
            OnPropertyChanged(property);
        }

        OnPropertyChanged(nameof(CalibrationScopeNote));
        UpdateLabOutput();
    }

    private void LoadAxisFields(AnalogAxisCalibration axis)
    {
        _axisCenter = Sanitize(axis.Center, -1000, 1000, 0);
        _axisRangeMin = Sanitize(axis.RangeMin, -1000, 1000, -1);
        _axisRangeMax = Sanitize(axis.RangeMax, -1000, 1000, 1);
        _axisInvert = axis.Invert;
        _axisDeadzone = Sanitize(axis.Deadzone, 0, 0.95, 0);
        _axisAntiDeadzone = Sanitize(axis.AntiDeadzone, 0, 0.95, 0);
        _axisSaturation = Sanitize(axis.Saturation, 0.01, 1, 1);
        _axisSensitivity = Sanitize(axis.Sensitivity, 0, 10, 1);
        _draftCurve = axis.ResponseCurve ?? ResponseCurveDefinition.Linear();
        _curveKind = _draftCurve.Kind;
    }

    private (AnalogStickId StickId, bool IsY) GetSelectedStickAxis() => _selectedTarget switch
    {
        AnalogCalibrationTarget.LeftStickX => (AnalogStickId.Left, false),
        AnalogCalibrationTarget.LeftStickY => (AnalogStickId.Left, true),
        AnalogCalibrationTarget.RightStickX => (AnalogStickId.Right, false),
        _ => (AnalogStickId.Right, true),
    };

    private void SetCalibrationField<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName) || _loadingCalibration)
        {
            return;
        }

        ApplyCalibrationDraft();
    }

    private AnalogAxisCalibration BuildAxisCalibration()
    {
        return new AnalogAxisCalibration
        {
            Center = _axisCenter,
            RangeMin = _axisRangeMin,
            RangeMax = _axisRangeMax,
            Invert = _axisInvert,
            Deadzone = _axisDeadzone,
            AntiDeadzone = _axisAntiDeadzone,
            Saturation = _axisSaturation,
            Sensitivity = _axisSensitivity,
            ResponseCurve = _draftCurve,
        };
    }

    private void ApplyCalibrationDraft()
    {
        var next = IsStickTarget ? BuildCalibrationWithStick() : BuildCalibrationWithTrigger();
        _calibration = next;
        if (BackendId is null)
        {
            _profile.AnalogCalibration = next;
        }
        else
        {
            _profile.SetBackendCalibration(BackendId, next);
            RefreshAvailableBackends();
        }

        MarkDirty();
        UpdateLabOutput();
        ClearBackendOverrideCommand.RaiseCanExecuteChanged();
    }

    private AnalogCalibrationProfile BuildCalibrationWithStick()
    {
        var (stickId, isY) = GetSelectedStickAxis();
        var existing = _calibration.GetStick(stickId);
        var axis = BuildAxisCalibration();
        var newStick = new AnalogStickCalibration
        {
            X = isY ? existing.X : axis,
            Y = isY ? axis : existing.Y,
            RadialDeadzone = _stickRadialDeadzone,
            RadialAntiDeadzone = _stickRadialAntiDeadzone,
            BoundaryMode = _stickBoundaryMode,
        };

        return new AnalogCalibrationProfile
        {
            LeftStick = stickId == AnalogStickId.Left ? newStick : _calibration.LeftStick,
            RightStick = stickId == AnalogStickId.Right ? newStick : _calibration.RightStick,
            LeftTrigger = _calibration.LeftTrigger,
            RightTrigger = _calibration.RightTrigger,
        };
    }

    private AnalogCalibrationProfile BuildCalibrationWithTrigger()
    {
        var existing = _calibration.GetTrigger(_selectedTarget == AnalogCalibrationTarget.RightTrigger);
        var axis = BuildAxisCalibration();
        var trigger = new TriggerCalibration
        {
            Center = axis.Center,
            RangeMin = axis.RangeMin,
            RangeMax = axis.RangeMax,
            Invert = axis.Invert,
            Threshold = _triggerThreshold,
            Deadzone = axis.Deadzone,
            AntiDeadzone = axis.AntiDeadzone,
            Sensitivity = axis.Sensitivity,
            Saturation = axis.Saturation,
            ResponseCurve = _draftCurve,
        };
        _ = existing;
        return new AnalogCalibrationProfile
        {
            LeftStick = _calibration.LeftStick,
            RightStick = _calibration.RightStick,
            LeftTrigger = _selectedTarget == AnalogCalibrationTarget.LeftTrigger ? trigger : _calibration.LeftTrigger,
            RightTrigger = _selectedTarget == AnalogCalibrationTarget.RightTrigger ? trigger : _calibration.RightTrigger,
        };
    }

    private void UpdateLabOutput()
    {
        if (IsStickTarget)
        {
            var (stickId, _) = GetSelectedStickAxis();
            var stick = _calibration.GetStick(stickId);
            LabNormalizedX = stick.X.NormalizeRaw(_labRawX);
            LabNormalizedY = stick.Y.NormalizeRaw(_labRawY);
            var circular = stick.ProcessWithBoundary(_labRawX, _labRawY, StickBoundaryMode.Circular);
            var square = stick.ProcessWithBoundary(_labRawX, _labRawY, StickBoundaryMode.Square);
            LabCircularOutput = DescribeSample(circular);
            LabSquareOutput = DescribeSample(square);
            LabSelectedOutput = DescribeSample(stick.BoundaryMode == StickBoundaryMode.Circular ? circular : square);
            LabTriggerOutput = string.Empty;
        }
        else
        {
            var trigger = _calibration.GetTrigger(_selectedTarget == AnalogCalibrationTarget.RightTrigger);
            var normalized = trigger.NormalizeRaw(_labRawX);
            var processed = trigger.ProcessRaw(_labRawX);
            LabNormalizedX = normalized;
            LabNormalizedY = 0;
            LabCircularOutput = string.Empty;
            LabSquareOutput = string.Empty;
            LabSelectedOutput = string.Empty;
            LabTriggerOutput =
                $"Normalized {normalized.ToString("0.000", CultureInfo.InvariantCulture)} -> " +
                $"output {(byte)Math.Clamp(Math.Round(processed * byte.MaxValue), 0, byte.MaxValue)}/255 " +
                $"({processed.ToString("0.000", CultureInfo.InvariantCulture)})";
        }
    }

    private void RefreshMouseProfileOptions(string preferredSelection)
    {
        var desired = new List<string> { DefaultMouseProfileLabel };
        foreach (var key in _profile.GameMouseStickProfiles.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (!desired.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                desired.Add(key);
            }
        }

        foreach (var profile in _host.GameProfiles.Profiles)
        {
            var name = profile.Name?.Trim();
            if (!string.IsNullOrEmpty(name) && !desired.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                desired.Add(name);
            }
        }

        for (var i = MouseProfileOptions.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(MouseProfileOptions[i], StringComparer.OrdinalIgnoreCase))
            {
                MouseProfileOptions.RemoveAt(i);
            }
        }

        foreach (var item in desired)
        {
            if (!MouseProfileOptions.Contains(item))
            {
                MouseProfileOptions.Add(item);
            }
        }

        var selection = desired.FirstOrDefault(item =>
            string.Equals(item, preferredSelection, StringComparison.OrdinalIgnoreCase))
            ?? DefaultMouseProfileLabel;
        if (!string.Equals(_selectedMouseProfile, selection, StringComparison.Ordinal))
        {
            _selectedMouseProfile = selection;
            OnPropertyChanged(nameof(SelectedMouseProfile));
        }
    }

    private void LoadMouseOptionsDraft(MouseStickOptions options)
    {
        options ??= new MouseStickOptions();
        _loadingMouse = true;
        try
        {
            _mouseEnabled = options.Enabled;
            _mouseMode = options.Mode;
            _mouseTargetStick = options.TargetStick;
            _mouseSensitivityX = Sanitize(options.SensitivityX, 0, 10, 1);
            _mouseSensitivityY = Sanitize(options.SensitivityY, 0, 10, 1);
            _mouseMultiplierX = Sanitize(options.MultiplierX, 0, 10, 1);
            _mouseMultiplierY = Sanitize(options.MultiplierY, 0, 10, 1);
            _mouseInvertX = options.InvertX;
            _mouseInvertY = options.InvertY;
            _mouseDeadzone = Sanitize(options.Deadzone, 0, 10000, 1);
            _mouseAntiDeadzone = Sanitize(options.AntiDeadzone, 0, 0.95, 0);
            _mouseSaturation = Sanitize(options.Saturation, 0.01, 1, 1);
            _mouseCurve = options.ResponseCurveDefinition ?? ResponseCurveDefinition.Linear();
            _mouseCurveKind = _mouseCurve.Kind;
            _mouseCurvePointsText = FormatCurvePoints(_mouseCurve);
            _mouseCurvePreviewPoints = _mouseCurve.Sample(32);
            _mouseCurveValidationMessage = string.Empty;
            _mouseAccelerationEnabled = options.AccelerationEnabled;
            _mouseAccelerationRate = Sanitize(options.AccelerationRate, 0, 10, 1);
            _mouseAccelerationExponent = Sanitize(options.AccelerationExponent, 0.1, 4, 1.5);
            _mouseMaxAccelerationMultiplier = Sanitize(options.MaxAccelerationMultiplier, 1, 10, 2);
            _mouseAccelerationCurve = options.AccelerationCurve ?? ResponseCurveDefinition.Linear();
            _mouseAccelerationCurveKind = _mouseAccelerationCurve.Kind;
            _mouseAccelerationPointsText = FormatCurvePoints(_mouseAccelerationCurve);
            _mouseAccelerationCurvePreviewPoints = _mouseAccelerationCurve.Sample(32);
            _mouseAccelerationValidationMessage = string.Empty;
            _mouseSmoothing = Sanitize(options.Smoothing, 0, 0.95, 0);
            _mouseMaxSpeedX = Sanitize(options.MaxSpeedX, 0, 100000, 0);
            _mouseMaxSpeedY = Sanitize(options.MaxSpeedY, 0, 100000, 0);
            _mouseCenterDecay = Sanitize(options.CenterDecay, 0, 1, 0.5);
            _mouseHipFireSensitivity = Sanitize(options.HipFireSensitivity, 0, 10, 1);
            _mouseAdsSensitivity = Sanitize(options.AdsSensitivity, 0, 10, 1);
        }
        finally
        {
            _loadingMouse = false;
        }

        foreach (var property in MouseDraftProperties)
        {
            OnPropertyChanged(property);
        }

        UpdateMouseProfileDerived();
    }

    private void SetMouseField<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName) || _loadingMouse)
        {
            return;
        }

        ApplyMouseOptionsDraft();
    }

    private void ApplyMouseOptionsDraft()
    {
        if (!TryBuildCurve(_mouseCurveKind, _mouseCurvePointsText, out var curve, out var error))
        {
            MouseCurveValidationMessage = error ?? "Invalid response curve.";
            return;
        }

        if (!TryBuildCurve(_mouseAccelerationCurveKind, _mouseAccelerationPointsText, out var accelerationCurve, out var accelerationError))
        {
            MouseAccelerationValidationMessage = accelerationError ?? "Invalid acceleration curve.";
            return;
        }

        _mouseCurve = curve;
        _mouseAccelerationCurve = accelerationCurve;
        var options = new MouseStickOptions
        {
            Enabled = _mouseEnabled,
            Mode = _mouseMode,
            TargetStick = _mouseTargetStick,
            SensitivityX = _mouseSensitivityX,
            SensitivityY = _mouseSensitivityY,
            MultiplierX = _mouseMultiplierX,
            MultiplierY = _mouseMultiplierY,
            InvertX = _mouseInvertX,
            InvertY = _mouseInvertY,
            ResponseCurve = MouseStickResponseCurve.Linear,
            ResponseCurveDefinition = curve,
            Deadzone = _mouseDeadzone,
            AntiDeadzone = _mouseAntiDeadzone,
            Saturation = _mouseSaturation,
            AccelerationEnabled = _mouseAccelerationEnabled,
            AccelerationRate = _mouseAccelerationRate,
            AccelerationExponent = _mouseAccelerationExponent,
            MaxAccelerationMultiplier = _mouseMaxAccelerationMultiplier,
            AccelerationCurve = accelerationCurve,
            Smoothing = _mouseSmoothing,
            MaxSpeedX = _mouseMaxSpeedX,
            MaxSpeedY = _mouseMaxSpeedY,
            CenterDecay = _mouseCenterDecay,
            HipFireSensitivity = _mouseHipFireSensitivity,
            AdsSensitivity = _mouseAdsSensitivity,
        };

        if (_selectedMouseProfile == DefaultMouseProfileLabel)
        {
            _profile.MouseStick = options;
        }
        else
        {
            _profile.SetGameMouseStick(_selectedMouseProfile, options);
            RefreshMouseProfileOptions(_selectedMouseProfile);
        }

        MarkDirty();
        UpdateMouseProfileDerived();
    }

    private void UpdateMouseProfileDerived()
    {
        OnPropertyChanged(nameof(IsMouseOverride));
        OnPropertyChanged(nameof(MouseProfileDescription));
        ClearMouseOverrideCommand?.RaiseCanExecuteChanged();
    }

    private void LoadArbitrationDraft()
    {
        _loadingArbitration = true;
        try
        {
            var profile = _profile.AnalogArbitration ?? new AnalogArbitrationProfile();
            var settings = profile.GetStick(_selectedArbitrationStick) ?? new StickArbitrationSettings();
            _arbitrationMode = settings.Mode;
            _trajectoryPriority = settings.GetPriority(AnalogSourceKind.Trajectory);
            _keyboardPriority = settings.GetPriority(AnalogSourceKind.Keyboard);
            _mousePriority = settings.GetPriority(AnalogSourceKind.Mouse);
            _externalPriority = settings.GetPriority(AnalogSourceKind.External);
            _trajectoryWeight = Sanitize(settings.GetWeight(AnalogSourceKind.Trajectory), 0, 100, 1);
            _keyboardWeight = Sanitize(settings.GetWeight(AnalogSourceKind.Keyboard), 0, 100, 1);
            _mouseWeight = Sanitize(settings.GetWeight(AnalogSourceKind.Mouse), 0, 100, 1);
            _externalWeight = Sanitize(settings.GetWeight(AnalogSourceKind.External), 0, 100, 1);
        }
        finally
        {
            _loadingArbitration = false;
        }

        foreach (var property in ArbitrationDraftProperties)
        {
            OnPropertyChanged(property);
        }
    }

    private void SetArbitrationField<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName) || _loadingArbitration)
        {
            return;
        }

        ApplyArbitrationDraft();
    }

    private void ApplyArbitrationDraft()
    {
        var settings = new StickArbitrationSettings
        {
            Mode = _arbitrationMode,
            Priorities = new Dictionary<AnalogSourceKind, int>
            {
                [AnalogSourceKind.Trajectory] = _trajectoryPriority,
                [AnalogSourceKind.Keyboard] = _keyboardPriority,
                [AnalogSourceKind.Mouse] = _mousePriority,
                [AnalogSourceKind.External] = _externalPriority,
            },
            BlendWeights = new Dictionary<AnalogSourceKind, double>
            {
                [AnalogSourceKind.Trajectory] = _trajectoryWeight,
                [AnalogSourceKind.Keyboard] = _keyboardWeight,
                [AnalogSourceKind.Mouse] = _mouseWeight,
                [AnalogSourceKind.External] = _externalWeight,
            },
        };

        var current = _profile.AnalogArbitration ?? new AnalogArbitrationProfile();
        _profile.AnalogArbitration = new AnalogArbitrationProfile
        {
            LeftStick = _selectedArbitrationStick == AnalogStickId.Left ? settings : current.LeftStick ?? new StickArbitrationSettings(),
            RightStick = _selectedArbitrationStick == AnalogStickId.Right ? settings : current.RightStick ?? new StickArbitrationSettings(),
        };
        MarkDirty();
    }

    // ---------------------------------------------------------------------
    // Commands
    // ---------------------------------------------------------------------

    private bool CanClearBackendOverride() =>
        BackendId is not null && _profile.BackendAnalogCalibrations.ContainsKey(BackendId);

    private void ClearBackendOverride()
    {
        if (BackendId is null)
        {
            return;
        }

        var backend = BackendId;
        if (_profile.RemoveBackendCalibration(backend))
        {
            RefreshAvailableBackends();
            _calibration = _profile.GetAnalogCalibration(backend);
            LoadCalibrationDraft();
            ClearBackendOverrideCommand.RaiseCanExecuteChanged();
            StatusMessage = $"Removed calibration override for backend '{backend}'.";
        }
    }

    private void ResetCalibration()
    {
        if (BackendId is null)
        {
            _profile.AnalogCalibration = new AnalogCalibrationProfile();
            _calibration = _profile.AnalogCalibration;
        }
        else
        {
            var reset = new AnalogCalibrationProfile();
            _profile.SetBackendCalibration(BackendId, reset);
            _calibration = reset;
        }

        LoadCalibrationDraft();
        MarkDirty();
        ClearBackendOverrideCommand.RaiseCanExecuteChanged();
        StatusMessage = $"Reset {TargetDisplayName} calibration to defaults.";
    }

    private void ClearMouseOverride()
    {
        var key = _selectedMouseProfile;
        if (key == DefaultMouseProfileLabel)
        {
            return;
        }

        if (_profile.RemoveGameMouseStick(key))
        {
            RefreshMouseProfileOptions(DefaultMouseProfileLabel);
            LoadMouseOptionsDraft(_profile.ResolveMouseStick(null));
            MarkDirty();
            StatusMessage = $"Removed mouse-to-stick override for '{key}'.";
        }
    }

    private void ResetMouseProfile()
    {
        var reset = new MouseStickOptions();
        if (_selectedMouseProfile == DefaultMouseProfileLabel)
        {
            _profile.MouseStick = reset;
        }
        else
        {
            _profile.SetGameMouseStick(_selectedMouseProfile, reset);
            RefreshMouseProfileOptions(_selectedMouseProfile);
        }

        LoadMouseOptionsDraft(reset);
        MarkDirty();
        StatusMessage = $"Reset mouse-to-stick settings for '{_selectedMouseProfile}'.";
    }

    private void ResetArbitration()
    {
        var defaults = new StickArbitrationSettings();
        var current = _profile.AnalogArbitration ?? new AnalogArbitrationProfile();
        _profile.AnalogArbitration = new AnalogArbitrationProfile
        {
            LeftStick = _selectedArbitrationStick == AnalogStickId.Left ? defaults : current.LeftStick ?? new StickArbitrationSettings(),
            RightStick = _selectedArbitrationStick == AnalogStickId.Right ? defaults : current.RightStick ?? new StickArbitrationSettings(),
        };
        LoadArbitrationDraft();
        MarkDirty();
        StatusMessage = $"Reset {_selectedArbitrationStick.ToString().ToLowerInvariant()} stick arbitration to defaults.";
    }

    private void ApplyTemporarySensitivity()
    {
        var duration = _temporarySensitivitySeconds > 0
            ? TimeSpan.FromSeconds(_temporarySensitivitySeconds)
            : (TimeSpan?)null;
        _host.AnalogRuntime.SetTemporarySensitivity(_temporarySensitivity, duration);
        StatusMessage = duration is null
            ? $"Applied temporary sensitivity x{_temporarySensitivity.ToString("0.00", CultureInfo.InvariantCulture)} until cleared."
            : $"Applied temporary sensitivity x{_temporarySensitivity.ToString("0.00", CultureInfo.InvariantCulture)} for {_temporarySensitivitySeconds.ToString("0.##", CultureInfo.InvariantCulture)} s.";
    }

    private void ClearTemporarySensitivity()
    {
        _host.AnalogRuntime.ClearTemporarySensitivity();
        StatusMessage = "Cleared temporary sensitivity.";
    }

    private void SaveProfile()
    {
        var errors = _profile.Validate();
        if (errors.Count > 0)
        {
            var message = $"Save failed: {string.Join("; ", errors)}";
            StatusMessage = message;
            _setStatus(message, true);
            return;
        }

        try
        {
            _host.SaveMappingProfile(_profile);
            HasUnsavedChanges = false;
            StatusMessage = $"Profile '{_profile.Name}' analog settings saved.";
            _setStatus($"Mapping profile '{_profile.Name}' saved.");
        }
        catch (Exception exception)
        {
            StatusMessage = $"Save failed: {exception.Message}";
            _setStatus($"Saving mapping profile failed: {exception.Message}", true);
        }
    }

    private void MarkDirty()
    {
        HasUnsavedChanges = true;
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    internal static bool TryBuildCurve(
        ResponseCurveKind kind,
        string? text,
        out ResponseCurveDefinition curve,
        out string? error)
    {
        if (kind != ResponseCurveKind.Custom)
        {
            curve = new ResponseCurveDefinition { Kind = kind };
            error = null;
            return true;
        }

        var points = new List<ResponseCurvePoint>();
        var tokens = (text ?? string.Empty)
            .Replace('\n', ';')
            .Replace('\r', ';')
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            var parts = token.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            {
                curve = ResponseCurveDefinition.Linear();
                error = $"Curve point '{token}' must be formatted as 'input,output'.";
                return false;
            }

            points.Add(new ResponseCurvePoint(x, y));
        }

        if (points.Count < 2)
        {
            curve = ResponseCurveDefinition.Linear();
            error = "A custom response curve needs at least two 'input,output' points separated by ';'.";
            return false;
        }

        var candidate = new ResponseCurveDefinition { Kind = ResponseCurveKind.Custom, Points = points };
        var errors = candidate.Validate();
        if (errors.Count > 0)
        {
            curve = ResponseCurveDefinition.Linear();
            error = string.Join(" ", errors);
            return false;
        }

        curve = candidate;
        error = null;
        return true;
    }

    private static string FormatCurvePoints(ResponseCurveDefinition curve)
    {
        if (curve.Points is { Count: >= 2 })
        {
            return string.Join(
                "; ",
                curve.Points.Select(p =>
                    $"{p.X.ToString("0.###", CultureInfo.InvariantCulture)},{p.Y.ToString("0.###", CultureInfo.InvariantCulture)}"));
        }

        return DefaultCurvePointsText;
    }

    private static string DescribeSample(AnalogStickSample sample) =>
        $"Out X {sample.OutputX.ToString("0.000", CultureInfo.InvariantCulture)} " +
        $"Y {sample.OutputY.ToString("0.000", CultureInfo.InvariantCulture)} " +
        $"(raw {sample.OutputRawX}, {sample.OutputRawY}) | " +
        $"In X {sample.InputNormalizedX.ToString("0.000", CultureInfo.InvariantCulture)} " +
        $"Y {sample.InputNormalizedY.ToString("0.000", CultureInfo.InvariantCulture)}";

    private static string DescribeSource(AnalogStickOutput output) =>
        output.Active
            ? $"{output.Owner?.ToString() ?? "none"} | {output.Mode} | X {output.X.ToString("0.000", CultureInfo.InvariantCulture)} Y {output.Y.ToString("0.000", CultureInfo.InvariantCulture)}"
            : $"Neutral | {output.Mode}";

    private static string FormatPreview(IReadOnlyList<ResponseCurvePoint> points)
    {
        if (points.Count == 0)
        {
            return string.Empty;
        }

        var step = Math.Max(1, points.Count / 9);
        var samples = new List<string>();
        for (var i = 0; i < points.Count; i += step)
        {
            var point = points[i];
            samples.Add(
                $"f({point.X.ToString("0.00", CultureInfo.InvariantCulture)})=" +
                point.Y.ToString("0.000", CultureInfo.InvariantCulture));
        }

        return string.Join("  ", samples);
    }

    private static double ClampUnit(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1.0, 1.0) : 0.0;

    private static double Sanitize(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private void OnHostPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BreadHost.ActiveGameProfile))
        {
            OnPropertyChanged(nameof(MouseProfileDescription));
            RefreshMouseProfileOptions(_selectedMouseProfile);
        }
    }

    private void OnHostProfilesChanged(object? sender, EventArgs e)
    {
        RefreshMouseProfileOptions(_selectedMouseProfile);
    }

    public void Dispose()
    {
        _host.PropertyChanged -= OnHostPropertyChanged;
        _host.ProfilesChanged -= OnHostProfilesChanged;
    }
}

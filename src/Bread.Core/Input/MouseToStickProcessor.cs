namespace Bread.Core.Input;

using System.Diagnostics;
using Bread.Core.Analog;

/// <summary>
/// Maps raw mouse movement deltas to virtual analog stick axis values. Pure, independently
/// testable processing with no UI, gamepad or dispatcher coupling. The pipeline clamps every
/// intermediate and output value so publication always stays within the 16-bit stick range.
/// </summary>
public sealed class MouseToStickProcessor
{
    private const int MaxStickValue = short.MaxValue; // 32767

    private readonly Func<long> _clock;
    private readonly Stopwatch _stopwatch = new();
    private MouseStickOptions _options;
    private double _accumulatedX;
    private double _accumulatedY;
    private double _smoothedX;
    private double _smoothedY;
    private double _temporarySensitivityMultiplier = 1.0;
    private long? _temporarySensitivityExpiresAtTicks;
    private bool _temporarySensitivityActive;

    /// <summary>Gets whether the processor currently produces a non-zero output.</summary>
    public bool HasOutput { get; private set; }

    /// <summary>Gets the last output X value (-32767 to 32767).</summary>
    public short LastX { get; private set; }

    /// <summary>Gets the last output Y value (-32767 to 32767).</summary>
    public short LastY { get; private set; }

    /// <summary>Gets the last raw mouse delta passed to the processor.</summary>
    public double LastRawDeltaX { get; private set; }

    /// <summary>Gets the last raw mouse delta passed to the processor.</summary>
    public double LastRawDeltaY { get; private set; }

    /// <summary>Gets the effective sensitivity multiplier used by the last processed update.</summary>
    public double EffectiveSensitivity { get; private set; } = 1.0;

    /// <summary>Gets whether ADS sensitivity is currently selected.</summary>
    public bool IsAdsActive => AdsActive;

    /// <summary>Gets or sets whether aim-down-sights sensitivity is active.</summary>
    public bool AdsActive { get; private set; }

    /// <summary>Gets the active options.</summary>
    public MouseStickOptions Options => _options;

    public MouseToStickProcessor(MouseStickOptions? options = null, Func<long>? clock = null)
    {
        _options = options ?? new MouseStickOptions();
        _clock = clock ?? Stopwatch.GetTimestamp;
        _stopwatch.Start();
    }

    /// <summary>Replaces the active options (for example when switching per-game profiles).</summary>
    public void UpdateOptions(MouseStickOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _smoothedX = 0;
        _smoothedY = 0;
        _stopwatch.Restart();
    }

    /// <summary>Selects ADS or hip-fire sensitivity.</summary>
    public void SetAdsActive(bool active)
    {
        AdsActive = active;
    }

    /// <summary>
    /// Applies a temporary sensitivity multiplier. When <paramref name="duration"/> is null the
    /// multiplier stays until cleared; otherwise it expires using the processor clock.
    /// </summary>
    public void SetTemporarySensitivity(double multiplier, TimeSpan? duration = null)
    {
        if (!double.IsFinite(multiplier))
        {
            multiplier = 1.0;
        }

        _temporarySensitivityMultiplier = Math.Clamp(multiplier, 0.0, 10.0);
        if (duration is { } window)
        {
            if (window <= TimeSpan.Zero)
            {
                _temporarySensitivityActive = false;
                _temporarySensitivityExpiresAtTicks = null;
                return;
            }

            var ticks = (long)Math.Ceiling(window.TotalSeconds * Stopwatch.Frequency);
            _temporarySensitivityExpiresAtTicks = _clock() + ticks;
        }
        else
        {
            _temporarySensitivityExpiresAtTicks = null;
        }

        _temporarySensitivityActive = true;
    }

    public void ClearTemporarySensitivity()
    {
        _temporarySensitivityActive = false;
        _temporarySensitivityMultiplier = 1.0;
        _temporarySensitivityExpiresAtTicks = null;
    }

    /// <summary>
    /// Processes a mouse movement delta and produces stick output, measuring elapsed time
    /// since the previous call.
    /// </summary>
    /// <param name="deltaX">Raw mouse X delta (pixels, positive = right).</param>
    /// <param name="deltaY">Raw mouse Y delta (pixels, positive = down).</param>
    /// <returns>Normalized stick output as (X, Y) in range [-32767, 32767].</returns>
    public (short X, short Y) Process(double deltaX, double deltaY)
    {
        var elapsed = _stopwatch.Elapsed.TotalSeconds;
        _stopwatch.Restart();
        return Process(deltaX, deltaY, elapsed);
    }

    /// <summary>
    /// Deterministic processing overload with an explicit elapsed time, used by tests and
    /// fixed-step consumers.
    /// </summary>
    public (short X, short Y) Process(double deltaX, double deltaY, double elapsedSeconds)
    {
        LastRawDeltaX = double.IsFinite(deltaX) ? deltaX : 0;
        LastRawDeltaY = double.IsFinite(deltaY) ? deltaY : 0;

        if (!_options.Enabled || _options.Mode == MouseStickMode.Disabled)
        {
            SetOutput(0, 0);
            EffectiveSensitivity = 0;
            return (0, 0);
        }

        var elapsed = double.IsFinite(elapsedSeconds) ? Math.Max(0.0, elapsedSeconds) : 0.0;
        var x = _options.InvertX ? -LastRawDeltaX : LastRawDeltaX;
        var y = _options.InvertY ? -LastRawDeltaY : LastRawDeltaY;

        if (_options.Mode == MouseStickMode.Raw)
        {
            // Raw mode: unfiltered pass-through with no curves, speed limits or decay.
            var rawX = (short)Math.Clamp(Math.Round(x), -MaxStickValue, MaxStickValue);
            var rawY = (short)Math.Clamp(Math.Round(y), -MaxStickValue, MaxStickValue);
            EffectiveSensitivity = 1.0;
            SetOutput(rawX, rawY);
            return (rawX, rawY);
        }

        ApplyDeadzone(ref x, ref y);
        var inputWasZero = x == 0 && y == 0;

        var sensitivityX = Sanitize(_options.SensitivityX, 0.0, 10.0, 1.0) * Sanitize(_options.MultiplierX, 0.0, 10.0, 1.0);
        var sensitivityY = Sanitize(_options.SensitivityY, 0.0, 10.0, 1.0) * Sanitize(_options.MultiplierY, 0.0, 10.0, 1.0);

        var modeMultiplier = Sanitize(
            AdsActive ? _options.AdsSensitivity : _options.HipFireSensitivity,
            0.0,
            10.0,
            1.0);
        var temporaryMultiplier = GetTemporarySensitivityMultiplier();
        EffectiveSensitivity = modeMultiplier * temporaryMultiplier;

        x *= sensitivityX * EffectiveSensitivity;
        y *= sensitivityY * EffectiveSensitivity;

        if (_options.AccelerationEnabled)
        {
            ApplyAcceleration(ref x, ref y);
        }

        var curve = ResolveResponseCurve();
        x = ApplyCurve(x, curve);
        y = ApplyCurve(y, curve);

        x = ClampSpeed(x, _options.MaxSpeedX, elapsed);
        y = ClampSpeed(y, _options.MaxSpeedY, elapsed);

        var smoothing = Sanitize(_options.Smoothing, 0.0, 0.95, 0.0);
        if (smoothing > 0)
        {
            _smoothedX = (_smoothedX * smoothing) + (x * (1.0 - smoothing));
            _smoothedY = (_smoothedY * smoothing) + (y * (1.0 - smoothing));
            x = _smoothedX;
            y = _smoothedY;
        }
        else
        {
            _smoothedX = x;
            _smoothedY = y;
        }

        _accumulatedX = Math.Clamp(_accumulatedX + x, -MaxStickValue, MaxStickValue);
        _accumulatedY = Math.Clamp(_accumulatedY + y, -MaxStickValue, MaxStickValue);

        if (inputWasZero)
        {
            var decay = Sanitize(_options.CenterDecay, 0.0, 1.0, 0.5);
            var factor = decay >= 1.0
                ? 0.0
                : elapsed > 0
                    ? Math.Pow(1.0 - decay, elapsed)
                    : 1.0;
            _accumulatedX *= factor;
            _accumulatedY *= factor;
            _smoothedX *= factor;
            _smoothedY *= factor;
        }

        var (outX, outY) = ApplyOutputBounds(_accumulatedX, _accumulatedY);
        SetOutput(outX, outY);
        return (outX, outY);
    }

    /// <summary>Resets accumulated stick position, smoothing and transient modifiers.</summary>
    public void Reset()
    {
        _accumulatedX = 0;
        _accumulatedY = 0;
        _smoothedX = 0;
        _smoothedY = 0;
        LastRawDeltaX = 0;
        LastRawDeltaY = 0;
        SetOutput(0, 0);
        AdsActive = false;
        ClearTemporarySensitivity();
        _stopwatch.Restart();
    }

    private void SetOutput(short x, short y)
    {
        LastX = x;
        LastY = y;
        HasOutput = x != 0 || y != 0;
    }

    private double GetTemporarySensitivityMultiplier()
    {
        if (!_temporarySensitivityActive)
        {
            return 1.0;
        }

        if (_temporarySensitivityExpiresAtTicks is { } expires && _clock() >= expires)
        {
            ClearTemporarySensitivity();
            return 1.0;
        }

        return _temporarySensitivityMultiplier;
    }

    private void ApplyDeadzone(ref double x, ref double y)
    {
        var deadzone = Sanitize(_options.Deadzone, 0.0, 10000.0, 0.0);
        if (deadzone <= 0)
        {
            return;
        }

        var magnitude = Math.Sqrt((x * x) + (y * y));
        if (magnitude <= deadzone)
        {
            x = 0;
            y = 0;
            return;
        }

        // Radial deadzone: subtract deadzone from magnitude, preserve direction.
        var scale = (magnitude - deadzone) / magnitude;
        x *= scale;
        y *= scale;
    }

    private void ApplyAcceleration(ref double x, ref double y)
    {
        var magnitude = Math.Sqrt((x * x) + (y * y));
        if (magnitude <= 1e-12)
        {
            return;
        }

        var normalized = Math.Clamp(magnitude / MaxStickValue, 0.0, 1.0);
        var rate = Sanitize(_options.AccelerationRate, 0.0, 10.0, 1.0);
        var exponent = Sanitize(_options.AccelerationExponent, 0.1, 4.0, 1.5);
        var maxMultiplier = Sanitize(_options.MaxAccelerationMultiplier, 1.0, 10.0, 2.0);
        var curve = _options.AccelerationCurve ?? ResponseCurveDefinition.Linear();
        var shaped = Math.Pow(curve.EvaluateMagnitude(normalized), exponent);
        var multiplier = Math.Clamp(1.0 + (rate * shaped), 1.0, maxMultiplier);
        x *= multiplier;
        y *= multiplier;
    }

    private ResponseCurveDefinition ResolveResponseCurve()
    {
        if (_options.ResponseCurve != MouseStickResponseCurve.Linear)
        {
            return _options.ResponseCurve switch
            {
                MouseStickResponseCurve.Exponential => ResponseCurveDefinition.Exponential(),
                MouseStickResponseCurve.Sqrt => ResponseCurveDefinition.Sqrt(),
                MouseStickResponseCurve.Smooth => ResponseCurveDefinition.Smooth(),
                _ => ResponseCurveDefinition.Linear(),
            };
        }

        return _options.ResponseCurveDefinition ?? ResponseCurveDefinition.Linear();
    }

    private static double ApplyCurve(double value, ResponseCurveDefinition curve)
    {
        if (!double.IsFinite(value) || value == 0)
        {
            return 0;
        }

        // Response curves operate on a bounded normalized magnitude so custom curves and
        // built-in curves can never produce unbounded values.
        var normalized = Math.Clamp(Math.Abs(value) / MaxStickValue, 0.0, 1.0);
        var shaped = curve.EvaluateMagnitude(normalized) * MaxStickValue;
        return Math.Sign(value) * shaped;
    }

    private static double ClampSpeed(double value, double maxSpeed, double elapsedSeconds)
    {
        if (!double.IsFinite(maxSpeed) || maxSpeed <= 0)
        {
            return value;
        }

        // maxSpeed is in pixels per second; convert to the elapsed frame budget.
        var maxDelta = maxSpeed * Math.Max(0.0, elapsedSeconds);
        return Math.Clamp(value, -maxDelta, maxDelta);
    }

    private (short X, short Y) ApplyOutputBounds(double accumulatedX, double accumulatedY)
    {
        var x = accumulatedX;
        var y = accumulatedY;
        var magnitude = Math.Sqrt((x * x) + (y * y));

        if (magnitude > 1e-12)
        {
            var antiDeadzone = Sanitize(_options.AntiDeadzone, 0.0, 0.95, 0.0);
            if (antiDeadzone > 0)
            {
                var floor = antiDeadzone * MaxStickValue;
                if (magnitude < floor)
                {
                    var scale = floor / magnitude;
                    x *= scale;
                    y *= scale;
                    magnitude = floor;
                }
            }

            var saturation = Sanitize(_options.Saturation, 0.01, 1.0, 1.0) * MaxStickValue;
            if (magnitude > saturation)
            {
                var scale = saturation / magnitude;
                x *= scale;
                y *= scale;
            }
        }

        return (
            (short)Math.Clamp(Math.Round(x), -MaxStickValue, MaxStickValue),
            (short)Math.Clamp(Math.Round(y), -MaxStickValue, MaxStickValue));
    }

    private static double Sanitize(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

/// <summary>
/// Configuration for a mouse-to-stick mapping. Defaults preserve the original processor
/// behavior while exposing the Phase 2 tuning controls (deadzone, anti-deadzone, multipliers,
/// saturation, acceleration, smoothing, ADS/hip-fire and temporary sensitivity).
/// </summary>
public sealed class MouseStickOptions
{
    /// <summary>Whether the mouse-to-stick engine is enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Processing mode: <c>Disabled</c>, <c>Raw</c> (no filtering), or <c>Processed</c>.</summary>
    public MouseStickMode Mode { get; init; } = MouseStickMode.Processed;

    /// <summary>Virtual stick driven by this processor.</summary>
    public AnalogStickId TargetStick { get; init; } = AnalogStickId.Right;

    /// <summary>Sensitivity multiplier for X axis.</summary>
    public double SensitivityX { get; init; } = 1.0;

    /// <summary>Sensitivity multiplier for Y axis.</summary>
    public double SensitivityY { get; init; } = 1.0;

    /// <summary>Additional X multiplier applied after sensitivity.</summary>
    public double MultiplierX { get; init; } = 1.0;

    /// <summary>Additional Y multiplier applied after sensitivity.</summary>
    public double MultiplierY { get; init; } = 1.0;

    /// <summary>Invert X axis.</summary>
    public bool InvertX { get; init; }

    /// <summary>Invert Y axis.</summary>
    public bool InvertY { get; init; }

    /// <summary>Legacy response curve selector applied to bounded normalized input.</summary>
    public MouseStickResponseCurve ResponseCurve { get; init; } = MouseStickResponseCurve.Linear;

    /// <summary>
    /// Response curve definition, including custom curves. Used when
    /// <see cref="ResponseCurve"/> is <see cref="MouseStickResponseCurve.Linear"/>.
    /// </summary>
    public ResponseCurveDefinition ResponseCurveDefinition { get; init; } = ResponseCurveDefinition.Linear();

    /// <summary>Radial deadzone in pixels (movement below this is ignored).</summary>
    public double Deadzone { get; init; } = 1.0;

    /// <summary>Minimum active output magnitude as a fraction of full deflection (0-0.95).</summary>
    public double AntiDeadzone { get; init; }

    /// <summary>Output ceiling as a fraction of full deflection (0.01-1).</summary>
    public double Saturation { get; init; } = 1.0;

    /// <summary>Enables magnitude-dependent acceleration.</summary>
    public bool AccelerationEnabled { get; init; }

    /// <summary>Acceleration strength (0-10).</summary>
    public double AccelerationRate { get; init; } = 1.0;

    /// <summary>Exponent shaping the acceleration curve result (0.1-4).</summary>
    public double AccelerationExponent { get; init; } = 1.5;

    /// <summary>Maximum acceleration multiplier ceiling (1-10).</summary>
    public double MaxAccelerationMultiplier { get; init; } = 2.0;

    /// <summary>Curve shaping acceleration input.</summary>
    public ResponseCurveDefinition AccelerationCurve { get; init; } = ResponseCurveDefinition.Linear();

    /// <summary>Retained fraction of the previous smoothed delta (0 = off, 0.95 = heavy).</summary>
    public double Smoothing { get; init; }

    /// <summary>Maximum output speed in pixels per second (0 = unlimited).</summary>
    public double MaxSpeedX { get; init; }

    /// <summary>Maximum output speed in pixels per second (0 = unlimited).</summary>
    public double MaxSpeedY { get; init; }

    /// <summary>Center decay factor per second when idle (0 = no decay, 1 = instant).</summary>
    public double CenterDecay { get; init; } = 0.5;

    /// <summary>Sensitivity multiplier while not aiming down sights.</summary>
    public double HipFireSensitivity { get; init; } = 1.0;

    /// <summary>Sensitivity multiplier while aiming down sights.</summary>
    public double AdsSensitivity { get; init; } = 1.0;

    public IReadOnlyList<string> Validate(string label = "Mouse-to-stick")
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Mode))
        {
            errors.Add($"{label}: unknown processing mode '{Mode}'.");
        }

        if (!Enum.IsDefined(TargetStick))
        {
            errors.Add($"{label}: unknown target stick '{TargetStick}'.");
        }

        if (!Enum.IsDefined(ResponseCurve))
        {
            errors.Add($"{label}: unknown response curve '{ResponseCurve}'.");
        }

        void CheckFinite(double value, string name, double min, double max)
        {
            if (!double.IsFinite(value) || value < min || value > max)
            {
                errors.Add($"{label}: {name} must be between {min} and {max}.");
            }
        }

        CheckFinite(SensitivityX, "X sensitivity", 0, 10);
        CheckFinite(SensitivityY, "Y sensitivity", 0, 10);
        CheckFinite(MultiplierX, "X multiplier", 0, 10);
        CheckFinite(MultiplierY, "Y multiplier", 0, 10);
        CheckFinite(Deadzone, "deadzone", 0, 10000);
        CheckFinite(AntiDeadzone, "anti-deadzone", 0, 0.95);
        CheckFinite(Saturation, "saturation", 0.01, 1);
        CheckFinite(AccelerationRate, "acceleration rate", 0, 10);
        CheckFinite(AccelerationExponent, "acceleration exponent", 0.1, 4);
        CheckFinite(MaxAccelerationMultiplier, "max acceleration", 1, 10);
        CheckFinite(Smoothing, "smoothing", 0, 0.95);
        CheckFinite(MaxSpeedX, "X max speed", 0, double.MaxValue);
        CheckFinite(MaxSpeedY, "Y max speed", 0, double.MaxValue);
        CheckFinite(CenterDecay, "center decay", 0, 1);
        CheckFinite(HipFireSensitivity, "hip-fire sensitivity", 0, 10);
        CheckFinite(AdsSensitivity, "ADS sensitivity", 0, 10);

        if (ResponseCurveDefinition is null)
        {
            errors.Add($"{label}: response curve definition must not be null.");
        }
        else
        {
            errors.AddRange(ResponseCurveDefinition.Validate().Select(error => $"{label}: {error}"));
        }

        if (AccelerationCurve is null)
        {
            errors.Add($"{label}: acceleration curve must not be null.");
        }
        else
        {
            errors.AddRange(AccelerationCurve.Validate().Select(error => $"{label}: {error}"));
        }

        return errors;
    }
}

/// <summary>Processing mode for mouse-to-stick.</summary>
public enum MouseStickMode
{
    /// <summary>Mouse movement does not affect stick output.</summary>
    Disabled,

    /// <summary>Raw delta pass-through with no filtering or curves.</summary>
    Raw,

    /// <summary>Full processing: deadzone, sensitivity, curves, speed limits, center decay.</summary>
    Processed,
}

/// <summary>Legacy response curve selector for mouse-to-stick.</summary>
public enum MouseStickResponseCurve
{
    /// <summary>Linear response.</summary>
    Linear,

    /// <summary>Exponential (squared) curve for finer low-speed control.</summary>
    Exponential,

    /// <summary>Square root curve for faster response at low speeds.</summary>
    Sqrt,

    /// <summary>Smoothstep curve (S-curve).</summary>
    Smooth,
}

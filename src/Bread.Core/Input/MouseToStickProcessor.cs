namespace Bread.Core.Input;

using System.Diagnostics;

/// <summary>
/// Maps raw mouse movement deltas to virtual analog stick axis values.
/// </summary>
/// <remarks>
/// Pure, independently testable processing: given a mouse delta and configuration,
/// it produces normalized X/Y stick values. No UI, gamepad, or dispatcher coupling.
/// </remarks>
public sealed class MouseToStickProcessor
{
    private const int MaxStickValue = short.MaxValue; // 32767

    private readonly MouseStickOptions _options;
    private readonly Stopwatch _stopwatch = new();
    private double _accumulatedX;
    private double _accumulatedY;

    /// <summary>Gets whether the processor has ever produced a non-zero output.</summary>
    public bool HasOutput { get; private set; }

    /// <summary>Gets the last output X value (-32767 to 32767).</summary>
    public short LastX { get; private set; }

    /// <summary>Gets the last output Y value (-32767 to 32767).</summary>
    public short LastY { get; private set; }

    public MouseToStickProcessor(MouseStickOptions? options = null)
    {
        _options = options ?? new MouseStickOptions();
        _stopwatch.Start();
    }

    /// <summary>
    /// Processes a mouse movement delta and produces stick output.
    /// </summary>
    /// <param name="deltaX">Raw mouse X delta (pixels, positive = right).</param>
    /// <param name="deltaY">Raw mouse Y delta (pixels, positive = down).</param>
    /// <returns>Normalized stick output as (X, Y) in range [-32767, 32767].</returns>
    public (short X, short Y) Process(double deltaX, double deltaY)
    {
        if (_options.Mode == MouseStickMode.Disabled)
        {
            LastX = 0;
            LastY = 0;
            return (0, 0);
        }

        var elapsed = _stopwatch.Elapsed.TotalSeconds;
        _stopwatch.Restart();

        // Apply inversion.
        var x = _options.InvertX ? -deltaX : deltaX;
        var y = _options.InvertY ? -deltaY : deltaY;

        if (_options.Mode == MouseStickMode.Raw)
        {
            // Raw mode: pass-through with no filtering, curves, speed limits, or decay.
            var rawX = (short)Math.Clamp(Math.Round(x), -MaxStickValue, MaxStickValue);
            var rawY = (short)Math.Clamp(Math.Round(y), -MaxStickValue, MaxStickValue);
            LastX = rawX;
            LastY = rawY;
            HasOutput = rawX != 0 || rawY != 0;
            return (rawX, rawY);
        }

        // Processed mode: full filtering pipeline.
        ApplyDeadzone(ref x, ref y);

        // Apply sensitivity multiplier.
        x *= _options.SensitivityX;
        y *= _options.SensitivityY;

        // Apply response curve.
        x = ApplyResponseCurve(x, _options.ResponseCurve);
        y = ApplyResponseCurve(y, _options.ResponseCurve);

        // Apply saturation / maximum speed.
        x = ClampSpeed(x, _options.MaxSpeedX, elapsed);
        y = ClampSpeed(y, _options.MaxSpeedY, elapsed);

        // Accumulate for analog output (stick position drifts back to center when idle).
        _accumulatedX += x;
        _accumulatedY += y;

        // Center decay: when no input, drift back to center.
        if (Math.Abs(x) < 0.001 && Math.Abs(y) < 0.001)
        {
            _accumulatedX *= Math.Pow(1.0 - _options.CenterDecay, elapsed);
            _accumulatedY *= Math.Pow(1.0 - _options.CenterDecay, elapsed);
        }

        // Clamp to stick range.
        var outX = (short)Math.Clamp(Math.Round(_accumulatedX), -MaxStickValue, MaxStickValue);
        var outY = (short)Math.Clamp(Math.Round(_accumulatedY), -MaxStickValue, MaxStickValue);

        LastX = outX;
        LastY = outY;
        HasOutput = outX != 0 || outY != 0;

        return (outX, outY);
    }

    /// <summary>Resets accumulated stick position to center.</summary>
    public void Reset()
    {
        _accumulatedX = 0;
        _accumulatedY = 0;
        LastX = 0;
        LastY = 0;
        HasOutput = false;
        _stopwatch.Restart();
    }

    private void ApplyDeadzone(ref double x, ref double y)
    {
        if (_options.Deadzone <= 0)
        {
            return;
        }

        var magnitude = Math.Sqrt(x * x + y * y);
        if (magnitude <= _options.Deadzone)
        {
            x = 0;
            y = 0;
            return;
        }

        // Radial deadzone: subtract deadzone from magnitude, preserve direction.
        var scale = (magnitude - _options.Deadzone) / magnitude;
        x *= scale;
        y *= scale;
    }

    private static double ApplyResponseCurve(double value, MouseStickResponseCurve curve)
    {
        var sign = Math.Sign(value);
        var abs = Math.Abs(value);

        var normalized = curve switch
        {
            MouseStickResponseCurve.Linear => abs,
            MouseStickResponseCurve.Exponential => abs * abs,
            MouseStickResponseCurve.Sqrt => Math.Sqrt(abs),
            MouseStickResponseCurve.Smooth => abs * abs * (3.0 - 2.0 * abs), // smoothstep
            _ => abs,
        };

        return sign * normalized;
    }

    private double ClampSpeed(double value, double maxSpeed, double elapsedSeconds)
    {
        if (maxSpeed <= 0)
        {
            return value;
        }

        // Convert pixels-per-second to per-frame equivalent, then clamp.
        var maxDelta = maxSpeed * elapsedSeconds;
        return Math.Clamp(value, -maxDelta, maxDelta);
    }
}

/// <summary>
/// Configuration for a mouse-to-stick mapping.
/// </summary>
public sealed class MouseStickOptions
{
    /// <summary>Whether the mouse-to-stick engine is enabled.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Processing mode: <c>Disabled</c>, <c>Raw</c> (no filtering), or <c>Processed</c>.</summary>
    public MouseStickMode Mode { get; init; } = MouseStickMode.Processed;

    /// <summary>Sensitivity multiplier for X axis.</summary>
    public double SensitivityX { get; init; } = 1.0;

    /// <summary>Sensitivity multiplier for Y axis.</summary>
    public double SensitivityY { get; init; } = 1.0;

    /// <summary>Invert X axis.</summary>
    public bool InvertX { get; init; }

    /// <summary>Invert Y axis.</summary>
    public bool InvertY { get; init; }

    /// <summary>Response curve applied to input values.</summary>
    public MouseStickResponseCurve ResponseCurve { get; init; } = MouseStickResponseCurve.Linear;

    /// <summary>Maximum output speed in pixels per second (0 = unlimited).</summary>
    public double MaxSpeedX { get; init; } = 0;

    /// <summary>Maximum output speed in pixels per second (0 = unlimited).</summary>
    public double MaxSpeedY { get; init; } = 0;

    /// <summary>Center decay factor per second when idle (0 = no decay, 1 = instant).</summary>
    public double CenterDecay { get; init; } = 0.5;

    /// <summary>Radial deadzone in pixels (movement below this is ignored).</summary>
    public double Deadzone { get; init; } = 1.0;
}

/// <summary>
/// Processing mode for mouse-to-stick.
/// </summary>
public enum MouseStickMode
{
    /// <summary>Mouse movement does not affect stick output.</summary>
    Disabled,

    /// <summary>Raw delta pass-through with no filtering or curves.</summary>
    Raw,

    /// <summary>Full processing: deadzone, sensitivity, curves, speed limits, center decay.</summary>
    Processed,
}

/// <summary>
/// Response curve applied to mouse input before stick output.
/// </summary>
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

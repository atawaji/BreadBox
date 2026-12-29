namespace Bread.Core.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Input;

public class MouseToStickProcessorTests
{
    [Fact]
    public void DisabledMode_ReturnsZero()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Disabled });
        var (x, y) = processor.Process(100, 100);
        Assert.Equal(0, x);
        Assert.Equal(0, y);
        Assert.False(processor.HasOutput);
    }

    [Fact]
    public void RawMode_PassesThroughDeltaClampedToShort()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Raw });
        var (x, y) = processor.Process(5000, -3000);
        Assert.Equal(5000, x);
        Assert.Equal(-3000, y);
        Assert.True(processor.HasOutput);
    }

    [Fact]
    public void RawMode_InvertX_FlipsSign()
    {
        var normal = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Raw });
        var inverted = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Raw, InvertX = true });

        var (nx, _) = normal.Process(1000, 0);
        var (ix, _) = inverted.Process(1000, 0);

        Assert.Equal(1000, nx);
        Assert.Equal(-1000, ix);
    }

    [Fact]
    public void RawMode_InvertY_FlipsSign()
    {
        var normal = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Raw });
        var inverted = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Raw, InvertY = true });

        var (_, ny) = normal.Process(0, 1000);
        var (_, iy) = inverted.Process(0, 1000);

        Assert.Equal(1000, ny);
        Assert.Equal(-1000, iy);
    }

    [Fact]
    public void ProcessedMode_SmallDelta_BelowDeadzone_ReturnsZero()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            Deadzone = 10.0,
        });
        var (x, y) = processor.Process(1, 1);
        Assert.Equal(0, x);
        Assert.Equal(0, y);
        Assert.False(processor.HasOutput);
    }

    [Fact]
    public void ProcessedMode_SensitivityX_ScalesOutput()
    {
        var low = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            SensitivityX = 0.5,
        });
        var high = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            SensitivityX = 2.0,
        });

        var (lx, _) = low.Process(1000, 0);
        var (hx, _) = high.Process(1000, 0);

        Assert.True(hx > lx);
        Assert.True(lx > 0);
    }

    [Fact]
    public void ProcessedMode_ExponentialCurve_AttenuatesNormalizedLowValues()
    {
        var linear = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            ResponseCurve = MouseStickResponseCurve.Linear,
            Deadzone = 0,
        });
        var exp = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            ResponseCurve = MouseStickResponseCurve.Exponential,
            Deadzone = 0,
        });

        // Curves operate on bounded normalized magnitude: exponential (squared) attenuates small deltas.
        var (lx, _) = linear.Process(100, 0);
        var (ex, _) = exp.Process(100, 0);

        Assert.True(ex < lx);
        Assert.True(lx > 0);
    }

    [Fact]
    public void ProcessedMode_MaxSpeed_LimitsOutput()
    {
        var limited = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            MaxSpeedX = 1.0, // Very low max speed
        });
        var unlimited = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            MaxSpeedX = 0, // Unlimited
        });

        // Large delta - limited should clamp, unlimited should not
        var (lx, _) = limited.Process(10000, 0);
        var (ux, _) = unlimited.Process(10000, 0);

        Assert.True(ux > lx);
        Assert.True(lx >= 0);
    }

    [Fact]
    public void Reset_ClearsOutput()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions { Mode = MouseStickMode.Raw });
        _ = processor.Process(5000, 5000);
        Assert.True(processor.HasOutput);

        processor.Reset();
        Assert.False(processor.HasOutput);
        Assert.Equal(0, processor.LastX);
        Assert.Equal(0, processor.LastY);
    }

    [Fact]
    public void ProcessedMode_CenterDecay_ReturnsToZero()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            Deadzone = 0,
            CenterDecay = 1.0, // instant decay
        });

        _ = processor.Process(1000, 0);
        Assert.True(processor.HasOutput);

        // Send zero input - with instant decay, output should return to center
        var (x, y) = processor.Process(0, 0);
        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }

    [Fact]
    public void ProcessedMode_AxisMultipliers_ApplyPerAxis()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            SensitivityX = 1.0,
            SensitivityY = 1.0,
            MultiplierX = 2.0,
            MultiplierY = 0.5,
        });

        var (x, y) = processor.Process(100, 100, 0.0);

        Assert.Equal(200, x);
        Assert.Equal(50, y);
        Assert.Equal(1.0, processor.EffectiveSensitivity);
    }

    [Fact]
    public void ProcessedMode_RadialDeadzone_RemovesLowMagnitudeAndRescales()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 10,
            CenterDecay = 0,
        });

        Assert.Equal((0, 0), processor.Process(6, 8, 0.0));
        var (x, y) = processor.Process(20, 0, 0.0);
        Assert.Equal(10, x);
        Assert.Equal(0, y);
    }

    [Fact]
    public void ProcessedMode_AntiDeadzone_LiftsNonZeroOutputToFloor()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            AntiDeadzone = 0.25,
            CenterDecay = 0,
        });

        var (x, y) = processor.Process(100, 0, 0.0);

        Assert.InRange(x, 8191, 8193);
        Assert.Equal(0, y);
    }

    [Fact]
    public void ProcessedMode_Saturation_CapsOutputCeiling()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            Saturation = 0.5,
            CenterDecay = 0,
        });

        var (x, y) = processor.Process(30000, 0, 0.0);

        Assert.InRange(x, 16383, 16384);
        Assert.Equal(0, y);
    }

    [Fact]
    public void ProcessedMode_Acceleration_IncreasesMagnitudeForLargeDeltas()
    {
        MouseStickOptions Options(bool acceleration) => new()
        {
            Deadzone = 0,
            CenterDecay = 0,
            AccelerationEnabled = acceleration,
            AccelerationRate = 1.0,
            AccelerationExponent = 1.0,
            MaxAccelerationMultiplier = 2.0,
            ResponseCurve = MouseStickResponseCurve.Linear,
        };

        var plain = new MouseToStickProcessor(Options(false));
        var accelerated = new MouseToStickProcessor(Options(true));

        var (plainX, _) = plain.Process(20000, 0, 0.0);
        var (accelX, _) = accelerated.Process(20000, 0, 0.0);

        Assert.True(accelX > plainX);
        Assert.InRange(accelX, 32200, 32210);
        Assert.True(accelX <= short.MaxValue);
    }

    [Fact]
    public void ProcessedMode_MaxSpeed_UsesElapsedTimeBudget()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            MaxSpeedX = 100,
            CenterDecay = 0,
        });

        Assert.Equal((50, 0), processor.Process(500, 0, 0.5));
        processor.Reset();
        Assert.Equal((10, 0), processor.Process(500, 0, 0.1));
    }

    [Fact]
    public void ProcessedMode_Smoothing_RetainsPreviousDelta()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            Smoothing = 0.5,
            CenterDecay = 0,
        });

        // First sample blends against the initial zero state: 0 * 0.5 + 100 * 0.5.
        Assert.Equal((50, 0), processor.Process(100, 0, 0.0));
        // Second sample keeps half of the previous smoothed value: 50 * 0.5 + 200 * 0.5 = 125,
        // which accumulates onto the previous stick position (50 + 125).
        Assert.Equal((175, 0), processor.Process(200, 0, 0.0));
    }

    [Fact]
    public void ProcessedMode_CustomResponseCurve_ShapesOutput()
    {
        var linear = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            CenterDecay = 0,
            ResponseCurveDefinition = ResponseCurveDefinition.Linear(),
        });
        var custom = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            CenterDecay = 0,
            ResponseCurveDefinition = ResponseCurveDefinition.Custom(
                new ResponseCurvePoint(0, 0),
                new ResponseCurvePoint(0.1, 0.5),
                new ResponseCurvePoint(1, 1)),
        });

        var (linearX, _) = linear.Process(1000, 0, 0.0);
        var (customX, _) = custom.Process(1000, 0, 0.0);

        Assert.InRange(linearX, 999, 1001);
        Assert.True(customX > linearX);
    }

    [Fact]
    public void ProcessedMode_AdsAndHipFireSensitivity_SelectByAdsActive()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            CenterDecay = 0,
            HipFireSensitivity = 1.0,
            AdsSensitivity = 0.5,
        });

        var (hipX, _) = processor.Process(200, 0, 0.0);
        Assert.Equal(200, hipX);
        Assert.Equal(1.0, processor.EffectiveSensitivity);

        processor.Reset();
        processor.SetAdsActive(true);
        Assert.True(processor.IsAdsActive);
        var (adsX, _) = processor.Process(200, 0, 0.0);
        Assert.Equal(100, adsX);
        Assert.Equal(0.5, processor.EffectiveSensitivity);
    }

    [Fact]
    public void TemporarySensitivity_AppliesMultiplier_AndExpiresOnClock()
    {
        long now = 1000;
        MouseStickOptions Options() => new()
        {
            Deadzone = 0,
            CenterDecay = 0,
            SensitivityX = 1.0,
            HipFireSensitivity = 1.0,
        };

        var active = new MouseToStickProcessor(Options(), clock: () => now);
        active.SetTemporarySensitivity(0.5, TimeSpan.FromSeconds(1));
        var (firstX, _) = active.Process(200, 0, 0.0);
        Assert.Equal(100, firstX);
        Assert.Equal(0.5, active.EffectiveSensitivity);

        var expiring = new MouseToStickProcessor(Options(), clock: () => now);
        expiring.SetTemporarySensitivity(0.5, TimeSpan.FromSeconds(1));
        now += (long)(Stopwatch.Frequency * 2);
        var (expiredX, _) = expiring.Process(200, 0, 0.0);
        Assert.Equal(200, expiredX);
        Assert.Equal(1.0, expiring.EffectiveSensitivity);

        var indefinite = new MouseToStickProcessor(Options(), clock: () => now);
        indefinite.SetTemporarySensitivity(2.0);
        var (doubledX, _) = indefinite.Process(100, 0, 0.0);
        Assert.Equal(200, doubledX);
        Assert.Equal(2.0, indefinite.EffectiveSensitivity);
        indefinite.ClearTemporarySensitivity();
        indefinite.Reset();
        var (clearedX, _) = indefinite.Process(100, 0, 0.0);
        Assert.Equal(100, clearedX);
        Assert.Equal(1.0, indefinite.EffectiveSensitivity);
    }

    [Fact]
    public void TemporarySensitivity_ClampsAndIgnoresNonFinite()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions { Deadzone = 0, CenterDecay = 0 });

        processor.SetTemporarySensitivity(999);
        var (x, _) = processor.Process(100, 0, 0.0);
        Assert.Equal(1000, x);

        processor.Reset();
        processor.SetTemporarySensitivity(double.NaN);
        var (resetX, _) = processor.Process(100, 0, 0.0);
        Assert.Equal(100, resetX);
    }

    [Fact]
    public void RawMode_IgnoresDeadzoneSensitivityAndSmoothing()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Mode = MouseStickMode.Raw,
            Deadzone = 1000,
            SensitivityX = 5,
            Smoothing = 0.9,
            CenterDecay = 1.0,
        });

        Assert.Equal((5, -3), processor.Process(5, -3, 1.0));
        Assert.Equal(1.0, processor.EffectiveSensitivity);
        Assert.True(processor.HasOutput);
    }

    [Fact]
    public void UpdateOptions_ReplacesConfigurationAndClearsSmoothing()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            Smoothing = 0.5,
            CenterDecay = 0,
        });
        processor.Process(100, 0, 0.0);
        processor.SetAdsActive(true);

        processor.UpdateOptions(new MouseStickOptions
        {
            Deadzone = 0,
            Smoothing = 0,
            CenterDecay = 0,
            SensitivityX = 3,
        });

        Assert.Equal(3, processor.Options.SensitivityX);
        // UpdateOptions resets smoothing but keeps ADS selection until Reset or SetAdsActive.
        Assert.True(processor.IsAdsActive);
        processor.Reset();
        Assert.False(processor.IsAdsActive);
    }

    [Fact]
    public void Process_NonFiniteDeltasAndElapsed_AreTreatedAsZero()
    {
        var processor = new MouseToStickProcessor(new MouseStickOptions
        {
            Deadzone = 0,
            CenterDecay = 1.0,
        });

        var (x, y) = processor.Process(double.NaN, double.PositiveInfinity, double.NaN);

        Assert.Equal(0, x);
        Assert.Equal(0, y);
        Assert.Equal(0, processor.LastRawDeltaX);
        Assert.Equal(0, processor.LastRawDeltaY);
    }

    [Fact]
    public void Validate_ReportsOutOfRangeOptionsAndInvalidCurves()
    {
        var options = new MouseStickOptions
        {
            Mode = (MouseStickMode)99,
            TargetStick = (AnalogStickId)88,
            ResponseCurve = (MouseStickResponseCurve)77,
            SensitivityX = -1,
            SensitivityY = double.NaN,
            MultiplierX = 11,
            MultiplierY = -0.1,
            Deadzone = -1,
            AntiDeadzone = 1,
            Saturation = 0.001,
            AccelerationRate = 11,
            AccelerationExponent = 5,
            MaxAccelerationMultiplier = 0.5,
            Smoothing = 1,
            MaxSpeedX = -5,
            MaxSpeedY = double.PositiveInfinity,
            CenterDecay = 1.5,
            HipFireSensitivity = -1,
            AdsSensitivity = 11,
            ResponseCurveDefinition = ResponseCurveDefinition.Custom(new ResponseCurvePoint(0.5, 0.5)),
            AccelerationCurve = null!,
        };

        var errors = options.Validate("Test");

        Assert.Contains(errors, e => e.Contains("unknown processing mode", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("unknown target stick", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("unknown response curve", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("X sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Y sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("X multiplier", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Y multiplier", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("deadzone", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("anti-deadzone", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("saturation", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("acceleration rate", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("acceleration exponent", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("max acceleration", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("smoothing", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("X max speed", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("Y max speed", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("center decay", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("hip-fire sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("ADS sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("custom response curve needs at least two points", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("acceleration curve must not be null", StringComparison.Ordinal));

        var defaults = new MouseStickOptions();
        Assert.Empty(defaults.Validate());
    }
}

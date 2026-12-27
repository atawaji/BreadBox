namespace Bread.Core.Tests;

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
    public void ProcessedMode_ExponentialCurve_AmplifiesLargeValues()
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

        // For values > 1, exponential (squared) produces larger output than linear.
        var (lx, _) = linear.Process(100, 0);
        var (ex, _) = exp.Process(100, 0);

        Assert.True(ex > lx);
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
}

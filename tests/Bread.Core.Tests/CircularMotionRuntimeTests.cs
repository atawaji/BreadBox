namespace Bread.Core.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;

public class CircularMotionRuntimeTests
{
    private static readonly long Base = Stopwatch.Frequency * 10L;

    private static long Ms(double milliseconds) =>
        (long)Math.Round(milliseconds * Stopwatch.Frequency / 1000.0);

    private static AnalogCalibrationProfile CleanCalibration(
        double deadzone = 0,
        double xSaturation = 1) => new()
    {
        LeftStick = new AnalogStickCalibration
        {
            RadialDeadzone = deadzone,
            X = new AnalogAxisCalibration { Saturation = xSaturation },
            Y = new AnalogAxisCalibration { Saturation = xSaturation },
        },
        RightStick = new AnalogStickCalibration
        {
            RadialDeadzone = deadzone,
            X = new AnalogAxisCalibration { Saturation = xSaturation },
            Y = new AnalogAxisCalibration { Saturation = xSaturation },
        },
    };

    private static AnalogCircularMotionProfile EnabledLeft(
        CircularInterruptionPolicy policy = CircularInterruptionPolicy.Replace) => new()
        {
            LeftStick = new StickCircularMotionSettings
            {
                Enabled = true,
                InterruptionPolicy = policy,
            },
        };

    [Fact]
    public void Runtime_IntegratesCircularMotionIntoCalibratedOutput()
    {
        var runtime = new AnalogControlRuntime(CleanCalibration());
        runtime.SetCircularMotionProfile(EnabledLeft());

        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, Base);
        var start = runtime.Update(Base);
        Assert.Equal(0, start.LeftSample.OutputRawX);
        Assert.True(runtime.GetCircularState(AnalogStickId.Left).Transitioning);

        var half = runtime.Update(Base + Ms(30));
        Assert.Equal(0.5, half.LeftSample.OutputX, 4);
        Assert.True(runtime.GetCircularState(AnalogStickId.Left).Transitioning);

        var done = runtime.Update(Base + Ms(60));
        Assert.Equal(short.MaxValue, done.LeftSample.OutputRawX);
        Assert.Equal(0, done.LeftSample.OutputRawY);
        var state = runtime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.Equal(1.0, state.RequestedX, 5);
        Assert.Equal(1.0, state.EmittedX, 5);
    }

    [Fact]
    public void Runtime_CircularOutputRespectsDeadzoneAndSaturationBounds()
    {
        var runtime = new AnalogControlRuntime(CleanCalibration(deadzone: 0.6, xSaturation: 0.5));
        runtime.SetCircularMotionProfile(EnabledLeft());

        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, Base);

        // Mid-transition magnitude 0.5 is inside the 0.6 deadzone, so calibrated output is neutral.
        var dead = runtime.Update(Base + Ms(30));
        Assert.Equal(0, dead.LeftSample.OutputRawX);
        Assert.Equal(0, dead.LeftSample.OutputRawY);

        // Full deflection is outside the deadzone and then saturated to 0.5.
        var full = runtime.Update(Base + Ms(60));
        Assert.InRange(full.LeftSample.OutputRawX, 16380, 16388);
        Assert.InRange(full.LeftSample.OutputX, 0.499, 0.501);
        Assert.True(full.LeftSample.OutputMagnitude <= 1.0);
    }

    [Fact]
    public void Runtime_CircularDiagnosticsAreOptIn()
    {
        var runtime = new AnalogControlRuntime(CleanCalibration());
        runtime.SetCircularMotionProfile(EnabledLeft());
        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, Base);
        runtime.Update(Base + Ms(15));
        Assert.Empty(runtime.GetCircularDiagnostics());

        runtime.CircularDiagnosticsEnabled = true;
        runtime.Update(Base + Ms(30));
        var entries = runtime.GetCircularDiagnostics();
        Assert.NotEmpty(entries);
        Assert.Contains(entries, e => e.Stick == AnalogStickId.Left && e.RequestedX > 0.9);
        runtime.ClearCircularDiagnostics();
        Assert.Empty(runtime.GetCircularDiagnostics());
    }

    [Fact]
    public void Runtime_FullRotationWorksWhenCircularMotionIsOff()
    {
        var runtime = new AnalogControlRuntime(CleanCalibration());
        runtime.SetCircularMotionProfile(new AnalogCircularMotionProfile());

        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, Base);
        runtime.Update(Base);
        runtime.TriggerFullRotation(AnalogStickId.Left, FullRotationDirection.Clockwise, Base);

        var half = runtime.Update(Base + Ms(120));
        Assert.True(runtime.GetCircularState(AnalogStickId.Left).Rotating);
        Assert.Equal(short.MinValue, half.LeftSample.OutputRawX);
        Assert.Equal(0, half.LeftSample.OutputRawY);

        var done = runtime.Update(Base + Ms(240));
        Assert.False(runtime.GetCircularState(AnalogStickId.Left).Rotating);
        Assert.Equal(short.MaxValue, done.LeftSample.OutputRawX);
        Assert.Equal(0, done.LeftSample.OutputRawY);
    }

    [Fact]
    public void Runtime_PresetAxisDiagonal_IsNormalizedWithinUnitCircle()
    {
        var runtime = new AnalogControlRuntime(CleanCalibration());
        runtime.SetCircularMotionProfile(new AnalogCircularMotionProfile());

        runtime.SubmitPresetAxis((uint)XboxAxis.X, short.MaxValue, Base);
        runtime.SubmitPresetAxis((uint)XboxAxis.Y, short.MaxValue, Base);
        var frame = runtime.Update(Base);

        Assert.Equal(Math.Sqrt(0.5), frame.LeftSample.OutputX, 4);
        Assert.Equal(Math.Sqrt(0.5), frame.LeftSample.OutputY, 4);
        Assert.InRange(frame.LeftSample.OutputMagnitude, 0.0, 1.0001);
        Assert.True(frame.LeftSample.OutputRawX <= short.MaxValue);
        Assert.True(frame.LeftSample.OutputRawY <= short.MaxValue);
    }

    [Fact]
    public void Runtime_DisabledPresetAxisDiagonal_RespectsSquareCalibrationBoundary()
    {
        var calibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                BoundaryMode = StickBoundaryMode.Square,
                X = new AnalogAxisCalibration { Saturation = 1 },
                Y = new AnalogAxisCalibration { Saturation = 1 },
            },
            RightStick = CleanCalibration().RightStick,
        };
        var runtime = new AnalogControlRuntime(calibration);
        runtime.SetCircularMotionProfile(new AnalogCircularMotionProfile());

        runtime.SubmitPresetAxis((uint)XboxAxis.X, short.MaxValue, Base);
        runtime.SubmitPresetAxis((uint)XboxAxis.Y, short.MaxValue, Base);
        var frame = runtime.Update(Base);

        // With circular motion Off, normalization is skipped so the calibration's Square
        // boundary keeps each axis at full deflection instead of scaling to 0.707.
        Assert.Equal(1.0, frame.LeftSample.OutputX, 4);
        Assert.Equal(1.0, frame.LeftSample.OutputY, 4);
        Assert.Equal(short.MaxValue, frame.LeftSample.OutputRawX);
        Assert.Equal(short.MaxValue, frame.LeftSample.OutputRawY);
        Assert.Equal(1.0, frame.LeftSample.OutputMagnitude, 4);
        Assert.Equal(StickBoundaryMode.Square, frame.LeftSample.BoundaryMode);
    }

    [Fact]
    public void Runtime_ResetCancelsMotionAndPhysicalGateState()
    {
        var runtime = new AnalogControlRuntime(CleanCalibration());
        var profile = EnabledLeft();
        profile.LeftStick.EnableKey = InputKey.LeftAlt;
        profile.LeftStick.EnableKeyMode = CircularEnableMode.Held;
        runtime.SetCircularMotionProfile(profile);

        runtime.SetPhysicalKeyState(InputKey.LeftAlt, isDown: true, Base);
        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, Base);
        runtime.Update(Base + Ms(30));
        Assert.True(runtime.GetCircularState(AnalogStickId.Left).Transitioning);
        Assert.True(runtime.LastFrame.LeftSample.OutputRawX > 0);

        runtime.Reset();
        Assert.Equal(0, runtime.LastFrame.LeftSample.OutputRawX);
        var state = runtime.GetCircularState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.False(state.Rotating);
        Assert.Equal(0, state.EmittedX);
        Assert.Equal(0, state.RequestedX);
        Assert.False(state.GateOpen);

        var after = runtime.Update(Ms(5000));
        Assert.Equal(0, after.LeftSample.OutputRawX);
        Assert.Equal(0, after.LeftSample.OutputRawY);
    }
}

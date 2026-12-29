namespace Bread.Core.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public class AnalogControlRuntimeTests
{
    private static AnalogCalibrationProfile ZeroDeadzoneCalibration() => new()
    {
        LeftStick = new AnalogStickCalibration
        {
            RadialDeadzone = 0,
            RadialAntiDeadzone = 0,
            X = new AnalogAxisCalibration(),
            Y = new AnalogAxisCalibration(),
        },
        RightStick = new AnalogStickCalibration
        {
            RadialDeadzone = 0,
            RadialAntiDeadzone = 0,
            X = new AnalogAxisCalibration(),
            Y = new AnalogAxisCalibration(),
        },
    };

    [Fact]
    public void Update_AppliesCalibrationAndPublishesOneContributor()
    {
        var calibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                RadialDeadzone = 0,
                BoundaryMode = StickBoundaryMode.Square,
                X = new AnalogAxisCalibration { Invert = true, Saturation = 0.5 },
                Y = new AnalogAxisCalibration(),
            },
        };
        var runtime = new AnalogControlRuntime(calibration);
        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0.5, true, 100);

        var frame = runtime.Update(100);
        Assert.Equal(-0.5, frame.LeftSample.OutputX, 5);
        Assert.Equal(0.5, frame.LeftSample.OutputY, 5);
        Assert.Equal(short.MinValue / 2, frame.LeftSample.OutputRawX);
        Assert.False(frame.RightSample.OutputX != 0);

        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);
        runtime.Publish(output, frame);
        Assert.Equal(1, output.ActiveContributorCount);
        Assert.Equal(frame.LeftSample.OutputRawX, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(frame.LeftSample.OutputRawY, gamepad.GetAxisState((uint)XboxAxis.Y));

        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 0, 0, false, 200);
        var neutral = runtime.Update(200);
        runtime.Publish(output, neutral);
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal(0, output.ActiveContributorCount);
    }

    [Fact]
    public void Update_RejectsNonMonotonicTimestampAndResetRestartsClock()
    {
        var runtime = new AnalogControlRuntime(ZeroDeadzoneCalibration());
        runtime.Update(1000);
        Assert.Throws<ArgumentOutOfRangeException>(() => runtime.Update(999));
        runtime.Reset();
        runtime.Update(10);
        Assert.True(runtime.LastFrame.LeftSample.OutputX == 0);
    }

    [Fact]
    public void ProcessMouseMovement_ProcessedModeDrivesTargetStickAndDecays()
    {
        var runtime = new AnalogControlRuntime(
            ZeroDeadzoneCalibration(),
            mouseOptions: new MouseStickOptions
            {
                Mode = MouseStickMode.Processed,
                TargetStick = AnalogStickId.Right,
                Deadzone = 0,
                CenterDecay = 1.0,
            });
        var frequency = System.Diagnostics.Stopwatch.Frequency;
        runtime.ProcessMouseMovement(10000, 0, frequency);
        var active = runtime.Update(frequency);
        Assert.True(active.RightSample.OutputX > 0.2);
        Assert.Equal(0, active.LeftSample.OutputX);

        // An idle update with instant center decay returns the stick to rest.
        var idle = runtime.Update(frequency + (long)(0.1 * frequency));
        Assert.Equal(0, idle.RightSample.OutputRawX);
        Assert.Equal(0, idle.RightSample.OutputRawY);
    }

    [Fact]
    public void ProcessMouseMovement_RawModeHoldsThenReleases()
    {
        var runtime = new AnalogControlRuntime(
            ZeroDeadzoneCalibration(),
            mouseOptions: new MouseStickOptions
            {
                Mode = MouseStickMode.Raw,
                TargetStick = AnalogStickId.Left,
                Deadzone = 0,
            });
        var frequency = System.Diagnostics.Stopwatch.Frequency;
        runtime.ProcessMouseMovement(1000, -500, frequency);
        var held = runtime.Update(frequency + frequency / 100);
        Assert.Equal(1000, held.LeftSample.OutputRawX);
        Assert.Equal(-500, held.LeftSample.OutputRawY);

        var released = runtime.Update(frequency + frequency / 20);
        Assert.Equal(0, released.LeftSample.OutputRawX);
        Assert.Equal(0, released.LeftSample.OutputRawY);
    }

    [Fact]
    public void TriggerAndStickHelpersUseConfiguredCalibration()
    {
        var calibration = new AnalogCalibrationProfile
        {
            LeftTrigger = new TriggerCalibration { RangeMin = 0, RangeMax = 1, Threshold = 0, Deadzone = 0 },
            RightTrigger = new TriggerCalibration { RangeMin = 0, RangeMax = 1, Invert = true, Threshold = 0 },
            LeftStick = new AnalogStickCalibration
            {
                RadialDeadzone = 0,
                X = new AnalogAxisCalibration { Invert = true },
            },
        };
        var runtime = new AnalogControlRuntime(calibration);

        Assert.Equal(128, runtime.CalibrateTrigger(false, (byte)128));
        Assert.Equal(127, runtime.CalibrateTrigger(true, (byte)128));
        Assert.Equal(0.5, runtime.ProcessStickSample(AnalogStickId.Left, -0.5, 0).OutputX, 5);
        var (circular, square) = runtime.CompareBoundaries(AnalogStickId.Left, 1, 1);
        Assert.True(Math.Abs(circular.OutputX) <= 1);
        Assert.True(Math.Abs(square.OutputX) > Math.Abs(circular.OutputX));
    }

    [Fact]
    public void ProfileBoundRuntime_ResolvesBackendCalibrationAndPerGameMouseOptions()
    {
        var profile = new MappingProfile(
            "profile",
            "Profile",
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        var calibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                RadialDeadzone = 0,
                X = new AnalogAxisCalibration { Invert = true },
            },
        };
        profile.SetBackendCalibration("hidmaestro", calibration);
        profile.SetGameMouseStick("Game", new MouseStickOptions
        {
            Mode = MouseStickMode.Raw,
            TargetStick = AnalogStickId.Right,
            InvertX = true,
        });

        var runtime = new AnalogControlRuntime(profile, backendId: "hidmaestro");
        Assert.Same(calibration, runtime.Calibration);
        runtime.SetGameKey("Game");
        Assert.Equal(AnalogStickId.Right, runtime.MouseOptions.TargetStick);
        Assert.True(runtime.MouseOptions.InvertX);

        runtime.SetGameKey("Other");
        Assert.Equal(MouseStickMode.Processed, runtime.MouseOptions.Mode);
        // Backend calibration is selected by backend id, independent of the game key.
        Assert.Same(calibration, runtime.Calibration);
        var fallbackRuntime = new AnalogControlRuntime(profile, backendId: "unknown-backend");
        Assert.Same(profile.AnalogCalibration, fallbackRuntime.Calibration);
    }

    [Fact]
    public void StandaloneRuntime_UpdateConfigurationAndModifiers()
    {
        var runtime = new AnalogControlRuntime(ZeroDeadzoneCalibration());
        var updated = new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            TargetStick = AnalogStickId.Left,
            AdsSensitivity = 0.5,
            HipFireSensitivity = 2,
        };
        runtime.UpdateConfiguration(ZeroDeadzoneCalibration(), new AnalogArbitrationProfile(), updated);
        runtime.SetAdsActive(true);
        runtime.SetTemporarySensitivity(0.5);
        Assert.True(runtime.AdsActive);
        runtime.SetTemporarySensitivity(1.0, TimeSpan.FromSeconds(0.01));
        runtime.ProcessMouseMovement(100, 0, System.Diagnostics.Stopwatch.Frequency);
        Assert.True(runtime.LastFrame.TimestampTicks >= 0);
        runtime.ClearTemporarySensitivity();
        runtime.SetAdsActive(false);
        Assert.False(runtime.AdsActive);
    }

    [Fact]
    public void FrameUpdated_RaisedOutsideLockWithCalibratedFrame()
    {
        var runtime = new AnalogControlRuntime(ZeroDeadzoneCalibration());
        var frames = new List<AnalogOutputFrame>();
        runtime.FrameUpdated += (_, frame) =>
        {
            frames.Add(frame);
            // Reading runtime state inside the handler must not deadlock.
            Assert.NotNull(runtime.LastFrame);
        };

        runtime.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, 0, 1, true, 500);
        var updated = runtime.PublishCurrent(new ControllerOutputService(new FakeVirtualGamepad(0)), 500);
        var raised = Assert.Single(frames);
        Assert.Equal(updated.TimestampTicks, raised.TimestampTicks);
        Assert.Equal(short.MaxValue, raised.LeftSample.OutputRawY);
    }
}

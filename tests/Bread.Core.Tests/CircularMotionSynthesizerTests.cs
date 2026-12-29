namespace Bread.Core.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;

public class CircularMotionSynthesizerTests
{
    private static readonly long Base = Stopwatch.Frequency * 10L;

    private static long Ms(double milliseconds) =>
        (long)Math.Round(milliseconds * Stopwatch.Frequency / 1000.0);

    private static AnalogCircularMotionProfile Profile(
        bool enabled = true,
        StickCircularMotionSettings? left = null,
        StickCircularMotionSettings? right = null) =>
        new()
        {
            LeftStick = left ?? new StickCircularMotionSettings { Enabled = enabled },
            RightStick = right ?? new StickCircularMotionSettings { Enabled = enabled },
        };

    private static void AssertClose(double expected, double actual, double tolerance = 1e-5) =>
        Assert.InRange(actual, expected - tolerance, expected + tolerance);

    private static void Request(CircularMotionSynthesizer synth, AnalogStickId stick, double x, double y, long t) =>
        synth.SetRequested(stick, x, y, x != 0 || y != 0, t);

    [Fact]
    public void Disabled_EmitsRequestedImmediately()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(enabled: false));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        var emission = synth.Update(Base).Left;

        Assert.True(emission.Active);
        AssertClose(1, emission.X);
        AssertClose(0, emission.Y);
        Assert.False(synth.GetState(AnalogStickId.Left).Transitioning);
        Assert.False(synth.IsSynthesizing(AnalogStickId.Left));
    }

    [Fact]
    public void CenterToDirection_IsStraightRadialOver60Ms()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile());

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        var start = synth.Update(Base).Left;
        AssertClose(0, start.X);
        AssertClose(0, start.Y);
        Assert.False(start.Active);

        var quarter = synth.Update(Base + Ms(15)).Left;
        AssertClose(0.25, quarter.X);
        AssertClose(0, quarter.Y);
        Assert.True(synth.GetState(AnalogStickId.Left).Transitioning);

        var half = synth.Update(Base + Ms(30)).Left;
        AssertClose(0.5, half.X);
        AssertClose(0, half.Y);

        var almost = synth.Update(Base + Ms(59)).Left;
        Assert.InRange(almost.X, 0.95, 0.995);

        var done = synth.Update(Base + Ms(60)).Left;
        AssertClose(1, done.X);
        AssertClose(0, done.Y);
        Assert.True(done.Active);
        Assert.False(synth.GetState(AnalogStickId.Left).Transitioning);
    }

    [Fact]
    public void OppositeDirection_ShortestPathGoesClockwise()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile());

        Request(synth, AnalogStickId.Left, 0, 1, Base);
        synth.Update(Base + Ms(60));

        // Exactly opposite (up -> down) under ShortestPath sweeps clockwise through right.
        Request(synth, AnalogStickId.Left, 0, -1, Base + Ms(60));
        var quarter = synth.Update(Base + Ms(90)).Left;
        AssertClose(Math.Sqrt(0.5), quarter.X);
        AssertClose(Math.Sqrt(0.5), quarter.Y);

        var half = synth.Update(Base + Ms(120)).Left;
        AssertClose(1, half.X);
        AssertClose(0, half.Y);

        var done = synth.Update(Base + Ms(180)).Left;
        AssertClose(0, done.X);
        AssertClose(-1, done.Y);
    }

    [Fact]
    public void ExplicitDirections_FollowConfiguredArc()
    {
        var cwSynth = new CircularMotionSynthesizer();
        cwSynth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            Direction = CircularDirection.Clockwise,
        }));
        Request(cwSynth, AnalogStickId.Left, 1, 0, Base);
        cwSynth.Update(Base + Ms(60));
        Request(cwSynth, AnalogStickId.Left, 0, 1, Base + Ms(60));
        // Right -> up clockwise is a 270 degree sweep at 120 ms / 180 deg = 180 ms.
        var cwHalf = cwSynth.Update(Base + Ms(150)).Left;
        AssertClose(-Math.Sqrt(0.5), cwHalf.X);
        AssertClose(-Math.Sqrt(0.5), cwHalf.Y);
        var cwDone = cwSynth.Update(Base + Ms(240)).Left;
        AssertClose(0, cwDone.X);
        AssertClose(1, cwDone.Y);

        var ccwSynth = new CircularMotionSynthesizer();
        ccwSynth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            Direction = CircularDirection.CounterClockwise,
        }));
        Request(ccwSynth, AnalogStickId.Left, 1, 0, Base);
        ccwSynth.Update(Base + Ms(60));
        Request(ccwSynth, AnalogStickId.Left, 0, 1, Base + Ms(60));
        // Right -> up counterclockwise is a 90 degree sweep over 60 ms.
        var ccwHalf = ccwSynth.Update(Base + Ms(90)).Left;
        AssertClose(Math.Sqrt(0.5), ccwHalf.X);
        AssertClose(Math.Sqrt(0.5), ccwHalf.Y);
        var ccwDone = ccwSynth.Update(Base + Ms(120)).Left;
        AssertClose(0, ccwDone.X);
        AssertClose(1, ccwDone.Y);
    }

    [Fact]
    public void AngularSpeedMode_UsesDegreesPerSecond()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            DurationMode = CircularDurationMode.AngularSpeed,
            AngularSpeedDegreesPerSecond = 180,
        }));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(60));
        Request(synth, AnalogStickId.Left, 0, 1, Base + Ms(60));

        // 90 degrees at 180 deg/s takes 500 ms.
        var half = synth.Update(Base + Ms(310)).Left;
        AssertClose(Math.Sqrt(0.5), half.X);
        AssertClose(Math.Sqrt(0.5), half.Y);
        var done = synth.Update(Base + Ms(560)).Left;
        AssertClose(0, done.X);
        AssertClose(1, done.Y);
    }

    [Theory]
    [InlineData(CircularEasingKind.Linear, 0.25, 0.25)]
    [InlineData(CircularEasingKind.EaseIn, 0.25, 0.0625)]
    [InlineData(CircularEasingKind.EaseOut, 0.25, 0.4375)]
    [InlineData(CircularEasingKind.EaseInOut, 0.25, 0.125)]
    [InlineData(CircularEasingKind.EaseInOut, 0.75, 0.875)]
    public void Easing_MatchesExpectedCurves(CircularEasingKind kind, double t, double expected)
    {
        AssertClose(expected, CircularMotionMath.Ease(kind, t), 1e-6);
    }

    [Fact]
    public void CustomEasing_AccelerationAndDecelerationAreMonotonicAndBounded()
    {
        AssertClose(0, CircularMotionMath.Ease(CircularEasingKind.Custom, 0, 0.4, 0.4), 1e-9);
        AssertClose(1, CircularMotionMath.Ease(CircularEasingKind.Custom, 1, 0.4, 0.4), 1e-9);

        // More acceleration makes the start slower than linear.
        Assert.True(CircularMotionMath.Ease(CircularEasingKind.Custom, 0.25, 0.6, 0.1) < 0.25);
        // More deceleration makes the end slower than linear.
        Assert.True(CircularMotionMath.Ease(CircularEasingKind.Custom, 0.75, 0.1, 0.6) > 0.75);

        var previous = 0.0;
        for (var i = 0; i <= 100; i++)
        {
            var current = CircularMotionMath.Ease(CircularEasingKind.Custom, i / 100.0, 0.3, 0.4);
            Assert.InRange(current, 0.0, 1.0);
            Assert.True(current >= previous - 1e-9);
            previous = current;
        }
    }

    [Fact]
    public void EaseInTransition_StartsSlowerThanLinear()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            Easing = CircularEasingKind.EaseIn,
        }));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        var quarter = synth.Update(Base + Ms(15)).Left;
        AssertClose(0.0625, quarter.X);
        var done = synth.Update(Base + Ms(60)).Left;
        AssertClose(1, done.X);
    }

    [Fact]
    public void ReplacePolicy_SwitchesFromCurrentEmittedPosition()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile());

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(60));
        Request(synth, AnalogStickId.Left, 0, 1, Base + Ms(60));
        var interrupted = synth.Update(Base + Ms(80)).Left;
        var beforeX = interrupted.X;
        var beforeY = interrupted.Y;
        Assert.True(beforeX > 0.8);

        Request(synth, AnalogStickId.Left, 0, -1, Base + Ms(80));
        var immediately = synth.Update(Base + Ms(80)).Left;
        AssertClose(beforeX, immediately.X);
        AssertClose(beforeY, immediately.Y);

        // New arc starts at the current position and reaches the newest target.
        var done = synth.Update(Base + Ms(200)).Left;
        AssertClose(0, done.X);
        AssertClose(-1, done.Y);
    }

    [Fact]
    public void CancelPolicy_JumpsImmediately()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            InterruptionPolicy = CircularInterruptionPolicy.Cancel,
        }));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(60));
        Request(synth, AnalogStickId.Left, 0, 1, Base + Ms(60));
        synth.Update(Base + Ms(70));
        Request(synth, AnalogStickId.Left, 0, -1, Base + Ms(80));

        var state = synth.GetState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        AssertClose(0, state.EmittedX);
        AssertClose(-1, state.EmittedY);
    }

    [Fact]
    public void QueuePolicy_IsBoundedAndConvergesToLatestTarget()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            InterruptionPolicy = CircularInterruptionPolicy.Queue,
            QueueCapacity = 2,
        }));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(60));
        Request(synth, AnalogStickId.Left, 0, 1, Base + Ms(60));
        Request(synth, AnalogStickId.Left, 0, -1, Base + Ms(80));
        Request(synth, AnalogStickId.Left, -1, 0, Base + Ms(90));
        Request(synth, AnalogStickId.Left, 1, 0, Base + Ms(95));

        var mid = synth.GetState(AnalogStickId.Left);
        Assert.InRange(mid.QueuedTransitions, 1, 2);

        // Advance through every queued transition; the stick must end at the newest request.
        for (var t = 120; t <= 400; t += 5)
        {
            synth.Update(Base + Ms(t));
            Assert.InRange(synth.GetState(AnalogStickId.Left).QueuedTransitions, 0, 2);
        }

        var state = synth.GetState(AnalogStickId.Left);
        Assert.Equal(0, state.QueuedTransitions);
        Assert.False(state.Transitioning);
        AssertClose(1, state.EmittedX);
        AssertClose(0, state.EmittedY);
    }

    [Fact]
    public void ReleasingAllDirections_ReturnsToCenterOver60Ms()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile());

        Request(synth, AnalogStickId.Left, 0, 1, Base);
        synth.Update(Base + Ms(60));
        Request(synth, AnalogStickId.Left, 0, 0, Base + Ms(60));
        var half = synth.Update(Base + Ms(90)).Left;
        AssertClose(0, half.X);
        AssertClose(0.5, half.Y);
        var done = synth.Update(Base + Ms(120)).Left;
        AssertClose(0, done.X);
        AssertClose(0, done.Y);
        Assert.False(done.Active);
    }

    [Fact]
    public void FullRotation_RunsIndependentlyOfEnabledAndFinishesOneTurn()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(enabled: false));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base);
        synth.TriggerFullRotation(AnalogStickId.Left, FullRotationDirection.Clockwise, Base);
        Assert.True(synth.GetState(AnalogStickId.Left).Rotating);

        // Full turn defaults to 240 ms; clockwise from right passes through down at a
        // quarter turn and left at a half turn.
        var quarter = synth.Update(Base + Ms(60)).Left;
        AssertClose(0, quarter.X);
        AssertClose(-1, quarter.Y);
        var half = synth.Update(Base + Ms(120)).Left;
        AssertClose(-1, half.X);
        AssertClose(0, half.Y);
        Assert.True(synth.GetState(AnalogStickId.Left).Rotating);

        var done = synth.Update(Base + Ms(240)).Left;
        AssertClose(1, done.X);
        AssertClose(0, done.Y);
        Assert.False(synth.GetState(AnalogStickId.Left).Rotating);
    }

    [Fact]
    public void FullRotation_FromCenterReturnsToCenterWhenDisabled()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(enabled: false));

        synth.TriggerFullRotation(AnalogStickId.Right, FullRotationDirection.CounterClockwise, Base);
        var quarter = synth.Update(Base + Ms(60)).Right;
        // Counterclockwise from angle 0 goes up at 90 degrees.
        AssertClose(0, quarter.X);
        AssertClose(1, quarter.Y);

        var done = synth.Update(Base + Ms(240)).Right;
        AssertClose(0, done.X);
        AssertClose(0, done.Y);
        Assert.False(done.Active);
        Assert.False(synth.GetState(AnalogStickId.Right).Rotating);
    }

    [Fact]
    public void FullRotation_WhenEnabledReturnsToCenterThroughRadialTransition()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(enabled: true));

        synth.TriggerFullRotation(AnalogStickId.Left, FullRotationDirection.Clockwise, Base);
        var completedTurn = synth.Update(Base + Ms(240)).Left;
        Assert.False(synth.GetState(AnalogStickId.Left).Rotating);
        Assert.True(synth.GetState(AnalogStickId.Left).Transitioning);
        AssertClose(1, completedTurn.X);
        AssertClose(0, completedTurn.Y);

        var centered = synth.Update(Base + Ms(300)).Left;
        AssertClose(0, centered.X);
        AssertClose(0, centered.Y);
        Assert.False(centered.Active);
    }

    [Fact]
    public void FullRotation_NewDirectionCancelsRotationFromCurrentPosition()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile());

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(60));
        synth.TriggerFullRotation(AnalogStickId.Left, FullRotationDirection.Clockwise, Base + Ms(60));
        var during = synth.Update(Base + Ms(120)).Left;
        AssertClose(0, during.X);
        AssertClose(-1, during.Y);
        Assert.True(synth.GetState(AnalogStickId.Left).Rotating);

        Request(synth, AnalogStickId.Left, 0, 1, Base + Ms(120));
        var state = synth.GetState(AnalogStickId.Left);
        Assert.False(state.Rotating);
        Assert.True(state.Transitioning);

        // Down -> up exactly opposite follows shortest path clockwise through left.
        var half = synth.Update(Base + Ms(180)).Left;
        AssertClose(-1, half.X);
        AssertClose(0, half.Y);
        var done = synth.Update(Base + Ms(240)).Left;
        AssertClose(0, done.X);
        AssertClose(1, done.Y);
    }

    [Fact]
    public void EnableKey_HeldGatesSynthesis()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            EnableKey = InputKey.LeftAlt,
            EnableKeyMode = CircularEnableMode.Held,
        }));

        Assert.False(synth.GetState(AnalogStickId.Left).GateOpen);
        Assert.False(synth.IsEffectiveEnabled(AnalogStickId.Left));

        synth.SetKeyState(InputKey.LeftAlt, isDown: true, Base);
        Assert.True(synth.IsEffectiveEnabled(AnalogStickId.Left));

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        var half = synth.Update(Base + Ms(30)).Left;
        AssertClose(0.5, half.X);

        // Releasing the enable key closes the gate and emits the requested target at once.
        synth.SetKeyState(InputKey.LeftAlt, isDown: false, Base + Ms(30));
        var state = synth.GetState(AnalogStickId.Left);
        Assert.False(state.GateOpen);
        Assert.False(state.Transitioning);
        AssertClose(1, state.EmittedX);
    }

    [Fact]
    public void EnableKey_ToggleModeTogglesOncePerPressAndIgnoresRepeats()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            EnableKey = InputKey.RightAlt,
            EnableKeyMode = CircularEnableMode.Toggle,
        }));

        Assert.False(synth.GetState(AnalogStickId.Left).GateOpen);
        synth.SetKeyState(InputKey.RightAlt, isDown: true, Base);
        Assert.True(synth.GetState(AnalogStickId.Left).GateOpen);

        // A repeated down transition while still held does not toggle closed.
        synth.SetKeyState(InputKey.RightAlt, isDown: true, Base + Ms(1));
        Assert.True(synth.GetState(AnalogStickId.Left).GateOpen);

        // Key up keeps the toggle open.
        synth.SetKeyState(InputKey.RightAlt, isDown: false, Base + Ms(2));
        Assert.True(synth.GetState(AnalogStickId.Left).GateOpen);

        synth.SetKeyState(InputKey.RightAlt, isDown: true, Base + Ms(3));
        Assert.False(synth.GetState(AnalogStickId.Left).GateOpen);
    }

    [Fact]
    public void Diagnostics_AreOptInAndRecordRequestedAndEmittedPositions()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile());

        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(30));
        Assert.Empty(synth.Diagnostics);

        synth.DiagnosticsEnabled = true;
        var t = Base + Ms(45);
        synth.Update(t);
        Assert.NotEmpty(synth.Diagnostics);
        var entry = synth.Diagnostics.Last(e => e.Stick == AnalogStickId.Left);
        AssertClose(1, entry.RequestedX);
        AssertClose(0, entry.RequestedY);
        Assert.InRange(entry.EmittedX, 0.7, 0.8);
        AssertClose(0, entry.EmittedY);

        synth.ClearDiagnostics();
        Assert.Empty(synth.Diagnostics);

        synth.DiagnosticsEnabled = false;
        synth.Update(Base + Ms(60));
        Assert.Empty(synth.Diagnostics);
    }

    [Fact]
    public void CancelAndCenter_ClearsMotionAndReturnsNeutralState()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(left: new StickCircularMotionSettings
        {
            Enabled = true,
            EnableKey = InputKey.LeftAlt,
            EnableKeyMode = CircularEnableMode.Held,
        }));
        synth.SetKeyState(InputKey.LeftAlt, isDown: true, Base);
        Request(synth, AnalogStickId.Left, 1, 0, Base);
        synth.Update(Base + Ms(30));

        synth.CancelAndCenter(Base + Ms(30));
        var state = synth.GetState(AnalogStickId.Left);
        Assert.False(state.Transitioning);
        Assert.False(state.Rotating);
        Assert.False(state.GateOpen);
        AssertClose(0, state.RequestedX);
        AssertClose(0, state.EmittedX);
        AssertClose(0, state.EmittedY);

        var after = synth.Update(Base + Ms(100)).Left;
        Assert.False(after.Active);
        AssertClose(0, after.X);
        AssertClose(0, after.Y);
    }

    [Fact]
    public void NonFiniteAndOversizedTargets_AreBounded()
    {
        var synth = new CircularMotionSynthesizer();
        synth.Configure(Profile(enabled: false));

        Request(synth, AnalogStickId.Left, double.NaN, double.PositiveInfinity, Base);
        var neutral = synth.Update(Base).Left;
        Assert.False(neutral.Active);

        Request(synth, AnalogStickId.Left, 25, 0, Base + Ms(1));
        var bounded = synth.Update(Base + Ms(1)).Left;
        AssertClose(1, bounded.X);
        AssertClose(0, bounded.Y);
    }

    [Fact]
    public void Deterministic_SameInputsAndTimestampsProduceSameOutput()
    {
        static AnalogCircularMotionProfile MakeProfile() => new()
        {
            LeftStick = new StickCircularMotionSettings
            {
                Enabled = true,
                Direction = CircularDirection.ShortestPath,
                Easing = CircularEasingKind.EaseInOut,
                InterruptionPolicy = CircularInterruptionPolicy.Queue,
                QueueCapacity = 3,
                EnableKey = InputKey.LeftAlt,
                EnableKeyMode = CircularEnableMode.Toggle,
            },
            RightStick = new StickCircularMotionSettings
            {
                Enabled = true,
                Direction = CircularDirection.CounterClockwise,
            },
        };

        var a = new CircularMotionSynthesizer { DiagnosticsEnabled = true };
        var b = new CircularMotionSynthesizer { DiagnosticsEnabled = true };
        a.Configure(MakeProfile(), Base);
        b.Configure(MakeProfile(), Base);

        void Step(Action<CircularMotionSynthesizer> action)
        {
            action(a);
            action(b);
        }

        Step(s => s.SetKeyState(InputKey.LeftAlt, true, Base));
        Step(s => s.SetRequested(AnalogStickId.Left, 1, 0, true, Base));
        Step(s => s.SetRequested(AnalogStickId.Right, 0, 1, true, Base));
        for (var i = 1; i <= 80; i++)
        {
            var t = Base + Ms(i * 5);
            if (i == 5)
            {
                Step(s => s.SetRequested(AnalogStickId.Left, 0, 1, true, t));
            }

            if (i == 9)
            {
                Step(s => s.SetRequested(AnalogStickId.Left, -1, 0, true, t));
            }

            if (i == 12)
            {
                Step(s => s.TriggerFullRotation(AnalogStickId.Right, FullRotationDirection.Clockwise, t));
            }

            if (i == 30)
            {
                Step(s => s.SetRequested(AnalogStickId.Left, 0, 0, false, t));
            }

            var ea = a.Update(t);
            var eb = b.Update(t);
            Assert.Equal(ea.Left, eb.Left);
            Assert.Equal(ea.Right, eb.Right);
            Assert.Equal(a.GetState(AnalogStickId.Left), b.GetState(AnalogStickId.Left));
            Assert.Equal(a.GetState(AnalogStickId.Right), b.GetState(AnalogStickId.Right));
        }

        Assert.Equal(a.Diagnostics, b.Diagnostics);
    }

    [Fact]
    public void SettingsValidation_AcceptsDefaultsAndRejectsInvalidRanges()
    {
        var defaults = new AnalogCircularMotionProfile();
        Assert.Empty(defaults.Validate());
        Assert.True(defaults.IsDefault);
        Assert.True(new StickCircularMotionSettings { Enabled = true, EnableKey = InputKey.LeftAlt }.Validate("Left").Count == 0);

        var invalid = new StickCircularMotionSettings
        {
            HalfTurnDurationMs = 0,
            AngularSpeedDegreesPerSecond = -1,
            QueueCapacity = 0,
            CustomAcceleration = 2,
            CustomDeceleration = -1,
        };
        var errors = invalid.Validate("Left stick");
        Assert.True(errors.Count >= 5);
        Assert.Contains(errors, e => e.Contains("half-turn duration", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("angular speed", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("queue capacity", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("custom acceleration", StringComparison.OrdinalIgnoreCase));
    }
}




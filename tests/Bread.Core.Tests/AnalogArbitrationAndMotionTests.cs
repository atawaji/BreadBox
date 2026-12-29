namespace Bread.Core.Tests;

using System.Diagnostics;
using Bread.Core.Analog;

public class AnalogArbitrationAndMotionTests
{
    private static double Seconds(double seconds) => seconds * Stopwatch.Frequency;

    [Fact]
    public void Arbiter_Priority_PicksHighestPriorityAndClampsValues()
    {
        var arbiter = new AnalogSourceArbiter();
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Mouse, 5, -5, true, 1);
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Keyboard, 0.25, -0.5, true, 2);

        var result = arbiter.Resolve(AnalogStickId.Left);

        Assert.True(result.Active);
        Assert.Equal(AnalogSourceKind.Keyboard, result.Owner);
        Assert.Equal(0.25, result.X, 6);
        Assert.Equal(-0.5, result.Y, 6);
        Assert.Equal(AnalogArbitrationMode.Priority, result.Mode);
        Assert.Equal(new[] { AnalogSourceKind.Keyboard }, result.ActiveSources);

        arbiter.Release(AnalogStickId.Left, AnalogSourceKind.Keyboard);
        var mouse = arbiter.Resolve(AnalogStickId.Left);
        Assert.Equal(AnalogSourceKind.Mouse, mouse.Owner);
        Assert.Equal(1.0, mouse.X, 6);
        Assert.Equal(-1.0, mouse.Y, 6);
    }

    [Fact]
    public void Arbiter_Priority_TieBreaksByEnumOrder()
    {
        var settings = new StickArbitrationSettings
        {
            Priorities = new Dictionary<AnalogSourceKind, int>
            {
                [AnalogSourceKind.Mouse] = 50,
                [AnalogSourceKind.External] = 50,
                [AnalogSourceKind.Keyboard] = 50,
                [AnalogSourceKind.Trajectory] = 50,
            },
        };
        var arbiter = new AnalogSourceArbiter(new AnalogArbitrationProfile { LeftStick = settings });
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.External, 1, 0, true, 1);
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Mouse, 1, 0, true, 1);
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, 1);

        Assert.Equal(AnalogSourceKind.Keyboard, arbiter.Resolve(AnalogStickId.Left).Owner);
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Trajectory, 1, 0, true, 1);
        Assert.Equal(AnalogSourceKind.Trajectory, arbiter.Resolve(AnalogStickId.Left).Owner);
    }

    [Fact]
    public void Arbiter_Blend_WeightedAverageAndZeroWeights()
    {
        var settings = new StickArbitrationSettings
        {
            Mode = AnalogArbitrationMode.Blend,
            BlendWeights = new Dictionary<AnalogSourceKind, double>
            {
                [AnalogSourceKind.Keyboard] = 3,
                [AnalogSourceKind.Mouse] = 1,
            },
        };
        var arbiter = new AnalogSourceArbiter(new AnalogArbitrationProfile { LeftStick = settings });
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Keyboard, 1, 0, true, 1);
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Mouse, -1, 0.5, true, 2);

        var result = arbiter.Resolve(AnalogStickId.Left);
        Assert.True(result.Active);
        Assert.Equal(0.5, result.X, 6);
        Assert.Equal(0.125, result.Y, 6);
        Assert.Equal(AnalogSourceKind.Keyboard, result.Owner);

        settings = new StickArbitrationSettings
        {
            Mode = AnalogArbitrationMode.Blend,
            BlendWeights = new Dictionary<AnalogSourceKind, double>
            {
                [AnalogSourceKind.Keyboard] = 0,
                [AnalogSourceKind.Mouse] = 0,
            },
        };
        arbiter.Profile = new AnalogArbitrationProfile { LeftStick = settings };
        var zero = arbiter.Resolve(AnalogStickId.Left);
        Assert.False(zero.Active);
        Assert.Equal(0, zero.X);
    }

    [Fact]
    public void Arbiter_Exclusive_HoldsOwnerUntilReleased()
    {
        var settings = new StickArbitrationSettings { Mode = AnalogArbitrationMode.Exclusive };
        var arbiter = new AnalogSourceArbiter(new AnalogArbitrationProfile { LeftStick = settings });
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Mouse, 1, 0, true, 1);
        Assert.Equal(AnalogSourceKind.Mouse, arbiter.Resolve(AnalogStickId.Left).Owner);

        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Trajectory, -1, 0, true, 2);
        var held = arbiter.Resolve(AnalogStickId.Left);
        Assert.Equal(AnalogSourceKind.Mouse, held.Owner);
        Assert.Equal(1, held.X, 6);
        Assert.Equal(new[] { AnalogSourceKind.Mouse }, held.ActiveSources);

        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Mouse, 0, 0, false, 3);
        var next = arbiter.Resolve(AnalogStickId.Left);
        Assert.Equal(AnalogSourceKind.Trajectory, next.Owner);
        Assert.Equal(-1, next.X, 6);

        arbiter.Release(AnalogStickId.Left, AnalogSourceKind.Trajectory);
        arbiter.Profile = new AnalogArbitrationProfile
        {
            LeftStick = new StickArbitrationSettings { Mode = AnalogArbitrationMode.Priority },
        };
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.External, 0.25, 0.25, true, 4);
        Assert.Equal(AnalogSourceKind.External, arbiter.Resolve(AnalogStickId.Left).Owner);
    }

    [Fact]
    public void Arbiter_NonFiniteValuesBecomeZeroAndSticksAreIndependent()
    {
        var arbiter = new AnalogSourceArbiter();
        arbiter.Submit(AnalogStickId.Left, AnalogSourceKind.Keyboard, double.NaN, double.PositiveInfinity, true, 1);
        var left = arbiter.Resolve(AnalogStickId.Left);
        Assert.True(left.Active);
        Assert.Equal(0, left.X);
        Assert.Equal(0, left.Y);

        Assert.False(arbiter.Resolve(AnalogStickId.Right).Active);
        arbiter.Submit(AnalogStickId.Right, AnalogSourceKind.Mouse, 0, 1, true, 1);
        Assert.True(arbiter.Resolve(AnalogStickId.Right).Active);
        Assert.Equal(0, arbiter.Resolve(AnalogStickId.Left).X);
    }

    [Fact]
    public void Engine_InterpolatesTargetThenHoldsOrReleases()
    {
        var engine = new AnalogMotionEngine();
        var start = (long)Seconds(1);
        var hold = engine.Execute(
            new SetTargetPositionCommand(AnalogStickId.Left, 1, -1, DurationSeconds: 1.0, HoldAtEnd: true),
            start);

        Assert.True(hold.LeftStick.Active);
        Assert.Equal(0, hold.LeftStick.X, 6);
        Assert.Equal(0, hold.LeftStick.Y, 6);

        var half = engine.Update(start + (long)Seconds(0.5));
        Assert.Equal(0.5, half.LeftStick.X, 4);
        Assert.Equal(-0.5, half.LeftStick.Y, 4);

        var done = engine.Update(start + (long)Seconds(1.0));
        Assert.Equal(1, done.LeftStick.X, 5);
        Assert.Equal(-1, done.LeftStick.Y, 5);

        var released = engine.Execute(
            new SetTargetPositionCommand(AnalogStickId.Left, -1, 1, DurationSeconds: 0, HoldAtEnd: false),
            start + (long)Seconds(1.0));
        Assert.Equal(-1, released.LeftStick.X, 5);
        Assert.False(engine.Update(start + (long)Seconds(2.0)).LeftStick.Active);
    }

    [Fact]
    public void Engine_AngularTransitionTracesQuarterCircle()
    {
        var engine = new AnalogMotionEngine();
        var start = (long)Seconds(1);
        engine.Execute(
            new AngularTransitionCommand(AnalogStickId.Right, 0, 90, 0.8, 1.0),
            start);

        var midpoint = engine.Update(start + (long)Seconds(0.5));
        var expected = Math.Sqrt(0.5) * 0.8;
        Assert.Equal(expected, midpoint.RightStick.X, 3);
        Assert.Equal(expected, midpoint.RightStick.Y, 3);

        var end = engine.Update(start + (long)Seconds(1.0));
        Assert.Equal(0, end.RightStick.X, 3);
        Assert.Equal(0.8, end.RightStick.Y, 3);
        end = engine.Update(start + (long)Seconds(1.5));
        Assert.False(end.RightStick.Active);
    }

    [Fact]
    public void Engine_TrajectoryLoopsAndCancelReleases()
    {
        var engine = new AnalogMotionEngine();
        var start = (long)Seconds(2);
        var trajectory = new PlayTrajectoryCommand(
            AnalogStickId.Left,
            new[]
            {
                new AnalogTrajectoryPoint(0, 0, 0),
                new AnalogTrajectoryPoint(0.5, 1, 0),
                new AnalogTrajectoryPoint(1.0, 0, 0),
            },
            Loop: true);

        engine.Execute(trajectory, start);
        Assert.Equal(0.5, engine.Update(start + (long)Seconds(0.25)).LeftStick.X, 4);
        Assert.Equal(1, engine.Update(start + (long)Seconds(0.5)).LeftStick.X, 4);
        Assert.Equal(0.5, engine.Update(start + (long)Seconds(1.25)).LeftStick.X, 4);
        Assert.True(engine.HasActiveMotion);

        engine.Execute(new CancelAnalogSourceCommand(AnalogStickId.Left, AnalogSourceKind.Trajectory), start + (long)Seconds(1.25));
        Assert.False(engine.GetOutput(AnalogStickId.Left).Active);
        Assert.False(engine.HasActiveMotion);
    }

    [Fact]
    public void Engine_RejectsNonMonotonicUpdateAndInvalidTrajectory()
    {
        var engine = new AnalogMotionEngine();
        engine.Update(100);
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.Update(99));
        Assert.Throws<ArgumentException>(() => engine.Execute(
            new PlayTrajectoryCommand(AnalogStickId.Left, new[] { new AnalogTrajectoryPoint(0, 0, 0) }),
            100));
        Assert.Throws<ArgumentException>(() => engine.Execute(
            new PlayTrajectoryCommand(
                AnalogStickId.Left,
                new[]
                {
                    new AnalogTrajectoryPoint(1, 0, 0),
                    new AnalogTrajectoryPoint(0.5, 1, 1),
                }),
            100));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.Execute(
            new AngularTransitionCommand(AnalogStickId.Left, 0, 360, 1, -1),
            100));
    }

    [Fact]
    public void Engine_SubmissionsClampForwardAndTrajectoryPreemptsKeyboard()
    {
        var engine = new AnalogMotionEngine();
        var start = (long)Seconds(5);
        engine.Execute(
            new SetTargetPositionCommand(AnalogStickId.Left, 1, 0, DurationSeconds: 0, HoldAtEnd: true),
            start);
        engine.SubmitSource(AnalogStickId.Left, AnalogSourceKind.Keyboard, -1, 0, true, start - (long)Seconds(1));

        var snapshot = engine.Update(start);
        Assert.Equal(AnalogSourceKind.Trajectory, snapshot.LeftStick.Owner);
        Assert.Equal(1, snapshot.LeftStick.X, 5);

        engine.Execute(new CancelAnalogSourceCommand(AnalogStickId.Left, AnalogSourceKind.Trajectory), start);
        snapshot = engine.Update(start);
        Assert.Equal(AnalogSourceKind.Keyboard, snapshot.LeftStick.Owner);
        Assert.Equal(-1, snapshot.LeftStick.X, 5);
        Assert.Equal(start, engine.Arbiter.GetSourceValue(AnalogStickId.Left, AnalogSourceKind.Keyboard)!.Value.TimestampTicks);
    }

    [Fact]
    public async Task Engine_ConcurrentUpdatesAndSubmissionsStayBounded()
    {
        var engine = new AnalogMotionEngine();
        engine.Execute(
            new SetTargetPositionCommand(AnalogStickId.Left, 3, -3, DurationSeconds: 0, HoldAtEnd: true),
            (long)Seconds(10));
        var errors = 0;

        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                try
                {
                    var snapshot = engine.Update((long)Seconds(10) + i);
                    if (snapshot.LeftStick.X < -1 || snapshot.LeftStick.X > 1
                        || snapshot.LeftStick.Y < -1 || snapshot.LeftStick.Y > 1)
                    {
                        Interlocked.Increment(ref errors);
                    }

                    engine.SubmitSource(
                        AnalogStickId.Right,
                        AnalogSourceKind.Mouse,
                        worker * 0.5,
                        -worker,
                        i % 2 == 0,
                        (long)Seconds(10) + i);
                }
                catch (ArgumentOutOfRangeException)
                {
                    // Concurrent workers can observe an older monotonic clock in the same tick.
                }
            }
        }));
        await Task.WhenAll(tasks);

        Assert.Equal(0, errors);
        var final = engine.Update((long)Seconds(20));
        Assert.InRange(final.LeftStick.X, -1.0, 1.0);
        Assert.Equal(1, final.LeftStick.X, 5);
        Assert.InRange(final.RightStick.X, -1.0, 1.0);
        Assert.InRange(final.RightStick.Y, -1.0, 1.0);
    }
}

namespace Bread.Aim.Class;

/// <summary>
///     Shared timing helpers for the aim and trigger pipelines. Small Gaussian jitter helpers so fixed
///     inter-frame delays do not look perfectly periodic.
/// </summary>
public static class HumanTiming
{
    private static readonly ThreadLocal<Random> Rng = new(() => new Random(Guid.NewGuid().GetHashCode()));

    private static double NextGaussian()
    {
        var r = Rng.Value!;
        double u1 = 1.0 - r.NextDouble();
        double u2 = 1.0 - r.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    /// <summary>Gaussian timing jitter (mean 0, sd ~4 ms), clamped to 0..15 ms.</summary>
    public static int JitterMs()
    {
        int jitter = (int)Math.Round(NextGaussian() * 4.0);
        return Math.Clamp(jitter, 0, 15);
    }

    /// <summary>Log-normal trigger reaction delay (mean ~220 ms, sd ~50 ms, clamped 60-600 ms).</summary>
    public static TimeSpan ReactionDelay()
    {
        double ms = Math.Clamp(220.0 + NextGaussian() * 50.0, 60.0, 600.0);
        return TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>Random factor around 1.0 (sd ~0.1) for network polling intervals.</summary>
    public static double NetworkFactor()
        => Math.Clamp(1.0 + NextGaussian() * 0.1, 0.5, 2.0);

    /// <summary>Await a jittered delay: <paramref name="baseMs"/> plus Gaussian noise. Cancellation-safe.</summary>
    public static Task DelayJitteredAsync(int baseMs, CancellationToken ct = default)
    {
        int jittered = Math.Max(0, baseMs + JitterMs());
        return Task.Delay(jittered, ct);
    }

    /// <summary>Await a jittered delay: <paramref name="baseDelay"/> plus Gaussian noise. Cancellation-safe.</summary>
    public static Task DelayJitteredAsync(TimeSpan baseDelay, CancellationToken ct = default)
        => DelayJitteredAsync((int)baseDelay.TotalMilliseconds, ct);
}

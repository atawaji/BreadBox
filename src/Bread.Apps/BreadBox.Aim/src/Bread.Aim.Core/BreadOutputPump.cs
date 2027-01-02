using System.Diagnostics;

namespace Bread.Aim.Core;

/// <summary>
///     Single sender loop for the Bread bridge. Every tick it composes the complete current controller state
///     and sends it as one <c>state.set</c> frame (the host applies frames whole and the lease is renewed
///     only by accepted frames). One loop means writes never overlap and the wire order is deterministic.
/// </summary>
public sealed class BreadOutputPump : IAsyncDisposable
{
    public const int MinRateHz = 10;
    public const int MaxRateHz = 240;
    public const int DefaultRateHz = 120;

    private readonly IBreadBridge _bridge;
    private readonly Func<TimeSpan, IReadOnlyDictionary<string, double>> _compose;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private long _framesSent;
    private long _framesSkipped;
    private long _sendFailures;
    private int _disposed;

    public BreadOutputPump(IBreadBridge bridge, Func<TimeSpan, IReadOnlyDictionary<string, double>> compose,
        int rateHz = DefaultRateHz)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        _compose = compose ?? throw new ArgumentNullException(nameof(compose));
        RateHz = Math.Clamp(rateHz, MinRateHz, MaxRateHz);
    }

    public int RateHz { get; }
    public long FramesSent => Interlocked.Read(ref _framesSent);
    public long FramesSkipped => Interlocked.Read(ref _framesSkipped);
    public long SendFailures => Interlocked.Read(ref _sendFailures);
    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Starts the loop (idempotent). It keeps ticking while disconnected and only sends when approved.</summary>
    public void Start()
    {
        if (_loop != null) return;
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(1.0 / RateHz);
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (!_bridge.Snapshot.IsApproved)
                {
                    Interlocked.Increment(ref _framesSkipped);
                    continue;
                }

                IReadOnlyDictionary<string, double> frame;
                try { frame = _compose(_clock.Elapsed); }
                catch { Interlocked.Increment(ref _sendFailures); continue; }

                var sent = await _bridge.SendStateAsync(frame, ct).ConfigureAwait(false);
                if (sent) Interlocked.Increment(ref _framesSent);
                else Interlocked.Increment(ref _sendFailures);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
    }

    public async Task StopAsync(bool release = true)
    {
        _cts.Cancel();
        if (_loop != null)
        {
            try { await _loop.ConfigureAwait(false); } catch { /* ignored */ }
        }
        if (release) await _bridge.ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}

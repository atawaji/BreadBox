using System.Collections.Concurrent;
using Bread.Aim.Core;
using Xunit;

namespace Bread.Aim.Core.Tests;

public class BreadOutputPumpTests
{
    private sealed class FakeBridge : IBreadBridge
    {
        public BridgeSnapshot Snapshot { get; private set; } = new();
        public event Action<BridgeSnapshot>? Changed;
        public bool AutoReconnect { get; set; }
        public ConcurrentQueue<IReadOnlyDictionary<string, double>> Sent { get; } = new();
        public int ReleaseCount;
        public int ConcurrentSends;
        public int MaxConcurrentSends;

        public void Set(BridgeSnapshot snapshot)
        {
            Snapshot = snapshot;
            Changed?.Invoke(snapshot);
        }

        public async Task<bool> SendStateAsync(IReadOnlyDictionary<string, double> controls, CancellationToken ct = default)
        {
            var now = Interlocked.Increment(ref ConcurrentSends);
            MaxConcurrentSends = Math.Max(MaxConcurrentSends, now);
            try
            {
                Sent.Enqueue(new Dictionary<string, double>(controls));
                await Task.Delay(1, ct);
                return Snapshot.IsApproved;
            }
            finally
            {
                Interlocked.Decrement(ref ConcurrentSends);
            }
        }

        public Task ReleaseAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref ReleaseCount);
            return Task.CompletedTask;
        }

        public Task ConnectAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static readonly Dictionary<string, double> Frame = new()
    {
        ["Pad.RightStickX"] = 0.5,
        ["Pad.RightStickY"] = -0.25,
    };

    [Fact]
    public async Task Sends_frames_at_configured_rate_when_approved()
    {
        var bridge = new FakeBridge();
        bridge.Set(new BridgeSnapshot { State = BridgeState.Approved });
        await using var pump = new BreadOutputPump(bridge, _ => Frame, rateHz: 200);
        pump.Start();
        await Task.Delay(250);
        await pump.StopAsync(release: false);

        Assert.True(pump.FramesSent >= 4, $"sent {pump.FramesSent}");
        Assert.All(bridge.Sent, f => Assert.Equal(0.5, f["Pad.RightStickX"]));
        Assert.Equal(1, bridge.MaxConcurrentSends);
    }

    [Fact]
    public async Task Sends_nothing_while_not_approved()
    {
        var bridge = new FakeBridge();
        await using var pump = new BreadOutputPump(bridge, _ => Frame, rateHz: 200);
        pump.Start();
        await Task.Delay(80);
        await pump.StopAsync(release: true);

        Assert.Equal(0, pump.FramesSent);
        Assert.True(pump.FramesSkipped > 0);
        Assert.Empty(bridge.Sent);
        Assert.Equal(1, bridge.ReleaseCount);
    }

    [Fact]
    public async Task Pauses_sending_after_disconnect()
    {
        var bridge = new FakeBridge();
        bridge.Set(new BridgeSnapshot { State = BridgeState.Approved });
        await using var pump = new BreadOutputPump(bridge, _ => Frame, rateHz: 200);
        pump.Start();
        await Task.Delay(60);
        bridge.Set(new BridgeSnapshot { State = BridgeState.Reconnecting });
        var before = bridge.Sent.Count;
        await Task.Delay(80);
        await pump.StopAsync(release: false);

        Assert.Equal(before, bridge.Sent.Count);
    }

    [Theory]
    [InlineData(1, BreadOutputPump.MinRateHz)]
    [InlineData(1000, BreadOutputPump.MaxRateHz)]
    [InlineData(120, 120)]
    public void Rate_is_clamped_below_host_rate_limit(int requested, int expected)
    {
        var bridge = new FakeBridge();
        var pump = new BreadOutputPump(bridge, _ => Frame, requested);
        Assert.Equal(expected, pump.RateHz);
    }

    [Fact]
    public async Task Start_is_idempotent_and_compose_failures_do_not_stop_the_loop()
    {
        var bridge = new FakeBridge();
        bridge.Set(new BridgeSnapshot { State = BridgeState.Approved });
        var calls = 0;
        await using var pump = new BreadOutputPump(bridge, _ =>
        {
            if (Interlocked.Increment(ref calls) % 2 == 0) throw new InvalidOperationException("boom");
            return Frame;
        }, rateHz: 200);
        pump.Start();
        pump.Start();
        await Task.Delay(120);
        await pump.StopAsync(release: false);

        Assert.True(pump.SendFailures > 0);
        Assert.True(pump.FramesSent > 0);
    }
}

public class BreadBridgeDefaultsTests
{
    [Fact]
    public void Default_identity_requests_full_pad_and_state_read()
    {
        Assert.Equal("breadbox.aim", BreadBridgeDefaults.ClientId);
        Assert.Equal("BreadBox Aim", BreadBridgeDefaults.ClientName);
        Assert.Contains("pad.full", BreadBridgeDefaults.Capabilities);
        Assert.Contains("state.read", BreadBridgeDefaults.Capabilities);
    }

    [Fact]
    public void Client_id_matches_protocol_rules()
    {
        Assert.Matches("^[a-z0-9][a-z0-9._-]{1,47}$", BreadBridgeDefaults.ClientId);
    }
}

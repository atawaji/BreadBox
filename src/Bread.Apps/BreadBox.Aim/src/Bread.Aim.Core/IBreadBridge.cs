namespace Bread.Aim.Core;

/// <summary>Connection state of the Bread integration bridge, mirroring the client library states.</summary>
public enum BridgeState
{
    Disconnected,
    Connecting,
    PendingApproval,
    Approved,
    Denied,
    Revoked,
    Reconnecting,
    Failed,
}

/// <summary>Immutable snapshot of the bridge connection, safe to read and marshal across threads.</summary>
public sealed record BridgeSnapshot
{
    public BridgeState State { get; init; } = BridgeState.Disconnected;
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public bool BridgeEnabled { get; init; }
    public bool EmulationRunning { get; init; }
    public bool TranslationPaused { get; init; }
    public int? SelectedSlot { get; init; }
    public int SlotCount { get; init; }
    public bool TargetProcessGateOpen { get; init; }
    public IReadOnlyList<string> GrantedCapabilities { get; init; } = Array.Empty<string>();

    /// <summary>The host approved us and state frames may be sent.</summary>
    public bool IsApproved => State == BridgeState.Approved;

    /// <summary>
    ///     True when contributing controls actually reaches a running virtual controller. The host still
    ///     owns the final word (selected slot, target-process gate); this is a UI-facing hint only.
    /// </summary>
    public bool IsContributing => IsApproved && EmulationRunning;
}

/// <summary>Client-side abstraction over the Bread integration bridge (named pipe).</summary>
public interface IBreadBridge : IAsyncDisposable
{
    BridgeSnapshot Snapshot { get; }

    /// <summary>Raised on the thread that observed the change; subscribers marshal to their own thread.</summary>
    event Action<BridgeSnapshot>? Changed;

    /// <summary>Retry the connection after an unexpected loss (terminal states need a manual connect).</summary>
    bool AutoReconnect { get; set; }

    /// <summary>Connect and wait for the handshake (may wait while the user approves in Bread).</summary>
    Task ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Close the connection deliberately (sends state.release when approved).</summary>
    Task DisconnectAsync();

    /// <summary>Send one full state frame. Returns false when not approved or the write failed.</summary>
    Task<bool> SendStateAsync(IReadOnlyDictionary<string, double> controls, CancellationToken cancellationToken = default);

    /// <summary>Best-effort state.release; no-op when not approved.</summary>
    Task ReleaseAsync(CancellationToken cancellationToken = default);

    /// <summary>Round-trip state.get to refresh the bridge snapshot (needs state.read).</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);
}

namespace Bread.Application.Integrations;

using Bread.Integrations.Protocol;

/// <summary>
/// Result of asking the host to apply one client's contributed control state.
/// Failures name a protocol error code so the bridge can answer the client verbatim.
/// </summary>
/// <param name="Applied">True only when every control in the frame was applied.</param>
/// <param name="ErrorCode">One of <see cref="ErrorCodes"/> when <paramref name="Applied"/> is false.</param>
/// <param name="Message">Human-readable reason when <paramref name="Applied"/> is false.</param>
/// <param name="RejectedControls">Control ids the host refused, ordinal-sorted.</param>
public sealed record IntegrationApplyResult(
    bool Applied,
    string? ErrorCode,
    string? Message,
    IReadOnlyList<string> RejectedControls)
{
    /// <summary>A successful apply with no rejected controls.</summary>
    public static IntegrationApplyResult Ok { get; } =
        new(true, null, null, Array.Empty<string>());

    /// <summary>Creates a failed apply result carrying a protocol error code.</summary>
    public static IntegrationApplyResult Fail(
        string errorCode,
        string message,
        IReadOnlyList<string>? rejectedControls = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        return new IntegrationApplyResult(
            false,
            errorCode,
            message,
            rejectedControls ?? Array.Empty<string>());
    }
}

/// <summary>
/// Host-level state snapshot exposed to integration clients. Carries no client identity
/// and no personally identifying data.
/// </summary>
/// <param name="BridgeEnabled">Whether the host integrations bridge is enabled.</param>
/// <param name="EmulationRunning">Whether virtual controller emulation is running.</param>
/// <param name="TranslationPaused">Whether translation is paused.</param>
/// <param name="LatchedSlot">Slot latched by the emulation manager, if any.</param>
/// <param name="SelectedSlot">Slot selected for integrations.</param>
/// <param name="SlotCount">Number of controller slots the host exposes.</param>
/// <param name="TargetProcessGateOpen">Whether the target-process gate is open.</param>
public sealed record IntegrationStateSnapshot(
    bool BridgeEnabled,
    bool EmulationRunning,
    bool TranslationPaused,
    int? LatchedSlot,
    int SelectedSlot,
    int SlotCount,
    bool TargetProcessGateOpen);

/// <summary>
/// Host-side operations the integrations bridge calls. Implemented by the composition root;
/// implementations acquire their own locks and never perform pipe I/O.
/// </summary>
public interface IIntegrationHost
{
    /// <summary>
    /// Applies the complete contributed control map for <paramref name="clientId"/>, replacing
    /// any state previously contributed by that client. The frame is applied whole or refused
    /// whole with the returned error code.
    /// </summary>
    IntegrationApplyResult ApplyContributorState(
        string clientId,
        IReadOnlyCollection<string> grantedCapabilities,
        IReadOnlyDictionary<string, double> controls);

    /// <summary>Releases every control contributed by <paramref name="clientId"/>.</summary>
    /// <returns>True when the client held contributed state that was released.</returns>
    bool ReleaseContributorState(string clientId);

    /// <summary>Reads the current host snapshot for <c>hello.ok</c>, <c>state.result</c> and <c>bridge.status</c>.</summary>
    IntegrationStateSnapshot GetIntegrationStateSnapshot();
}

/// <summary>A capability request waiting for the user's decision.</summary>
public sealed record IntegrationPendingRequest(
    string RequestId,
    string ClientId,
    string ClientName,
    IReadOnlyList<string> RequestedCapabilities,
    IReadOnlyList<string> AlreadyGranted,
    DateTimeOffset RequestedAtUtc);

/// <summary>A persisted grant as shown to the user (no secrets, no connection details).</summary>
public sealed record IntegrationGrantView(
    string ClientId,
    string ClientName,
    IReadOnlyList<string> Capabilities,
    DateTimeOffset ApprovedAtUtc,
    DateTimeOffset LastSeenUtc);

/// <summary>Snapshot of the bridge for the desktop integrations page.</summary>
public sealed record IntegrationBridgeStatus(
    bool Enabled,
    string PipeName,
    int? LatchedSlot,
    string TargetProcess,
    bool TargetProcessGateOpen,
    int ConnectedClients,
    int AppliedClients,
    int PendingCount,
    int GrantCount,
    string? LastError,
    long AcceptedStateFrames,
    long CoalescedFrames,
    long RejectedStateFrames,
    long ExpiredLeases,
    long ApprovalsGranted,
    long ApprovalsDenied);

/// <summary>Configuration for <see cref="IntegrationBridgeService"/>.</summary>
public sealed class IntegrationBridgeOptions
{
    /// <summary>Local pipe name to listen on (see <see cref="BreadPipeName"/>).</summary>
    public string PipeName { get; init; } = string.Empty;

    /// <summary>Full path of the persisted grants JSON file.</summary>
    public string GrantsFilePath { get; init; } = string.Empty;

    /// <summary>Lease lifetime for contributed state, in milliseconds.</summary>
    public int LeaseTtlMs { get; init; } = IntegrationProtocol.LeaseTtlMs;

    /// <summary>Time an approval request stays pending, in milliseconds.</summary>
    public int ApprovalTimeoutMs { get; init; } = IntegrationProtocol.ApprovalTimeoutMs;

    /// <summary>Sustained client-to-host state message rate per second.</summary>
    public int MaxStateMessagesPerSecond { get; init; } = IntegrationProtocol.MaxStateMessagesPerSecond;

    /// <summary>Burst allowance for state messages per client.</summary>
    public int StateBurst { get; init; } = IntegrationProtocol.StateBurst;

    /// <summary>Maximum concurrently connected clients.</summary>
    public int MaxConnections { get; init; } = IntegrationProtocol.MaxConnections;

    /// <summary>Maximum approval requests pending at once.</summary>
    public int MaxApprovalPending { get; init; } = IntegrationProtocol.MaxApprovalPending;

    /// <summary>How often the target-process gate is re-evaluated.</summary>
    public TimeSpan TargetProcessPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How often leases, approval deadlines and coalesced frames are swept.</summary>
    public TimeSpan LeaseSweepInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Deadline for a freshly connected client to send a valid <c>hello</c>.</summary>
    public TimeSpan HelloTimeout { get; init; } = IntegrationProtocol.HelloTimeout;

    /// <summary>
    /// Executable or process name the target-process gate waits for; empty means the gate is
    /// always open. Matched case-insensitively against process name (with or without
    /// <c>.exe</c>) and the full executable path.
    /// </summary>
    public string TargetProcess { get; init; } = string.Empty;
}

/// <summary>Canonical capability ordering and write-access helpers shared by the bridge and store.</summary>
internal static class IntegrationCapabilities
{
    private static readonly string[] CanonicalOrder =
    {
        Capabilities.PadAnalogRight,
        Capabilities.PadFull,
        Capabilities.StateRead,
    };

    /// <summary>Filters to known capabilities, de-duplicates and returns canonical order.</summary>
    public static IReadOnlyList<string> Canonicalize(IEnumerable<string?>? capabilities)
    {
        if (capabilities is null)
        {
            return Array.Empty<string>();
        }

        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in capabilities)
        {
            if (Capabilities.IsKnown(capability))
            {
                present.Add(capability!);
            }
        }

        if (present.Count == 0)
        {
            return Array.Empty<string>();
        }

        var ordered = new List<string>(present.Count);
        foreach (var capability in CanonicalOrder)
        {
            if (present.Contains(capability))
            {
                ordered.Add(capability);
            }
        }

        return ordered;
    }

    /// <summary>Returns whether any capability in the set permits writing control state.</summary>
    public static bool HasWriteAccess(IReadOnlyCollection<string>? capabilities)
    {
        if (capabilities is null || capabilities.Count == 0)
        {
            return false;
        }

        return capabilities.Contains(Capabilities.PadFull)
            || capabilities.Contains(Capabilities.PadAnalogRight);
    }
}

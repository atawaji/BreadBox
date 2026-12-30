namespace Bread.Integrations.Protocol;

/// <summary>Limits advertised by the host in <c>hello.ok</c> so clients can pace themselves.</summary>
/// <param name="LeaseTtlMs">Lease lifetime for contributed state, in milliseconds.</param>
/// <param name="MaxLineBytes">Maximum UTF-8 bytes per wire line.</param>
/// <param name="MaxStateMessagesPerSecond">Sustained state message rate per client.</param>
public sealed record IntegrationLimits(
    int LeaseTtlMs,
    int MaxLineBytes,
    int MaxStateMessagesPerSecond)
{
    /// <summary>The protocol v1 defaults.</summary>
    public static IntegrationLimits Default { get; } = new(
        IntegrationProtocol.LeaseTtlMs,
        IntegrationProtocol.MaxLineBytes,
        IntegrationProtocol.MaxStateMessagesPerSecond);
}

/// <summary>
/// One protocol v1 wire message. Every message type shares this envelope; only the fields
/// relevant to the type are set and null fields are omitted when written. The exact
/// per-type field sets are produced by the factory methods and documented in
/// <c>docs/integrations/protocol-v1.md</c>.
/// </summary>
public sealed class IntegrationWireMessage
{
    /// <summary>Protocol version; must be <see cref="IntegrationProtocol.ProtocolVersion"/>.</summary>
    public int? V { get; set; }

    /// <summary>Message type; one of the <see cref="MessageTypes"/> constants.</summary>
    public string? Type { get; set; }

    /// <summary>Client identifier (hello, hello.ok).</summary>
    public string? ClientId { get; set; }

    /// <summary>Client display name (hello).</summary>
    public string? ClientName { get; set; }

    /// <summary>Optional client version string (hello).</summary>
    public string? ClientVersion { get; set; }

    /// <summary>Envelope version echoed by the peer (hello, hello.ok).</summary>
    public int? ProtocolVersion { get; set; }

    /// <summary>Capabilities requested (hello, capabilities.request) or granted (hello.ok).</summary>
    public IReadOnlyList<string>? Capabilities { get; set; }

    /// <summary>Monotonic per-client sequence number for state frames and status messages.</summary>
    public long? Seq { get; set; }

    /// <summary>Control map for <c>state.set</c>.</summary>
    public IReadOnlyDictionary<string, double>? Controls { get; set; }

    /// <summary>Request correlation id (state.get, ping, state.result, pong).</summary>
    public long? Id { get; set; }

    /// <summary>Approval request id (approval.pending, approval.result).</summary>
    public string? RequestId { get; set; }

    /// <summary>Capabilities asked for in an approval request (approval.pending).</summary>
    public IReadOnlyList<string>? RequestedCapabilities { get; set; }

    /// <summary>Capabilities the client already holds (approval.pending).</summary>
    public IReadOnlyList<string>? AlreadyGranted { get; set; }

    /// <summary>Complete effective granted capability set (approval.result approved).</summary>
    public IReadOnlyList<string>? GrantedCapabilities { get; set; }

    /// <summary>Whether the host integrations bridge is enabled.</summary>
    public bool? BridgeEnabled { get; set; }

    /// <summary>Whether virtual controller emulation is running.</summary>
    public bool? EmulationRunning { get; set; }

    /// <summary>Whether translation (input to virtual controller) is paused.</summary>
    public bool? TranslationPaused { get; set; }

    /// <summary>Slot currently latched by the emulation manager.</summary>
    public int? LatchedSlot { get; set; }

    /// <summary>Slot currently selected for integrations.</summary>
    public int? SelectedSlot { get; set; }

    /// <summary>Number of controller slots the host exposes.</summary>
    public int? SlotCount { get; set; }

    /// <summary>Whether the target-process gate is open.</summary>
    public bool? TargetProcessGateOpen { get; set; }

    /// <summary>Whether a state frame was applied (state.result).</summary>
    public bool? Applied { get; set; }

    /// <summary>Whether an approval request was approved (approval.result).</summary>
    public bool? Approved { get; set; }

    /// <summary>Denial reason when <see cref="Approved"/> is false.</summary>
    public string? Reason { get; set; }

    /// <summary>Error code (error).</summary>
    public string? Code { get; set; }

    /// <summary>Human-readable error text (error), capped at <see cref="IntegrationProtocol.MaxErrorMessageLength"/>.</summary>
    public string? Message { get; set; }

    /// <summary>Host-assigned session identifier (hello.ok).</summary>
    public string? SessionId { get; set; }

    /// <summary>Host limits advertised in <c>hello.ok</c>.</summary>
    public IntegrationLimits? Limits { get; set; }

    /// <summary>Type of the message that caused an error reply (error).</summary>
    public string? RequestType { get; set; }

    /// <summary>
    /// Creates a <c>hello</c> message (client to host). <paramref name="capabilities"/> lists
    /// the capabilities the client requests; when null an empty list is sent.
    /// </summary>
    public static IntegrationWireMessage Hello(
        string clientId,
        string clientName,
        string? clientVersion = null,
        IReadOnlyList<string>? capabilities = null) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.Hello,
        ClientId = clientId,
        ClientName = clientName,
        ClientVersion = clientVersion,
        ProtocolVersion = IntegrationProtocol.ProtocolVersion,
        Capabilities = capabilities ?? Array.Empty<string>(),
    };

    /// <summary>Creates a <c>state.set</c> message (client to host).</summary>
    public static IntegrationWireMessage StateSet(long seq, IReadOnlyDictionary<string, double> controls) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.StateSet,
        Seq = seq,
        Controls = controls,
    };

    /// <summary>Creates a <c>state.release</c> message (client to host).</summary>
    public static IntegrationWireMessage StateRelease() => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.StateRelease,
    };

    /// <summary>Creates a <c>state.get</c> message (client to host).</summary>
    public static IntegrationWireMessage StateGet(long id) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.StateGet,
        Id = id,
    };

    /// <summary>Creates a <c>capabilities.request</c> message (client to host).</summary>
    public static IntegrationWireMessage CapabilitiesRequest(IReadOnlyList<string> capabilities) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.CapabilitiesRequest,
        Capabilities = capabilities,
    };

    /// <summary>Creates a <c>ping</c> message (client to host).</summary>
    public static IntegrationWireMessage Ping(long id) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.Ping,
        Id = id,
    };

    /// <summary>Creates a <c>hello.ok</c> message (host to client).</summary>
    public static IntegrationWireMessage HelloOk(
        string clientId,
        string sessionId,
        IReadOnlyList<string> capabilities,
        bool bridgeEnabled,
        bool emulationRunning,
        bool translationPaused,
        int latchedSlot,
        int selectedSlot,
        int slotCount,
        bool targetProcessGateOpen,
        IntegrationLimits limits,
        long? seq = null) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.HelloOk,
        ClientId = clientId,
        SessionId = sessionId,
        Capabilities = capabilities,
        Seq = seq,
        BridgeEnabled = bridgeEnabled,
        EmulationRunning = emulationRunning,
        TranslationPaused = translationPaused,
        LatchedSlot = latchedSlot,
        SelectedSlot = selectedSlot,
        SlotCount = slotCount,
        TargetProcessGateOpen = targetProcessGateOpen,
        Limits = limits,
    };

    /// <summary>
    /// Creates an <c>approval.pending</c> message (host to client) for the client identified
    /// by <paramref name="clientId"/>; <paramref name="requestedCapabilities"/> is what the
    /// client asked for and <paramref name="alreadyGranted"/> is what it already holds.
    /// </summary>
    public static IntegrationWireMessage ApprovalPending(
        string clientId,
        string requestId,
        IReadOnlyList<string> requestedCapabilities,
        IReadOnlyList<string> alreadyGranted) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.ApprovalPending,
        ClientId = clientId,
        RequestId = requestId,
        RequestedCapabilities = requestedCapabilities,
        AlreadyGranted = alreadyGranted,
    };

    /// <summary>Creates an approved <c>approval.result</c> message (host to client).</summary>
    public static IntegrationWireMessage ApprovalResultApproved(
        string requestId,
        IReadOnlyList<string> grantedCapabilities) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.ApprovalResult,
        RequestId = requestId,
        Approved = true,
        GrantedCapabilities = grantedCapabilities,
    };

    /// <summary>Creates a denied <c>approval.result</c> message (host to client).</summary>
    public static IntegrationWireMessage ApprovalResultDenied(string requestId, string reason) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.ApprovalResult,
        RequestId = requestId,
        Approved = false,
        Reason = reason,
    };

    /// <summary>
    /// Creates a <c>state.result</c> message (host to client). The optional bridge fields and
    /// <paramref name="grantedCapabilities"/> are populated on a <c>state.get</c> reply only;
    /// <c>state.set</c> and <c>state.release</c> replies carry just <paramref name="id"/>,
    /// <paramref name="applied"/> and <paramref name="seq"/>.
    /// </summary>
    public static IntegrationWireMessage StateResult(
        long id,
        bool applied,
        long? seq = null,
        bool? bridgeEnabled = null,
        bool? emulationRunning = null,
        bool? translationPaused = null,
        int? latchedSlot = null,
        int? selectedSlot = null,
        int? slotCount = null,
        bool? targetProcessGateOpen = null,
        IReadOnlyList<string>? grantedCapabilities = null) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.StateResult,
        Id = id,
        Applied = applied,
        Seq = seq,
        GrantedCapabilities = grantedCapabilities,
        BridgeEnabled = bridgeEnabled,
        EmulationRunning = emulationRunning,
        TranslationPaused = translationPaused,
        LatchedSlot = latchedSlot,
        SelectedSlot = selectedSlot,
        SlotCount = slotCount,
        TargetProcessGateOpen = targetProcessGateOpen,
    };

    /// <summary>Creates a <c>pong</c> message (host to client).</summary>
    public static IntegrationWireMessage Pong(long id) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.Pong,
        Id = id,
    };

    /// <summary>Creates a <c>bridge.status</c> message (host to client).</summary>
    public static IntegrationWireMessage BridgeStatus(
        bool bridgeEnabled,
        bool emulationRunning,
        bool translationPaused,
        int latchedSlot,
        int selectedSlot,
        int slotCount,
        bool targetProcessGateOpen,
        long? seq = null) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.BridgeStatus,
        Seq = seq,
        BridgeEnabled = bridgeEnabled,
        EmulationRunning = emulationRunning,
        TranslationPaused = translationPaused,
        LatchedSlot = latchedSlot,
        SelectedSlot = selectedSlot,
        SlotCount = slotCount,
        TargetProcessGateOpen = targetProcessGateOpen,
    };

    /// <summary>Creates an <c>error</c> message (host to client).</summary>
    public static IntegrationWireMessage Error(
        string code,
        string message,
        long? seq = null,
        string? requestType = null) => new()
    {
        V = IntegrationProtocol.ProtocolVersion,
        Type = MessageTypes.Error,
        Code = code,
        Message = IntegrationProtocol.BoundErrorMessage(message),
        Seq = seq,
        RequestType = requestType,
    };
}

namespace Bread.Integrations.Client;

/// <summary>Last known bridge fields reported by the host.</summary>
/// <param name="BridgeEnabled">Whether the host integrations bridge is enabled.</param>
/// <param name="EmulationRunning">Whether virtual controller emulation is running.</param>
/// <param name="TranslationPaused">Whether input translation is paused.</param>
/// <param name="LatchedSlot">Slot latched by the emulation manager, when the host reported one.</param>
/// <param name="SelectedSlot">Slot currently selected for integrations, when reported.</param>
/// <param name="SlotCount">Number of controller slots the host exposes.</param>
/// <param name="TargetProcessGateOpen">Whether the target-process gate is open.</param>
public sealed record IntegrationBridgeStatusInfo(
    bool BridgeEnabled,
    bool EmulationRunning,
    bool TranslationPaused,
    int? LatchedSlot,
    int? SelectedSlot,
    int SlotCount,
    bool TargetProcessGateOpen);

/// <summary>A capability approval request currently waiting for the user.</summary>
/// <param name="RequestId">Host-assigned approval request identifier.</param>
/// <param name="RequestedCapabilities">Capabilities the client asked for.</param>
/// <param name="AlreadyGranted">Capabilities the client already holds.</param>
public sealed record ApprovalPendingInfo(
    string RequestId,
    IReadOnlyList<string> RequestedCapabilities,
    IReadOnlyList<string> AlreadyGranted);

/// <summary>Snapshot returned by <see cref="BreadIntegrationClient.GetStateAsync"/>.</summary>
/// <param name="EmulationRunning">Whether virtual controller emulation is running.</param>
/// <param name="TranslationPaused">Whether input translation is paused.</param>
/// <param name="BridgeEnabled">Whether the host integrations bridge is enabled.</param>
/// <param name="LatchedSlot">Slot latched by the emulation manager, when reported.</param>
/// <param name="SelectedSlot">Slot currently selected for integrations, when reported.</param>
/// <param name="SlotCount">Number of controller slots the host exposes.</param>
/// <param name="TargetProcessGateOpen">Whether the target-process gate is open.</param>
/// <param name="GrantedCapabilities">Complete effective granted capability set reported by the host.</param>
public sealed record IntegrationStateSnapshot(
    bool EmulationRunning,
    bool TranslationPaused,
    bool BridgeEnabled,
    int? LatchedSlot,
    int? SelectedSlot,
    int SlotCount,
    bool TargetProcessGateOpen,
    IReadOnlyList<string> GrantedCapabilities);

namespace Bread.Application;

using Bread.Core.Translation;
using Bread.Infrastructure.RawInput;

/// <summary>
/// Point-in-time snapshot of the host state for diagnostics views.
/// </summary>
/// <param name="InputRunning">Whether Raw Input capture is running.</param>
/// <param name="EmulationStarted">Whether virtual controllers are plugged in.</param>
/// <param name="ActiveGameProfile">Name of the game profile currently applied, if any.</param>
/// <param name="SlotCount">Number of configured emulation slots.</param>
/// <param name="Pipeline">Translation pipeline counters.</param>
/// <param name="RawInput">Raw Input counters, or <see langword="null"/> when the monitor is not a Raw Input monitor.</param>
/// <param name="MaskingAvailable">Whether a masking proxy was found.</param>
/// <param name="MaskingProxyPath">Absolute path of the masking proxy, if any.</param>
/// <param name="MaskingRuleCount">Number of stored masking rules.</param>
public sealed record BreadDiagnostics(
    bool InputRunning,
    bool EmulationStarted,
    string? ActiveGameProfile,
    int SlotCount,
    SplitterDiagnostics Pipeline,
    RawInputDiagnostics? RawInput,
    bool MaskingAvailable,
    string? MaskingProxyPath,
    int MaskingRuleCount);

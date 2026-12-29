namespace Bread.Infrastructure.RawInput;

/// <summary>
/// Point-in-time snapshot of the <see cref="RawInputMonitor"/> state for diagnostics tools.
/// </summary>
public sealed record RawInputDiagnostics(
    bool IsRunning,
    int KeyboardCount,
    int MouseCount,
    long InputPackets,
    long KeyboardEvents,
    long MouseEvents,
    long DeviceChangeEvents,
    long DuplicateEventsFiltered = 0,
    long MalformedPackets = 0,
    long MouseMovementSamples = 0);

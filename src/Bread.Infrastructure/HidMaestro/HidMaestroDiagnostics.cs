namespace Bread.Infrastructure.HidMaestro;

/// <summary>
/// Point-in-time diagnostics for a <see cref="HidMaestroGamepad"/> output pump.
/// </summary>
/// <param name="IsOwned">Whether a HIDMaestro controller is currently owned.</param>
/// <param name="SubmittedStates">How many states were submitted since the last plug-in.</param>
/// <param name="PumpFailures">How many pump submissions threw an exception.</param>
/// <param name="LastSubmitUtc">When the last state was submitted, in UTC.</param>
/// <param name="ConnectionTime">How long the last plug-in took to create the controller.</param>
public sealed record HidMaestroDiagnostics(
    bool IsOwned,
    long SubmittedStates,
    long PumpFailures,
    DateTimeOffset? LastSubmitUtc,
    TimeSpan ConnectionTime);

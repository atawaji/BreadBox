namespace Bread.Integrations.Client;

using Bread.Integrations.Protocol;

/// <summary>
/// Configuration for one <see cref="BreadIntegrationClient"/>. Values are validated by the
/// client constructor (and again on <see cref="BreadIntegrationClient.ConnectAsync"/>) with
/// the protocol v1 rules; invalid options throw <see cref="ArgumentException"/>.
/// </summary>
public sealed class BreadIntegrationClientOptions
{
    /// <summary>
    /// Client identifier sent in <c>hello</c>. Must match
    /// <c>^[a-z0-9][a-z0-9._-]{1,47}$</c>; grants are remembered per identifier.
    /// </summary>
    public required string ClientId { get; set; }

    /// <summary>Display name shown in the approval prompt. Defaults to <see cref="ClientId"/>.</summary>
    public string? ClientName { get; set; }

    /// <summary>Optional version string (1-32 characters).</summary>
    public string? ClientVersion { get; set; }

    /// <summary>
    /// Capabilities requested in <c>hello</c>. Must contain at least one known capability and
    /// no duplicates.
    /// </summary>
    public required IReadOnlyList<string> RequestedCapabilities { get; set; }

    /// <summary>
    /// Pipe name to connect to. Defaults to <see cref="BreadPipeName.ForCurrentUser"/> when
    /// null; a custom value must match the v1 pipe name pattern.
    /// </summary>
    public string? PipeName { get; set; }

    /// <summary>Time allowed for the pipe connection to open. Default 5 seconds.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Time allowed for a request/reply round trip (<c>state.get</c>, <c>ping</c>). Default 10 seconds.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Test hook: when set, the client opens its transport with this factory instead of a
    /// <see cref="System.IO.Pipes.NamedPipeClientStream"/>.
    /// </summary>
    internal Func<CancellationToken, Task<Stream>>? StreamFactory { get; set; }

    /// <summary>Gets the display name actually sent on the wire.</summary>
    internal string EffectiveClientName => string.IsNullOrEmpty(ClientName) ? ClientId : ClientName;

    /// <summary>Gets the pipe name actually used for the named pipe transport.</summary>
    internal string EffectivePipeName => PipeName ?? BreadPipeName.ForCurrentUser();

    /// <summary>Validates every option against the protocol v1 rules.</summary>
    internal void Validate()
    {
        if (!IntegrationProtocol.IsValidClientId(ClientId))
        {
            throw new ArgumentException(
                "ClientId must match ^[a-z0-9][a-z0-9._-]{1,47}$.",
                nameof(ClientId));
        }

        if (!IntegrationProtocol.IsValidClientName(EffectiveClientName))
        {
            throw new ArgumentException(
                "ClientName must be 1-80 characters, not blank and contain no control characters.",
                nameof(ClientName));
        }

        if (!IntegrationProtocol.IsValidClientVersion(ClientVersion))
        {
            throw new ArgumentException(
                "ClientVersion must be 1-32 characters and contain no control characters.",
                nameof(ClientVersion));
        }

        if (RequestedCapabilities is null || RequestedCapabilities.Count == 0)
        {
            throw new ArgumentException(
                "RequestedCapabilities must contain at least one capability.",
                nameof(RequestedCapabilities));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in RequestedCapabilities)
        {
            if (!IntegrationProtocol.IsKnownCapability(capability))
            {
                throw new ArgumentException(
                    "Unknown capability '" + capability + "'.",
                    nameof(RequestedCapabilities));
            }

            if (!seen.Add(capability))
            {
                throw new ArgumentException(
                    "Duplicate capability '" + capability + "'.",
                    nameof(RequestedCapabilities));
            }
        }

        if (PipeName is not null && !BreadPipeName.IsValid(PipeName))
        {
            throw new ArgumentException(
                "PipeName must match ^Bread\\.Integrations\\.v1\\.[0-9a-f]{16}$.",
                nameof(PipeName));
        }

        if (ConnectTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ConnectTimeout), "ConnectTimeout must be positive.");
        }

        if (RequestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RequestTimeout), "RequestTimeout must be positive.");
        }
    }
}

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

    /// <summary>
    /// Display name shown in the approval prompt. Defaults to <see cref="ClientId"/>. 1-80
    /// characters, not blank, with no control, Unicode format (bidi/zero-width) or line/paragraph
    /// separator characters.
    /// </summary>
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
    /// Interval between automatic keepalive <c>ping</c> frames while the connection is
    /// <see cref="IntegrationClientState.Approved"/>. A keepalive <c>ping</c> is a liveness check
    /// only: the host answers <c>pong</c>, but the ping does <b>not</b> renew the host's state
    /// lease. While the caller needs control it must keep calling
    /// <see cref="BreadIntegrationClient.SetStateAsync"/> at least once per second (the host lease
    /// TTL is 1000 ms, see <see cref="Bread.Integrations.Protocol.IntegrationProtocol.LeaseTtlMs"/>)
    /// and again promptly after a reconnect. When the host does not answer a keepalive ping with
    /// <c>pong</c> within <see cref="RequestTimeout"/>, the connection is treated as lost: the
    /// state leaves <c>Approved</c>, pending requests fail and, when <see cref="AutoReconnect"/> is
    /// enabled, the client reconnects. Zero disables the keepalive loop. Default 15 seconds.
    /// </summary>
    public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// When true the client automatically reconnects after an unexpected transport failure (host
    /// close, I/O error, connect timeout or keepalive timeout) using exponential backoff. Terminal
    /// outcomes (denial, revocation, permanent host errors) are not retried. Default false: the
    /// client stays in <c>Disconnected</c>/<c>Failed</c> and the caller decides whether to call
    /// <see cref="BreadIntegrationClient.ConnectAsync"/> again.
    /// </summary>
    /// <remarks>
    /// An automatic reconnect only re-establishes and re-approves the connection. The host state
    /// lease is not carried across connections, so once the state is
    /// <see cref="IntegrationClientState.Approved"/> again the caller must resume calling
    /// <see cref="BreadIntegrationClient.SetStateAsync"/> (at least once per second while it needs
    /// control) so the state is re-sent promptly. While the client is
    /// <see cref="IntegrationClientState.Reconnecting"/> or otherwise not approved,
    /// <see cref="BreadIntegrationClient.SetStateAsync"/> throws
    /// <see cref="IntegrationClientException"/> with error code <c>not-approved</c>; callers should
    /// skip that frame and keep trying rather than treat it as fatal. The
    /// <see cref="BreadIntegrationClient.Reconnecting"/> and
    /// <see cref="BreadIntegrationClient.Reconnected"/> events report the cycle.
    /// </remarks>
    public bool AutoReconnect { get; set; }

    /// <summary>Delay before the first automatic reconnect attempt. Default 1 second. Must be positive.</summary>
    public TimeSpan ReconnectInitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound for the exponential reconnect backoff. Default 30 seconds; must be at least <see cref="ReconnectInitialDelay"/>.</summary>
    public TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Maximum number of automatic reconnect attempts after one connection loss. Zero (the
    /// default) keeps retrying until the connection is re-established, a permanent failure is
    /// reported, or the client is disposed.
    /// </summary>
    public int ReconnectMaxAttempts { get; set; }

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
                "ClientName must be 1-80 characters, not blank and contain no control, format or separator characters.",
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

        if (KeepAliveInterval < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(KeepAliveInterval),
                "KeepAliveInterval must be zero (disabled) or positive.");
        }

        if (ReconnectInitialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ReconnectInitialDelay), "ReconnectInitialDelay must be positive.");
        }

        if (ReconnectMaxDelay < ReconnectInitialDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReconnectMaxDelay),
                "ReconnectMaxDelay must be at least ReconnectInitialDelay.");
        }

        if (ReconnectMaxAttempts < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ReconnectMaxAttempts),
                "ReconnectMaxAttempts must be zero (unlimited) or positive.");
        }
    }
}

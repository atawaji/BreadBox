namespace Bread.Integrations.Client;

/// <summary>Lifecycle state of one <see cref="BreadIntegrationClient"/> connection.</summary>
public enum IntegrationClientState
{
    /// <summary>Not connected to the host.</summary>
    Disconnected,

    /// <summary>Transport opening or <c>hello</c> sent; handshake not finished.</summary>
    Connecting,

    /// <summary>Handshake sent and the host is waiting for the user to approve the capabilities.</summary>
    PendingApproval,

    /// <summary>Handshake accepted (<c>hello.ok</c>); capabilities are granted and state may be sent.</summary>
    Approved,

    /// <summary>The user declined the capability request (<c>reason = "denied"</c>).</summary>
    Denied,

    /// <summary>Granted capabilities were revoked (<c>reason = "revoked"</c>).</summary>
    Revoked,

    /// <summary>Handshake failed (host error, timeout, bridge disabled, superseded, protocol violation or closed pipe).</summary>
    Failed,

    /// <summary>
    /// The connection was lost unexpectedly and <see cref="BreadIntegrationClientOptions.AutoReconnect"/>
    /// is enabled: the client is waiting for the next backoff delay or retry attempt. Not approved;
    /// state cannot be sent.
    /// </summary>
    Reconnecting,
}

namespace Bread.Integrations.Protocol;

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Fixed numeric, textual and naming contract for the Bread integrations protocol (version 1).
/// Every limit here is mirrored by the host and the client library; the wire contract is
/// documented in <c>docs/integrations/protocol-v1.md</c>.
/// </summary>
public static class IntegrationProtocol
{
    /// <summary>Protocol version written in the envelope <c>v</c> field.</summary>
    public const int ProtocolVersion = 1;

    /// <summary>Maximum UTF-8 byte length of one newline-delimited message (terminator excluded).</summary>
    public const int MaxLineBytes = 8192;

    /// <summary>Maximum concurrently connected clients the host pipe server accepts.</summary>
    public const int MaxConnections = 8;

    /// <summary>Time a freshly connected client has to send a valid <c>hello</c>.</summary>
    public const int HelloTimeoutMs = 5000;

    /// <summary>Time an approval request stays pending before it fails with <c>approval-timeout</c>.</summary>
    public const int ApprovalTimeoutMs = 120000;

    /// <summary>Lease lifetime for state contributed by one client; the client must refresh it.</summary>
    public const int LeaseTtlMs = 1000;

    /// <summary>Sustained client-to-host state message rate per client.</summary>
    public const int MaxStateMessagesPerSecond = 250;

    /// <summary>Burst allowance for state messages per client.</summary>
    public const int StateBurst = 250;

    /// <summary>Maximum controls accepted in one <c>state.set</c> frame.</summary>
    public const int MaxControlsPerState = 24;

    /// <summary>Maximum time to flush one outbound line to a pipe.</summary>
    public const int WriteTimeoutMs = 1000;

    /// <summary>Maximum approval requests held pending at once.</summary>
    public const int MaxApprovalPending = 16;

    /// <summary>Maximum length of a client display name.</summary>
    public const int MaxClientNameLength = 80;

    /// <summary>Maximum length of the optional client version string.</summary>
    public const int MaxClientVersionLength = 32;

    /// <summary>Maximum length of an error or approval reason message.</summary>
    public const int MaxErrorMessageLength = 200;

    /// <summary>Gets the hello deadline as a <see cref="TimeSpan"/>.</summary>
    public static TimeSpan HelloTimeout => TimeSpan.FromMilliseconds(HelloTimeoutMs);

    /// <summary>Gets the approval deadline as a <see cref="TimeSpan"/>.</summary>
    public static TimeSpan ApprovalTimeout => TimeSpan.FromMilliseconds(ApprovalTimeoutMs);

    /// <summary>Gets the state lease lifetime as a <see cref="TimeSpan"/>.</summary>
    public static TimeSpan LeaseTtl => TimeSpan.FromMilliseconds(LeaseTtlMs);

    /// <summary>Gets the per-line write timeout as a <see cref="TimeSpan"/>.</summary>
    public static TimeSpan WriteTimeout => TimeSpan.FromMilliseconds(WriteTimeoutMs);

    /// <summary>Returns whether <paramref name="capability"/> is one of the v1 capabilities.</summary>
    public static bool IsKnownCapability(string? capability) => Capabilities.IsKnown(capability);

    /// <summary>
    /// Returns whether <paramref name="version"/> is the supported protocol version
    /// (<see cref="ProtocolVersion"/>). Null and any other value are rejected.
    /// </summary>
    public static bool IsValidProtocolVersion(int? version) => version == ProtocolVersion;

    /// <summary>
    /// Validates a client identifier against <c>^[a-z0-9][a-z0-9._-]{1,47}$</c> (2-48 characters,
    /// lowercase ASCII, must end at the end of the string).
    /// </summary>
    public static bool IsValidClientId(string? clientId) =>
        clientId is not null && ClientIdPattern.IsMatch(clientId);

    /// <summary>
    /// Validates a client display name: 1-80 characters, not blank, and no control characters,
    /// Unicode format characters (bidi overrides/isolates, zero-width and joiner characters) or
    /// line/paragraph separators, so a display name cannot spoof or reshape approval UI text.
    /// Surrogate pairs are allowed so names may contain normal non-ASCII and emoji characters.
    /// </summary>
    public static bool IsValidClientName(string? clientName)
    {
        if (clientName is null
            || clientName.Length is < 1 or > MaxClientNameLength
            || string.IsNullOrWhiteSpace(clientName))
        {
            return false;
        }

        foreach (var ch in clientName)
        {
            if (IsDisallowedNameCharacter(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDisallowedNameCharacter(char ch) =>
        char.IsControl(ch)
        || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.Format
            or System.Globalization.UnicodeCategory.LineSeparator
            or System.Globalization.UnicodeCategory.ParagraphSeparator;

    /// <summary>Validates the optional client version: absent, or 1-32 non-control characters.</summary>
    public static bool IsValidClientVersion(string? clientVersion)
    {
        if (clientVersion is null)
        {
            return true;
        }

        if (clientVersion.Length is < 1 or > MaxClientVersionLength)
        {
            return false;
        }

        foreach (var ch in clientVersion)
        {
            if (char.IsControl(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Clamps and strips control characters so an error message fits the wire cap.</summary>
    public static string BoundErrorMessage(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(message.Length, MaxErrorMessageLength));
        foreach (var ch in message)
        {
            if (builder.Length >= MaxErrorMessageLength)
            {
                break;
            }

            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        return builder.ToString();
    }

    private static readonly Regex ClientIdPattern = new(
        @"^[a-z0-9][a-z0-9._-]{1,47}\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);
}

/// <summary>Message type names exchanged on the integrations pipe.</summary>
public static class MessageTypes
{
    /// <summary>Client to host: registration and capability request.</summary>
    public const string Hello = "hello";

    /// <summary>Client to host: replace this client's contributed control state.</summary>
    public const string StateSet = "state.set";

    /// <summary>Client to host: release every control this client contributes.</summary>
    public const string StateRelease = "state.release";

    /// <summary>Client to host: request the current bridge state snapshot.</summary>
    public const string StateGet = "state.get";

    /// <summary>Client to host: request additional capabilities after <c>hello.ok</c>.</summary>
    public const string CapabilitiesRequest = "capabilities.request";

    /// <summary>Client to host: liveness probe.</summary>
    public const string Ping = "ping";

    /// <summary>Host to client: <c>hello</c> accepted.</summary>
    public const string HelloOk = "hello.ok";

    /// <summary>Host to client: capability request awaiting user approval.</summary>
    public const string ApprovalPending = "approval.pending";

    /// <summary>Host to client: approval request resolved.</summary>
    public const string ApprovalResult = "approval.result";

    /// <summary>Host to client: reply to <c>state.set</c>, <c>state.release</c> or <c>state.get</c>.</summary>
    public const string StateResult = "state.result";

    /// <summary>Host to client: reply to <c>ping</c>.</summary>
    public const string Pong = "pong";

    /// <summary>Host to client: unsolicited bridge status update.</summary>
    public const string BridgeStatus = "bridge.status";

    /// <summary>Host to client: protocol or host-side error reply.</summary>
    public const string Error = "error";

    /// <summary>Every message type a client may send.</summary>
    public static IReadOnlySet<string> ClientToHost { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Hello,
        StateSet,
        StateRelease,
        StateGet,
        CapabilitiesRequest,
        Ping,
    };

    /// <summary>Every message type the host may send.</summary>
    public static IReadOnlySet<string> HostToClient { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        HelloOk,
        ApprovalPending,
        ApprovalResult,
        StateResult,
        Pong,
        BridgeStatus,
        Error,
    };

    /// <summary>Returns whether <paramref name="type"/> is a defined v1 message type.</summary>
    public static bool IsKnown(string? type) =>
        type is not null && (ClientToHost.Contains(type) || HostToClient.Contains(type));

    /// <summary>Returns whether <paramref name="type"/> is a client-to-host message type.</summary>
    public static bool IsClientToHost(string? type) => type is not null && ClientToHost.Contains(type);

    /// <summary>Returns whether <paramref name="type"/> is a host-to-client message type.</summary>
    public static bool IsHostToClient(string? type) => type is not null && HostToClient.Contains(type);
}

/// <summary>Capability identifiers a client can be granted.</summary>
public static class Capabilities
{
    /// <summary>Write access to the right stick axes only (<c>Pad.RightStickX</c>, <c>Pad.RightStickY</c>).</summary>
    public const string PadAnalogRight = "pad.analog.right";

    /// <summary>Write access to every known <c>Pad.*</c> control. Superset of <see cref="PadAnalogRight"/>.</summary>
    public const string PadFull = "pad.full";

    /// <summary>Read access to the bridge state snapshot (<c>state.get</c>).</summary>
    public const string StateRead = "state.read";

    /// <summary>Every capability defined by protocol version 1.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        PadAnalogRight,
        PadFull,
        StateRead,
    };

    /// <summary>Returns whether <paramref name="capability"/> is a defined v1 capability.</summary>
    public static bool IsKnown(string? capability) => capability is not null && All.Contains(capability);
}

/// <summary>Error codes carried in an <c>error</c> message (or returned by the wire codec).</summary>
public static class ErrorCodes
{
    /// <summary>The line was not a single valid JSON object envelope.</summary>
    public const string InvalidMessage = "invalid-message";

    /// <summary>The line exceeded <see cref="IntegrationProtocol.MaxLineBytes"/>.</summary>
    public const string FrameTooLarge = "frame-too-large";

    /// <summary>The <c>type</c> is not a defined v1 message type.</summary>
    public const string UnsupportedType = "unsupported-type";

    /// <summary>The envelope <c>v</c> does not equal <see cref="IntegrationProtocol.ProtocolVersion"/>.</summary>
    public const string ProtocolVersion = "protocol-version";

    /// <summary>The client identifier does not match the clientId pattern.</summary>
    public const string InvalidClientId = "invalid-client-id";

    /// <summary>A capability name is unknown or not allowed in this context.</summary>
    public const string InvalidCapability = "invalid-capability";

    /// <summary>A state frame failed control validation (unknown id, range, count or grant).</summary>
    public const string InvalidState = "invalid-state";

    /// <summary>The client sent a non-<c>hello</c> message before a successful handshake.</summary>
    public const string HelloRequired = "hello-required";

    /// <summary>
    /// The host could not resolve the executable identity of the process on the other end of
    /// the pipe, so the client cannot be matched against persisted grants (fail closed).
    /// </summary>
    public const string IdentityUnavailable = "identity-unavailable";

    /// <summary>The client lacks the capability required for the requested operation.</summary>
    public const string CapabilityRequired = "capability-required";

    /// <summary>The host bridge is disabled.</summary>
    public const string BridgeDisabled = "bridge-disabled";

    /// <summary>The client exceeded the state message rate limit.</summary>
    public const string RateLimited = "rate-limited";

    /// <summary>No virtual controller slot is available.</summary>
    public const string SlotUnavailable = "slot-unavailable";

    /// <summary>Another client currently owns the right-stick contribution.</summary>
    public const string AnalogRightBusy = "analog-right-busy";

    /// <summary>An approval request timed out.</summary>
    public const string ApprovalTimeout = "approval-timeout";

    /// <summary>The host already has <see cref="IntegrationProtocol.MaxConnections"/> clients.</summary>
    public const string TooManyConnections = "too-many-connections";

    /// <summary>Unexpected host-side failure.</summary>
    public const string InternalError = "internal-error";

    /// <summary>Every defined error code.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        InvalidMessage,
        FrameTooLarge,
        UnsupportedType,
        ProtocolVersion,
        InvalidClientId,
        InvalidCapability,
        InvalidState,
        HelloRequired,
        IdentityUnavailable,
        CapabilityRequired,
        BridgeDisabled,
        RateLimited,
        SlotUnavailable,
        AnalogRightBusy,
        ApprovalTimeout,
        TooManyConnections,
        InternalError,
    };
}

/// <summary>Reasons carried in an <c>approval.result</c> with <c>approved=false</c>.</summary>
public static class ApprovalReasons
{
    /// <summary>The user declined the request.</summary>
    public const string Denied = "denied";

    /// <summary>A previously granted capability was revoked.</summary>
    public const string Revoked = "revoked";

    /// <summary>The approval request timed out.</summary>
    public const string Timeout = "timeout";

    /// <summary>The bridge was disabled before the request resolved.</summary>
    public const string BridgeDisabled = "bridge-disabled";

    /// <summary>A newer approval request replaced this one.</summary>
    public const string Superseded = "superseded";

    /// <summary>Every defined denial reason.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Denied,
        Revoked,
        Timeout,
        BridgeDisabled,
        Superseded,
    };
}

/// <summary>
/// Derives the per-user local pipe name: <c>Bread.Integrations.v1.</c> followed by the first
/// 16 lowercase hex characters of SHA-256 over UTF-8(<c>userName + "\0" + userProfile</c>).
/// When the profile path is empty the hash input is just <c>userName</c>.
/// </summary>
public static class BreadPipeName
{
    /// <summary>Fixed prefix shared by every protocol v1 pipe name.</summary>
    public const string Prefix = "Bread.Integrations.v1.";

    /// <summary>Length of the hex suffix.</summary>
    public const int HashHexLength = 16;

    private static readonly Regex NamePattern = new(
        @"^Bread\.Integrations\.v1\.[0-9a-f]{16}\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Gets the pipe name for the current interactive user.</summary>
    public static string ForCurrentUser() =>
        ForUser(Environment.UserName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Derives the pipe name for an explicit user name and profile path.</summary>
    public static string ForUser(string userName, string? userProfile)
    {
        ArgumentException.ThrowIfNullOrEmpty(userName);

        var material = string.IsNullOrEmpty(userProfile)
            ? userName
            : userName + "\0" + userProfile;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(material));
        var suffix = Convert.ToHexString(hash.AsSpan(0, HashHexLength / 2)).ToLowerInvariant();
        var name = Prefix + suffix;
        if (!NamePattern.IsMatch(name))
        {
            throw new InvalidOperationException("Derived pipe name does not match the v1 pattern.");
        }

        return name;
    }

    /// <summary>Returns whether <paramref name="pipeName"/> matches the v1 pipe name pattern.</summary>
    public static bool IsValid(string? pipeName) => pipeName is not null && NamePattern.IsMatch(pipeName);
}

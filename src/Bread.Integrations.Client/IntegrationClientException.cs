namespace Bread.Integrations.Client;

/// <summary>
/// Error raised by <see cref="BreadIntegrationClient"/>. <see cref="ErrorCode"/> is either a
/// protocol <c>error</c> code (see <c>Bread.Integrations.Protocol.ErrorCodes</c>), an approval
/// denial reason, or one of the client-side codes <c>not-approved</c>, <c>invalid-state</c>,
/// <c>capability-required</c>, <c>timeout</c> and <c>disconnected</c>.
/// </summary>
public sealed class IntegrationClientException : Exception
{
    public IntegrationClientException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = string.IsNullOrEmpty(errorCode) ? "internal-error" : errorCode;
    }

    /// <summary>Gets the machine-readable error code.</summary>
    public string ErrorCode { get; }
}

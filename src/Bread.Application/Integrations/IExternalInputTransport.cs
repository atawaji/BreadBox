namespace Bread.Application.Integrations;

/// <summary>
/// Accepts local integration client connections and hands each one to the bridge.
/// Implementations own the pipe listener; the bridge owns the protocol.
/// </summary>
public interface IExternalInputTransport
{
    /// <summary>Gets the pipe name the transport listens on.</summary>
    string PipeName { get; }

    /// <summary>
    /// Raised when the listener fails after a successful start (for example it cannot be
    /// re-created after a client vanished) and the transport has stopped accepting new
    /// connections. The transport's <see cref="StartAsync"/> may be called again afterwards.
    /// Handlers run on a transport thread; observers should hand off and return quickly.
    /// </summary>
    event Action<Exception>? Faulted;

    /// <summary>
    /// Starts accepting connections and invokes <paramref name="onConnection"/> once per
    /// accepted connection. The callback runs on its own task and must not throw for
    /// ordinary client errors. Throws when the listener cannot be created (for example the
    /// pipe name is already in use), so callers can surface the failure.
    /// </summary>
    Task StartAsync(
        Func<IExternalInputConnection, CancellationToken, Task> onConnection,
        CancellationToken cancellationToken);

    /// <summary>Stops accepting, closes every active connection and completes bounded.</summary>
    Task StopAsync();
}

/// <summary>One accepted client connection: newline-delimited UTF-8 lines in both directions.</summary>
public interface IExternalInputConnection : IAsyncDisposable
{
    /// <summary>
    /// Reads one line terminated by <c>\n</c>, stripping one trailing <c>\r</c>. Returns null on
    /// end of stream (any unterminated partial line is discarded). Throws
    /// <see cref="IntegrationLineTooLargeException"/> when the line exceeds
    /// <paramref name="maxBytes"/> bytes after stripping an optional trailing <c>\r</c>, and
    /// <see cref="InvalidDataException"/> when the bytes are not strict UTF-8.
    /// </summary>
    Task<string?> ReadLineAsync(int maxBytes, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="line"/> followed by <c>\n</c> as UTF-8 without BOM. Writes are
    /// serialised per connection; a write that exceeds <c>IntegrationProtocol.WriteTimeout</c>
    /// throws <see cref="TimeoutException"/>.
    /// </summary>
    Task WriteLineAsync(string line, CancellationToken cancellationToken);

    /// <summary>Non-PII diagnostic label for logs, for example <c>pipe</c>.</summary>
    string RemoteLabel { get; }

    /// <summary>
    /// Identity of the executable on the client end of the connection, captured by the
    /// transport before the connection is handed to the bridge, or null when it could not be
    /// resolved. The bridge fails closed on <c>hello</c> with <c>identity-unavailable</c> when
    /// this is null, and binds grants to this identity. Must be stable for the connection.
    /// </summary>
    IntegrationClientIdentity? ClientIdentity { get; }
}

/// <summary>
/// Raised by <see cref="IExternalInputConnection.ReadLineAsync"/> when a line exceeds the
/// caller's byte budget before its newline terminator. The bridge answers
/// <c>error frame-too-large</c> and closes the connection. Derives from
/// <see cref="IOException"/> because <see cref="InvalidDataException"/> is sealed.
/// </summary>
public sealed class IntegrationLineTooLargeException : IOException
{
    /// <summary>Creates the exception for a line that exceeded <paramref name="maxBytes"/>.</summary>
    public IntegrationLineTooLargeException(int maxBytes)
        : this(maxBytes, $"line exceeds {maxBytes} bytes.")
    {
    }

    /// <summary>Creates the exception with an explicit message.</summary>
    public IntegrationLineTooLargeException(int maxBytes, string message)
        : base(message)
    {
        MaxBytes = maxBytes;
    }

    /// <summary>Creates the exception with an explicit message and inner cause.</summary>
    public IntegrationLineTooLargeException(int maxBytes, string message, Exception innerException)
        : base(message, innerException)
    {
        MaxBytes = maxBytes;
    }

    /// <summary>Gets the byte budget the line exceeded.</summary>
    public int MaxBytes { get; }
}

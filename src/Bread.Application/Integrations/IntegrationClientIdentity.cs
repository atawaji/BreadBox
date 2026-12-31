namespace Bread.Application.Integrations;

/// <summary>
/// Identity of the executable that owns an integration connection: its normalized full image
/// path, the SHA-256 digest of the image file and the image size in bytes. Persisted grants are
/// bound to this identity so a different program that presents the same client id cannot
/// inherit an approval. Instances are validated by <see cref="TryCreate"/>.
/// </summary>
public sealed record IntegrationClientIdentity
{
    /// <summary>Longest executable path accepted, in characters.</summary>
    public const int MaxExecutablePathLength = 1024;

    /// <summary>Largest executable image hashed for an identity, in bytes.</summary>
    public const long MaxExecutableSizeBytes = 512L * 1024 * 1024;

    /// <summary>Length of a SHA-256 digest as hex characters.</summary>
    public const int Sha256HexLength = 64;

    private IntegrationClientIdentity(string executablePath, string executableSha256, long executableSizeBytes)
    {
        ExecutablePath = executablePath;
        ExecutableSha256 = executableSha256;
        ExecutableSizeBytes = executableSizeBytes;
    }

    /// <summary>Gets the normalized full path of the executable image.</summary>
    public string ExecutablePath { get; }

    /// <summary>Gets the lowercase hex SHA-256 digest of the executable image.</summary>
    public string ExecutableSha256 { get; }

    /// <summary>Gets the executable image size in bytes.</summary>
    public long ExecutableSizeBytes { get; }

    /// <summary>Gets the file name portion of <see cref="ExecutablePath"/>.</summary>
    public string ExecutableFileName => Path.GetFileName(ExecutablePath);

    /// <summary>
    /// Creates a validated identity, or returns null when any field is missing or invalid. The
    /// path is normalized to a full path and the digest is lowercased.
    /// </summary>
    public static IntegrationClientIdentity? TryCreate(
        string? executablePath,
        string? executableSha256,
        long executableSizeBytes)
    {
        if (string.IsNullOrWhiteSpace(executablePath)
            || executablePath.Length > MaxExecutablePathLength)
        {
            return null;
        }

        foreach (var ch in executablePath)
        {
            if (char.IsControl(ch))
            {
                return null;
            }
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(executablePath.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        if (fullPath.Length > MaxExecutablePathLength || !Path.IsPathFullyQualified(fullPath))
        {
            return null;
        }

        if (!IsSha256Hex(executableSha256))
        {
            return null;
        }

        if (executableSizeBytes <= 0 || executableSizeBytes > MaxExecutableSizeBytes)
        {
            return null;
        }

        return new IntegrationClientIdentity(fullPath, executableSha256!.ToLowerInvariant(), executableSizeBytes);
    }

    /// <summary>
    /// Returns whether <paramref name="other"/> names the same executable: equal path
    /// (case-insensitive), equal SHA-256 digest and equal size.
    /// </summary>
    public bool Matches(IntegrationClientIdentity? other)
    {
        return other is not null
            && ExecutableSizeBytes == other.ExecutableSizeBytes
            && string.Equals(ExecutablePath, other.ExecutablePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(ExecutableSha256, other.ExecutableSha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Formats the identity for diagnostics and user-facing approval text.</summary>
    public override string ToString() => ExecutableFileName;

    private static bool IsSha256Hex(string? value)
    {
        if (value is null || value.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (var ch in value)
        {
            var isHex = (ch >= '0' && ch <= '9')
                || (ch >= 'a' && ch <= 'f')
                || (ch >= 'A' && ch <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}

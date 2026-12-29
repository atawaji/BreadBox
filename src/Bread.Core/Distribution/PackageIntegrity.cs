namespace Bread.Core.Distribution;

using System.Security.Cryptography;
using System.Text;

/// <summary>SHA-256 helpers for packages and installed-file verification.</summary>
public static class PackageIntegrity
{
    public const int Sha256HexLength = 64;
    private const string Sha256Prefix = "sha256:";

    /// <summary>
    /// Normalizes a SHA-256 value to 64 lowercase hex characters. Accepts an optional
    /// <c>sha256:</c> prefix (GitHub asset digests). Returns an empty string for anything
    /// that is not a complete SHA-256 digest.
    /// </summary>
    public static string NormalizeSha256(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var candidate = value.Trim();
        if (candidate.StartsWith(Sha256Prefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate[Sha256Prefix.Length..].Trim();
        }

        if (candidate.Length != Sha256HexLength)
        {
            return string.Empty;
        }

        foreach (var character in candidate)
        {
            if (!Uri.IsHexDigit(character))
            {
                return string.Empty;
            }
        }

        return candidate.ToLowerInvariant();
    }

    public static bool IsValidSha256(string? value) => NormalizeSha256(value).Length == Sha256HexLength;

    public static string ComputeSha256(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string ComputeFileSha256(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var stream = File.OpenRead(filePath);
        return ComputeSha256(stream);
    }

    public static bool FixedTimeEqualsSha256(string? expected, string? actual)
    {
        var left = NormalizeSha256(expected);
        var right = NormalizeSha256(actual);
        if (left.Length != Sha256HexLength || right.Length != Sha256HexLength)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(left),
            Encoding.ASCII.GetBytes(right));
    }

    public static bool VerifyFileSha256(string filePath, string? expectedSha256)
    {
        var expected = NormalizeSha256(expectedSha256);
        if (expected.Length != Sha256HexLength || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return false;
        }

        return FixedTimeEqualsSha256(expected, ComputeFileSha256(filePath));
    }
}

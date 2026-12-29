namespace Bread.Core.Distribution;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>One installed program file recorded in the install manifest.</summary>
public sealed class InstalledFile
{
    /// <summary>Path relative to the install directory, using forward slashes.</summary>
    public string RelativePath { get; set; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;

    public long SizeBytes { get; set; }
}

/// <summary>
/// Manifest describing exactly which program files an installation owns. It is the source of
/// truth for verification, upgrade cleanup and uninstall; configuration under the data
/// directory is never listed here and is never touched by uninstall.
/// </summary>
public sealed class InstallManifest
{
    public const int CurrentSchemaVersion = 1;
    public const string ProductName = "Bread";

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public string Product { get; set; } = ProductName;

    public string Version { get; set; } = string.Empty;

    public string Channel { get; set; } = UpdateChannels.StableName;

    public string InstallDirectory { get; set; } = string.Empty;

    /// <summary>Version backed up under <c>.rollback/previous</c> for a single-level rollback.</summary>
    public string? PreviousVersion { get; set; }

    public DateTimeOffset InstalledUtc { get; set; }

    public string ReleaseNotes { get; set; } = string.Empty;

    public string ReleaseUrl { get; set; } = string.Empty;

    public List<InstalledFile> Files { get; set; } = new();
}

/// <summary>One entry of the install/upgrade/rollback history kept beside the manifest.</summary>
public sealed record InstallHistoryEntry(
    DateTimeOffset TimestampUtc,
    string Action,
    string? FromVersion,
    string? ToVersion,
    string Channel,
    string Detail);

/// <summary>Action names recorded in <see cref="InstallHistoryEntry.Action"/>.</summary>
public static class InstallActions
{
    public const string Install = "install";
    public const string Upgrade = "upgrade";
    public const string Rollback = "rollback";
    public const string Uninstall = "uninstall";
}

/// <summary>
/// Reads and writes the install manifest, history and rollback metadata under an install
/// directory. Writes go through a temp file and atomic replace so a torn write cannot leave
/// a half-written manifest.
/// </summary>
public sealed class InstallStateStore
{
    public const string ManifestFileName = "install-manifest.json";
    public const string HistoryFileName = "install-history.json";
    public const string RollbackDirectoryName = ".rollback";
    public const string RollbackPreviousDirectoryName = "previous";
    public const string RollbackPreviousManifestFileName = "previous-manifest.json";
    public const int MaxHistoryEntries = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public InstallStateStore(string installDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        InstallDirectory = Path.GetFullPath(installDirectory);
    }

    public string InstallDirectory { get; }

    public string ManifestPath => Path.Combine(InstallDirectory, ManifestFileName);

    public string HistoryPath => Path.Combine(InstallDirectory, HistoryFileName);

    public string RollbackDirectory => Path.Combine(InstallDirectory, RollbackDirectoryName);

    public string RollbackPreviousDirectory => Path.Combine(RollbackDirectory, RollbackPreviousDirectoryName);

    public string RollbackPreviousManifestPath =>
        Path.Combine(RollbackDirectory, RollbackPreviousManifestFileName);

    public bool HasRollbackAssets =>
        File.Exists(RollbackPreviousManifestPath) && Directory.Exists(RollbackPreviousDirectory);

    public InstallManifest? TryLoadManifest(out string? error)
    {
        error = null;
        if (!File.Exists(ManifestPath))
        {
            return null;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<InstallManifest>(
                File.ReadAllText(ManifestPath),
                JsonOptions);
            if (manifest is null)
            {
                error = "Installation manifest is empty.";
                return null;
            }

            error = ValidateManifest(manifest);
            return error is null ? manifest : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            error = $"Installation manifest could not be read: {exception.Message}";
            return null;
        }
    }

    public void SaveManifest(InstallManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var validation = ValidateManifest(manifest);
        if (validation is not null)
        {
            throw new InvalidDataException(validation);
        }

        Directory.CreateDirectory(InstallDirectory);
        WriteAtomic(ManifestPath, JsonSerializer.Serialize(manifest, JsonOptions));
    }

    public InstallManifest? TryLoadPreviousManifest(out string? error)
    {
        error = null;
        if (!File.Exists(RollbackPreviousManifestPath))
        {
            return null;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<InstallManifest>(
                File.ReadAllText(RollbackPreviousManifestPath),
                JsonOptions);
            if (manifest is null)
            {
                error = "Rollback manifest is empty.";
                return null;
            }

            error = ValidateManifest(manifest);
            return error is null ? manifest : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            error = $"Rollback manifest could not be read: {exception.Message}";
            return null;
        }
    }

    public void SavePreviousManifest(InstallManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var validation = ValidateManifest(manifest);
        if (validation is not null)
        {
            throw new InvalidDataException(validation);
        }

        Directory.CreateDirectory(RollbackDirectory);
        WriteAtomic(RollbackPreviousManifestPath, JsonSerializer.Serialize(manifest, JsonOptions));
    }

    public IReadOnlyList<InstallHistoryEntry> LoadHistory()
    {
        if (!File.Exists(HistoryPath))
        {
            return Array.Empty<InstallHistoryEntry>();
        }

        try
        {
            var entries = JsonSerializer.Deserialize<List<InstallHistoryEntry>>(
                File.ReadAllText(HistoryPath),
                JsonOptions);
            return entries ?? new List<InstallHistoryEntry>();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return Array.Empty<InstallHistoryEntry>();
        }
    }

    public void AppendHistory(InstallHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var entries = LoadHistory().ToList();
        entries.Add(entry);
        if (entries.Count > MaxHistoryEntries)
        {
            entries.RemoveRange(0, entries.Count - MaxHistoryEntries);
        }

        Directory.CreateDirectory(InstallDirectory);
        WriteAtomic(HistoryPath, JsonSerializer.Serialize(entries, JsonOptions));
    }

    public void DeleteManifest()
    {
        TryDeleteFile(ManifestPath);
    }

    public void DeleteHistory()
    {
        TryDeleteFile(HistoryPath);
    }

    /// <summary>
    /// Validates the manifest shape and every relative file path. Returns null when valid.
    /// </summary>
    public static string? ValidateManifest(InstallManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.SchemaVersion != InstallManifest.CurrentSchemaVersion)
        {
            return $"Unsupported install manifest schema version {manifest.SchemaVersion}; expected {InstallManifest.CurrentSchemaVersion}.";
        }

        if (!string.Equals(manifest.Product, InstallManifest.ProductName, StringComparison.Ordinal))
        {
            return $"Install manifest product '{manifest.Product}' is not {InstallManifest.ProductName}.";
        }

        if (!SemanticVersion.TryParse(manifest.Version, out _))
        {
            return $"Install manifest version '{manifest.Version}' is not a valid semantic version.";
        }

        if (!UpdateChannels.TryParse(manifest.Channel, out _))
        {
            return $"Install manifest channel '{manifest.Channel}' is not recognized.";
        }

        if (manifest.Files is null)
        {
            return "Install manifest has no file list.";
        }

        if (manifest.Files.Count == 0)
        {
            return "Install manifest file list is empty.";
        }

        if (manifest.Files.Count > PackageExtractor.MaxEntries)
        {
            return $"Install manifest lists more than {PackageExtractor.MaxEntries} files.";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (file is null)
            {
                return "Install manifest contains a null file entry.";
            }

            var path = NormalizeRelativePath(file.RelativePath);
            if (path is null)
            {
                return $"Install manifest path '{file.RelativePath}' is not a safe relative path.";
            }

            if (IsReservedRelativePath(path))
            {
                return $"Install manifest path '{file.RelativePath}' uses a reserved name.";
            }

            if (!seen.Add(path))
            {
                return $"Install manifest lists '{file.RelativePath}' more than once.";
            }

            if (!PackageIntegrity.IsValidSha256(file.Sha256))
            {
                return $"Install manifest hash for '{file.RelativePath}' is not a valid SHA-256 digest.";
            }

            if (file.SizeBytes < 0)
            {
                return $"Install manifest size for '{file.RelativePath}' is negative.";
            }
        }

        return null;
    }

    /// <summary>Converts a stored relative path into a normalized forward-slash path, or null when unsafe.</summary>
    public static string? NormalizeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        var normalized = relativePath.Replace('\\', '/').Trim();
        if (normalized.StartsWith('/') || normalized.Contains(':'))
        {
            return null;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        foreach (var segment in segments)
        {
            if (segment is "." or ".." || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return null;
            }
        }

        return string.Join('/', segments);
    }

    public static string ResolveRelativePath(string installDirectory, string relativePath)
    {
        var normalized = NormalizeRelativePath(relativePath)
            ?? throw new InvalidDataException($"Unsafe relative path '{relativePath}'.");
        return Path.Combine(installDirectory, normalized.Replace('/', Path.DirectorySeparatorChar));
    }

    private static bool IsReservedRelativePath(string normalizedPath)
    {
        var firstSegment = normalizedPath.Split('/')[0];
        return string.Equals(firstSegment, ManifestFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(firstSegment, HistoryFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(firstSegment, RollbackDirectoryName, StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteAtomic(string path, string content)
    {
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; callers report remaining files.
        }
    }
}

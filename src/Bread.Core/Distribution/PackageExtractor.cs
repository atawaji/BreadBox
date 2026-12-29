namespace Bread.Core.Distribution;

using System.IO.Compression;

/// <summary>Outcome of extracting a Bread package archive into a fresh directory.</summary>
public sealed record PackageExtractionResult(
    bool Success,
    string? ExtractedRoot,
    int FileCount,
    long TotalBytes,
    string? Error)
{
    public static PackageExtractionResult Fail(string error) =>
        new(false, null, 0, 0, error);
}

/// <summary>
/// Safely extracts a Bread zip package into an empty staging directory. Rejects rooted paths,
/// parent traversal, symlink entries, oversized entries and oversized archives; every path
/// is checked against the destination root before a byte is written.
/// </summary>
public static class PackageExtractor
{
    public const int MaxEntries = 20000;
    public const long MaxTotalBytes = 1024L * 1024 * 1024;
    public const long MaxEntryBytes = 512L * 1024 * 1024;
    public const string RequiredExecutable = "Bread.exe";

    public static PackageExtractionResult Extract(
        string zipPath,
        string destinationDirectory,
        string? requiredExecutable = RequiredExecutable)
    {
        if (string.IsNullOrWhiteSpace(zipPath))
        {
            return PackageExtractionResult.Fail("Package path is empty.");
        }

        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            return PackageExtractionResult.Fail("Extraction directory is empty.");
        }

        string fullZip;
        string destinationRoot;
        try
        {
            fullZip = Path.GetFullPath(zipPath);
            destinationRoot = Path.GetFullPath(destinationDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return PackageExtractionResult.Fail($"Package or extraction path is invalid: {exception.Message}");
        }

        if (!File.Exists(fullZip))
        {
            return PackageExtractionResult.Fail($"Package '{fullZip}' does not exist.");
        }

        if (Directory.Exists(destinationRoot) || File.Exists(destinationRoot))
        {
            return PackageExtractionResult.Fail($"Extraction directory '{destinationRoot}' already exists.");
        }

        var fileCount = 0;
        long totalBytes = 0;
        try
        {
            Directory.CreateDirectory(destinationRoot);
            var prefix = destinationRoot.EndsWith(Path.DirectorySeparatorChar)
                ? destinationRoot
                : destinationRoot + Path.DirectorySeparatorChar;

            using (var archive = ZipFile.OpenRead(fullZip))
            {
                if (archive.Entries.Count > MaxEntries)
                {
                    throw new InvalidDataException($"Package contains more than {MaxEntries} entries.");
                }

                foreach (var entry in archive.Entries)
                {
                    var normalized = entry.FullName.Replace('\\', '/');
                    if (normalized.Length == 0)
                    {
                        continue;
                    }

                    if (normalized.StartsWith('/') || normalized.Contains(':') || Path.IsPathRooted(normalized))
                    {
                        throw new InvalidDataException($"Package entry '{entry.FullName}' uses a rooted path.");
                    }

                    var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (segments.Length == 0)
                    {
                        continue;
                    }

                    foreach (var segment in segments)
                    {
                        if (segment is "." or "..")
                        {
                            throw new InvalidDataException($"Package entry '{entry.FullName}' escapes the extraction directory.");
                        }
                    }

                    if (IsSymlink(entry))
                    {
                        throw new InvalidDataException($"Package entry '{entry.FullName}' is a symbolic link.");
                    }

                    var target = Path.GetFullPath(Path.Combine(destinationRoot, Path.Combine(segments)));
                    if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"Package entry '{entry.FullName}' escapes the extraction directory.");
                    }

                    if (normalized.EndsWith('/'))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }

                    if (entry.Length > MaxEntryBytes)
                    {
                        throw new InvalidDataException(
                            $"Package entry '{entry.FullName}' exceeds the {MaxEntryBytes} byte entry limit.");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    long entryBytes = 0;
                    using (var input = entry.Open())
                    using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            entryBytes += read;
                            totalBytes += read;
                            if (entryBytes > MaxEntryBytes || totalBytes > MaxTotalBytes)
                            {
                                throw new InvalidDataException(
                                    $"Package exceeds the {MaxTotalBytes} byte extraction limit.");
                            }

                            output.Write(buffer, 0, read);
                        }
                    }

                    fileCount++;
                }
            }

            if (string.IsNullOrWhiteSpace(requiredExecutable))
            {
                return new PackageExtractionResult(true, destinationRoot, fileCount, totalBytes, null);
            }

            if (File.Exists(Path.Combine(destinationRoot, requiredExecutable)))
            {
                return new PackageExtractionResult(true, destinationRoot, fileCount, totalBytes, null);
            }

            var topDirectories = Directory.GetDirectories(destinationRoot);
            var topFiles = Directory.GetFiles(destinationRoot);
            if (topDirectories.Length == 1
                && topFiles.Length == 0
                && File.Exists(Path.Combine(topDirectories[0], requiredExecutable)))
            {
                return new PackageExtractionResult(true, topDirectories[0], fileCount, totalBytes, null);
            }

            throw new InvalidDataException(
                $"Package does not contain {requiredExecutable} at its root or inside a single top-level folder.");
        }
        catch (InvalidDataException exception)
        {
            TryDeleteDirectory(destinationRoot);
            return PackageExtractionResult.Fail(exception.Message);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            TryDeleteDirectory(destinationRoot);
            return PackageExtractionResult.Fail($"Package could not be extracted: {exception.Message}");
        }
    }

    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of staging directories.
        }
    }

    private static bool IsSymlink(ZipArchiveEntry entry)
    {
        var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
        return unixMode == 0xA000;
    }
}

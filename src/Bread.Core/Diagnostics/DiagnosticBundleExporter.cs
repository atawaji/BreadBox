namespace Bread.Core.Diagnostics;

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Summary of one exported diagnostic bundle.</summary>
public sealed record DiagnosticBundleExportResult(
    string Path,
    long SizeBytes,
    int EntryCount,
    int EventCount,
    int ErrorCount,
    bool WasRedacted);

/// <summary>
/// Writes a diagnostics snapshot as a zip bundle containing a manifest, the structured
/// snapshot, the recorded events and a plain-text error log. The snapshot arrives already
/// redacted by <see cref="DiagnosticRecorder"/> and the laboratory service; the exporter
/// adds a manifest that records the redaction and recording state so a bundle can never be
/// mistaken for a raw capture.
/// </summary>
public static class DiagnosticBundleExporter
{
    public const string ManifestEntry = "manifest.json";
    public const string SnapshotEntry = "snapshot.json";
    public const string EventsEntry = "events.json";
    public const string ErrorsEntry = "errors.txt";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Builds the JSON manifest for a snapshot.</summary>
    public static string BuildManifestJson(DiagnosticsLabSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var manifest = new
        {
            schema = "bread-diagnostics-bundle",
            schemaVersion = 1,
            generatedUtc = snapshot.CapturedUtc,
            appVersion = snapshot.AppVersion,
            developerMode = snapshot.DeveloperMode,
            redacted = true,
            redaction = "User profile paths and names replaced; device instance paths replaced with stable hashes.",
            recording = new
            {
                wasRecording = snapshot.Recording.IsRecording,
                events = snapshot.Recording.Events.Count,
                queueSamples = snapshot.Recording.QueueSamples.Count,
                latencySamples = snapshot.Recording.LatencySamples.Count,
                macroHistory = snapshot.Recording.MacroHistory.Count,
                profileSwitches = snapshot.Recording.ProfileSwitchHistory.Count,
                eventCapacity = snapshot.Recording.EventCapacity,
                sampleCapacity = snapshot.Recording.SampleCapacity,
                historyCapacity = snapshot.Recording.HistoryCapacity,
            },
            errorCount = snapshot.Errors.Count,
        };
        return JsonSerializer.Serialize(manifest, JsonOptions);
    }

    /// <summary>Builds the plain-text error history entry.</summary>
    public static string BuildErrorsText(DiagnosticsLabSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var builder = new StringBuilder();
        foreach (var entry in snapshot.Errors)
        {
            builder.Append(entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff"))
                .Append(" [")
                .Append(entry.IsError ? "Error" : "Warning")
                .Append("] ")
                .Append(entry.Source)
                .Append(": ")
                .AppendLine(entry.Message);
        }

        return builder.ToString();
    }

    /// <summary>Writes the bundle atomically (temp file then move) and returns its summary.</summary>
    public static DiagnosticBundleExportResult Export(DiagnosticsLabSnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("An export path is required.", nameof(path));
        }

        var fullPath = System.IO.Path.GetFullPath(path);
        var directory = System.IO.Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullPath + ".tmp";
        var entries = 0;

        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
        {
            WriteEntry(archive, ManifestEntry, BuildManifestJson(snapshot));
            entries++;
            WriteEntry(archive, SnapshotEntry, JsonSerializer.Serialize(snapshot, JsonOptions));
            entries++;
            WriteEntry(archive, EventsEntry, JsonSerializer.Serialize(snapshot.Recording.Events, JsonOptions));
            entries++;
            WriteEntry(archive, ErrorsEntry, BuildErrorsText(snapshot));
            entries++;
        }

        File.Move(tempPath, fullPath, overwrite: true);
        return new DiagnosticBundleExportResult(
            fullPath,
            new FileInfo(fullPath).Length,
            entries,
            snapshot.Recording.Events.Count,
            snapshot.Errors.Count,
            WasRedacted: true);
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}

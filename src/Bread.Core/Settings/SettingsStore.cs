namespace Bread.Core.Settings;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as versioned JSON with the same atomic
/// temp-file replace and <c>.bak</c> recovery contract as the other Bread stores. Invalid
/// documents fail closed and recover from the backup when it is valid; otherwise defaults
/// are returned and the caller can inspect <see cref="LastLoadError"/>.
/// </summary>
public sealed class SettingsStore
{
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public SettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>Gets whether the last load recovered from the <c>.bak</c> backup.</summary>
    public bool LastLoadRecoveredFromBackup { get; private set; }

    /// <summary>Gets the load error, if the last load fell back to defaults or backup.</summary>
    public string? LastLoadError { get; private set; }

    public static string GetBackupPath(string path) => path + ".bak";

    public AppSettings Load()
    {
        LastLoadRecoveredFromBackup = false;
        LastLoadError = null;
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            return ParseStored(File.ReadAllText(FilePath));
        }
        catch (Exception mainError) when (mainError is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            var backupPath = GetBackupPath(FilePath);
            if (File.Exists(backupPath))
            {
                try
                {
                    var recovered = ParseStored(File.ReadAllText(backupPath));
                    LastLoadRecoveredFromBackup = true;
                    LastLoadError = $"Settings recovered from backup: {mainError.Message}";
                    return recovered;
                }
                catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    LastLoadError = $"Settings and backup are unreadable; defaults loaded. {backupError.Message}";
                    return new AppSettings();
                }
            }

            LastLoadError = $"Settings are unreadable; defaults loaded. {mainError.Message}";
            return new AppSettings();
        }
    }

    /// <summary>Validates and atomically saves settings, keeping the previous file as .bak.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidDataException("Settings are invalid: " + string.Join(" ", errors));
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tempPath = FilePath + ".tmp";
        var backupPath = GetBackupPath(FilePath);
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            writer.Write(json);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(FilePath))
        {
            File.Copy(FilePath, backupPath, overwrite: true);
        }

        File.Move(tempPath, FilePath, overwrite: true);
    }

    private static AppSettings ParseStored(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
            ?? throw new InvalidDataException("Settings document is empty.");
        var errors = settings.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(" ", errors));
        }

        settings.Normalize();
        return settings;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

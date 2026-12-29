namespace Bread.Core.Macros;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bread.Core.Domain;

/// <summary>The persisted macro library document.</summary>
public sealed class MacroLibraryDocument
{
    public int SchemaVersion { get; set; } = MacroLibraryStore.CurrentSchemaVersion;

    public List<MacroDefinition> Macros { get; set; } = new();
}

/// <summary>
/// Loads and saves macro libraries as versioned JSON. Saves are atomic and retain the
/// previous file as a <c>.bak</c> backup; a corrupt main file is recovered from a valid backup
/// on load. Every macro is validated on save and on load (fail closed).
/// </summary>
public sealed class MacroLibraryStore
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "macros.json";

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public MacroLibraryStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A macro library path is required.", nameof(filePath));
        }

        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>Gets whether the last load recovered from the <c>.bak</c> backup.</summary>
    public bool LastLoadRecoveredFromBackup { get; private set; }

    public static string GetBackupPath(string path) => path + ".bak";

    /// <summary>
    /// Loads the library document. A missing file yields an empty document at the current
    /// schema version. A corrupt main file is recovered from a valid backup.
    /// </summary>
    public MacroLibraryDocument LoadDocument()
    {
        LastLoadRecoveredFromBackup = false;
        if (!File.Exists(FilePath))
        {
            return new MacroLibraryDocument();
        }

        try
        {
            return ParseStoredDocument(File.ReadAllText(FilePath));
        }
        catch (Exception mainError) when (mainError is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            var backupPath = GetBackupPath(FilePath);
            if (!File.Exists(backupPath))
            {
                throw;
            }

            try
            {
                var recovered = ParseStoredDocument(File.ReadAllText(backupPath));
                LastLoadRecoveredFromBackup = true;
                return recovered;
            }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                throw new InvalidOperationException(
                    $"Macro library is unreadable and the backup is invalid: {mainError.Message}",
                    new AggregateException(mainError, backupError));
            }
        }
    }

    /// <summary>
    /// Validates and saves the document using an atomic temp-file replace, keeping the
    /// previous file as the <c>.bak</c> backup.
    /// </summary>
    public void SaveDocument(MacroLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = ValidateDocument(document);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Macro library is invalid: {string.Join("; ", errors)}");
        }

        var fullPath = Path.GetFullPath(FilePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = ToJson(document);
        if (File.Exists(fullPath))
        {
            TryCreateBackupCore(fullPath, GetBackupPath(fullPath));
        }

        var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    /// <summary>Copies the current main file to the <c>.bak</c> backup path when it exists.</summary>
    public bool TryCreateBackup() => TryCreateBackupCore(FilePath, GetBackupPath(FilePath));

    /// <summary>Returns the validation errors for a library document, including duplicate ids.</summary>
    public static IReadOnlyList<string> ValidateDocument(MacroLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var macro in document.Macros ?? new List<MacroDefinition>())
        {
            if (macro is null)
            {
                errors.Add("A macro entry is missing.");
                continue;
            }

            foreach (var error in macro.Validate())
            {
                errors.Add($"Macro '{macro.Name ?? macro.Id}': {error}");
            }

            if (!string.IsNullOrWhiteSpace(macro.Id) && !ids.Add(macro.Id.Trim()))
            {
                errors.Add($"Duplicate macro id '{macro.Id}'.");
            }
        }

        return errors;
    }

    public static string ToJson(MacroLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var dto = new MacroLibraryDto
        {
            SchemaVersion = CurrentSchemaVersion,
            Macros = (document.Macros ?? new List<MacroDefinition>())
                .Where(macro => macro is not null)
                .Select(MacroDto.FromModel)
                .ToList(),
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    public static MacroLibraryDocument FromJsonDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Macro library file is empty.");
        }

        var dto = JsonSerializer.Deserialize<MacroLibraryDto>(json, JsonOptions)
            ?? throw new InvalidDataException("Macro library JSON is empty or invalid.");

        var documentSchema = dto.SchemaVersion > 0 ? dto.SchemaVersion : 1;
        if (documentSchema > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Macro library uses schema version {documentSchema}, but this build supports up to version {CurrentSchemaVersion}. " +
                "Update Bread or restore a backup of the file.");
        }

        var document = new MacroLibraryDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Macros = (dto.Macros ?? new List<MacroDto>())
                .Where(macro => macro is not null)
                .Select(macro => macro!.ToModel())
                .ToList(),
        };

        var errors = ValidateDocument(document);
        if (errors.Count > 0)
        {
            throw new InvalidDataException($"Macro library is invalid: {string.Join("; ", errors)}");
        }

        return document;
    }

    private static MacroLibraryDocument ParseStoredDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Macro library file is empty.");
        }

        return FromJsonDocument(json);
    }

    private static bool TryCreateBackupCore(string sourcePath, string backupPath)
    {
        if (!File.Exists(sourcePath))
        {
            return false;
        }

        var backupDirectory = Path.GetDirectoryName(Path.GetFullPath(backupPath));
        if (!string.IsNullOrEmpty(backupDirectory))
        {
            Directory.CreateDirectory(backupDirectory);
        }

        var tempPath = backupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(sourcePath, tempPath, overwrite: true);
            File.Move(tempPath, backupPath, overwrite: true);
            return true;
        }
        catch (IOException)
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            return false;
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class MacroLibraryDto
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public List<MacroDto>? Macros { get; set; }
    }

    private sealed class MacroDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public List<StepDto>? Steps { get; set; }
        public int RepeatCount { get; set; } = 1;
        public int MaxRepetitions { get; set; } = 10;
        public string? ProfileId { get; set; }
        public uint SlotNumber { get; set; }
        public InputKey TriggerKey { get; set; }
        public MacroTriggerMode TriggerMode { get; set; }

        public static MacroDto FromModel(MacroDefinition definition) => new()
        {
            Id = definition.Id,
            Name = definition.Name,
            Steps = (definition.Steps ?? new List<MacroStep>())
                .Where(step => step is not null)
                .Select(StepDto.FromModel)
                .ToList(),
            RepeatCount = definition.RepeatCount,
            MaxRepetitions = definition.MaxRepetitions,
            ProfileId = string.IsNullOrWhiteSpace(definition.ProfileId) ? null : definition.ProfileId,
            SlotNumber = definition.SlotNumber,
            TriggerKey = definition.TriggerKey,
            TriggerMode = definition.TriggerMode,
        };

        public MacroDefinition ToModel() => new()
        {
            Id = Id ?? string.Empty,
            Name = Name ?? string.Empty,
            Steps = Steps is null
                ? new List<MacroStep>()
                : Steps.Where(step => step is not null).Select(step => step.ToModel()).ToList(),
            RepeatCount = RepeatCount,
            MaxRepetitions = MaxRepetitions,
            ProfileId = string.IsNullOrWhiteSpace(ProfileId) ? null : ProfileId.Trim(),
            SlotNumber = SlotNumber,
            TriggerKey = TriggerKey,
            TriggerMode = TriggerMode,
        };
    }

    private sealed class StepDto
    {
        public string? Id { get; set; }
        public MacroStepKind Kind { get; set; }
        public InputKey Key { get; set; }
        public double DurationMs { get; set; }
        public double DelayMs { get; set; }
        public double DeltaX { get; set; }
        public double DeltaY { get; set; }

        public static StepDto FromModel(MacroStep step) => new()
        {
            Id = step.Id,
            Kind = step.Kind,
            Key = step.Key,
            DurationMs = step.DurationMs,
            DelayMs = step.DelayMs,
            DeltaX = step.DeltaX,
            DeltaY = step.DeltaY,
        };

        public MacroStep ToModel() => new()
        {
            Id = Id ?? MacroStep.NewId(),
            Kind = Kind,
            Key = Key,
            DurationMs = DurationMs,
            DelayMs = DelayMs,
            DeltaX = DeltaX,
            DeltaY = DeltaY,
        };
    }
}

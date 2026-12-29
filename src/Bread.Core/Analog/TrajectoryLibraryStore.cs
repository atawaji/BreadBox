namespace Bread.Core.Analog;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bread.Core.Domain;

/// <summary>The persisted trajectory library document.</summary>
public sealed class TrajectoryLibraryDocument
{
    public int SchemaVersion { get; set; } = TrajectoryLibraryStore.CurrentSchemaVersion;

    public List<AnalogTrajectoryDefinition> Trajectories { get; set; } = new();
}

/// <summary>
/// Loads and saves trajectory libraries as versioned JSON. Saves are atomic and retain the
/// previous file as a <c>.bak</c> backup; a corrupt main file is recovered from a valid backup
/// on load. Every trajectory is validated on save and on load (fail closed).
/// </summary>
public sealed class TrajectoryLibraryStore
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "trajectories.json";

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public TrajectoryLibraryStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A trajectory library path is required.", nameof(filePath));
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
    public TrajectoryLibraryDocument LoadDocument()
    {
        LastLoadRecoveredFromBackup = false;
        if (!File.Exists(FilePath))
        {
            return new TrajectoryLibraryDocument();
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
                    $"Trajectory library is unreadable and the backup is invalid: {mainError.Message}",
                    new AggregateException(mainError, backupError));
            }
        }
    }

    /// <summary>
    /// Validates and saves the document using an atomic temp-file replace, keeping the
    /// previous file as the <c>.bak</c> backup.
    /// </summary>
    public void SaveDocument(TrajectoryLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = ValidateDocument(document);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Trajectory library is invalid: {string.Join("; ", errors)}");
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
    public static IReadOnlyList<string> ValidateDocument(TrajectoryLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var trajectory in document.Trajectories ?? new List<AnalogTrajectoryDefinition>())
        {
            if (trajectory is null)
            {
                errors.Add("A trajectory entry is missing.");
                continue;
            }

            foreach (var error in trajectory.Validate())
            {
                errors.Add($"Trajectory '{trajectory.Name ?? trajectory.Id}': {error}");
            }

            if (!string.IsNullOrWhiteSpace(trajectory.Id) && !ids.Add(trajectory.Id.Trim()))
            {
                errors.Add($"Duplicate trajectory id '{trajectory.Id}'.");
            }
        }

        return errors;
    }

    public static string ToJson(TrajectoryLibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var dto = new TrajectoryLibraryDto
        {
            SchemaVersion = CurrentSchemaVersion,
            Trajectories = (document.Trajectories ?? new List<AnalogTrajectoryDefinition>())
                .Where(trajectory => trajectory is not null)
                .Select(TrajectoryDto.FromModel)
                .ToList(),
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    public static TrajectoryLibraryDocument FromJsonDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Trajectory library file is empty.");
        }

        var dto = JsonSerializer.Deserialize<TrajectoryLibraryDto>(json, JsonOptions)
            ?? throw new InvalidDataException("Trajectory library JSON is empty or invalid.");

        var documentSchema = dto.SchemaVersion > 0 ? dto.SchemaVersion : 1;
        if (documentSchema > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Trajectory library uses schema version {documentSchema}, but this build supports up to version {CurrentSchemaVersion}. " +
                "Update Bread or restore a backup of the file.");
        }

        var document = new TrajectoryLibraryDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Trajectories = (dto.Trajectories ?? new List<TrajectoryDto>())
                .Where(trajectory => trajectory is not null)
                .Select(trajectory => trajectory.ToModel())
                .ToList(),
        };

        var errors = ValidateDocument(document);
        if (errors.Count > 0)
        {
            throw new InvalidDataException($"Trajectory library is invalid: {string.Join("; ", errors)}");
        }

        return document;
    }

    private static TrajectoryLibraryDocument ParseStoredDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Trajectory library file is empty.");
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

    private sealed class TrajectoryLibraryDto
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public List<TrajectoryDto>? Trajectories { get; set; }
    }

    private sealed class TrajectoryDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public AnalogStickId Stick { get; set; }
        public List<WaypointDto>? Waypoints { get; set; }
        public bool Loop { get; set; }
        public TrajectoryPlaybackDirection Direction { get; set; }
        public string? ProfileId { get; set; }
        public InputKey ActivationKey { get; set; }
        public TrajectoryTriggerMode TriggerMode { get; set; }
        public InputKey InterruptKey { get; set; }
        public InputKey CancelKey { get; set; }

        public static TrajectoryDto FromModel(AnalogTrajectoryDefinition definition) => new()
        {
            Id = definition.Id,
            Name = definition.Name,
            Stick = definition.Stick,
            Waypoints = (definition.Waypoints ?? new List<TrajectoryWaypoint>())
                .Where(point => point is not null)
                .Select(WaypointDto.FromModel)
                .ToList(),
            Loop = definition.Loop,
            Direction = definition.Direction,
            ProfileId = string.IsNullOrWhiteSpace(definition.ProfileId) ? null : definition.ProfileId,
            ActivationKey = definition.ActivationKey,
            TriggerMode = definition.TriggerMode,
            InterruptKey = definition.InterruptKey,
            CancelKey = definition.CancelKey,
        };

        public AnalogTrajectoryDefinition ToModel() => new()
        {
            Id = Id ?? string.Empty,
            Name = Name ?? string.Empty,
            Stick = Stick,
            Waypoints = Waypoints is null
                ? new List<TrajectoryWaypoint>()
                : Waypoints.Where(point => point is not null).Select(point => point.ToModel()).ToList(),
            Loop = Loop,
            Direction = Direction,
            ProfileId = string.IsNullOrWhiteSpace(ProfileId) ? null : ProfileId.Trim(),
            ActivationKey = ActivationKey,
            TriggerMode = TriggerMode,
            InterruptKey = InterruptKey,
            CancelKey = CancelKey,
        };
    }

    private sealed class WaypointDto
    {
        public double TimeSeconds { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public TrajectorySegmentKind Segment { get; set; }
        public double InHandleX { get; set; }
        public double InHandleY { get; set; }
        public double OutHandleX { get; set; }
        public double OutHandleY { get; set; }

        public static WaypointDto FromModel(TrajectoryWaypoint point) => new()
        {
            TimeSeconds = point.TimeSeconds,
            X = point.X,
            Y = point.Y,
            Segment = point.Segment,
            InHandleX = point.InHandleX,
            InHandleY = point.InHandleY,
            OutHandleX = point.OutHandleX,
            OutHandleY = point.OutHandleY,
        };

        public TrajectoryWaypoint ToModel() => new()
        {
            TimeSeconds = TimeSeconds,
            X = X,
            Y = Y,
            Segment = Segment,
            InHandleX = InHandleX,
            InHandleY = InHandleY,
            OutHandleX = OutHandleX,
            OutHandleY = OutHandleY,
        };
    }
}

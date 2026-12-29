namespace Bread.Core.Input;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bread.Core.Analog;
using Bread.Core.Domain;

/// <summary>
/// The persisted mapping document: every mapping profile plus the editing-target state that
/// binds profiles to virtual controller slots (1-4).
/// </summary>
public sealed class MappingProfileStoreDocument
{
    public int SchemaVersion { get; set; } = MappingProfileStore.CurrentSchemaVersion;

    public List<MappingProfile> Profiles { get; set; } = new();

    /// <summary>Slot number (1-4) currently selected as the editing and runtime target.</summary>
    public uint? SelectedSlot { get; set; }

    /// <summary>Maps a virtual controller slot number (1-4) to a <see cref="MappingProfile.ProfileId"/>.</summary>
    public Dictionary<uint, string> SlotProfiles { get; set; } = new();

    /// <summary>Reusable mapping groups available to profiles through <see cref="MappingProfile.MappingGroupIds"/>.</summary>
    public List<MappingGroup> MappingGroups { get; set; } = new();

    /// <summary>Reusable analogue configurations available to profiles through <see cref="MappingProfile.AnalogConfigId"/>.</summary>
    public List<AnalogConfigDefinition> AnalogConfigs { get; set; } = new();

    /// <summary>Multi-device bindings per virtual controller slot (schema 7).</summary>
    public List<SlotDeviceAssignment> DeviceAssignments { get; set; } = new();

    /// <summary>Reusable named device groups (schema 7).</summary>
    public List<DeviceGroup> DeviceGroups { get; set; } = new();

    /// <summary>Reusable named multi-device assignment configurations (schema 7).</summary>
    public List<DeviceAssignmentConfiguration> DeviceAssignmentConfigurations { get; set; } = new();
}

/// <summary>
/// Persists visual <see cref="MappingProfile"/> definitions as a human-readable JSON file
/// in the Bread data directory. Saves are atomic and keep the previous file as a
/// <c>.bak</c> backup; a corrupt main file is recovered from a valid backup on load.
/// </summary>
public sealed class MappingProfileStore
{
    public const string FileName = "mapping_profiles.json";

    /// <summary>
    /// Current persisted mapping schema. Version 2 added per-mapping priority; version 3
    /// added analogue calibration, response curves, source arbitration and mouse-to-stick
    /// configuration; version 4 added the selected editing slot, per-slot profile assignment
    /// and the mouse model layout correction layer; version 5 added mapping contexts (layers)
    /// with modifier, toggle and documented application-state activation; version 6 adds
    /// reusable mapping groups, reusable analogue configurations and per-profile parent,
    /// group and analogue configuration references; version 7 adds multi-device slot
    /// assignments with sharing/enable flags, device-specific mapping layers, device groups
    /// and reusable assignment configurations. Older files migrate on load with safe
    /// defaults (no contexts, no libraries, no inheritance, no multi-device bindings).
    /// </summary>
    public const int CurrentSchemaVersion = 7;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public MappingProfileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>Gets the backup path used by <see cref="SaveDocument"/> and recovery.</summary>
    public static string GetBackupPath(string path) => path + ".bak";

    /// <summary>Gets whether the last <see cref="LoadDocument"/> recovered from the backup file.</summary>
    public bool LastLoadRecoveredFromBackup { get; private set; }

    /// <summary>
    /// Loads all profiles from <see cref="FilePath"/>. A missing file yields an empty list.
    /// </summary>
    public IReadOnlyList<MappingProfile> Load() => LoadDocument().Profiles;

    /// <summary>
    /// Loads the full document (profiles, selected slot, slot assignments and composition
    /// libraries). A missing file yields an empty document at the current schema version.
    /// A corrupt main file is recovered from a valid <c>.bak</c> backup.
    /// </summary>
    public MappingProfileStoreDocument LoadDocument()
    {
        LastLoadRecoveredFromBackup = false;
        if (!File.Exists(FilePath))
        {
            return new MappingProfileStoreDocument();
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
                    $"Mapping profiles file is unreadable and the backup is invalid: {mainError.Message}",
                    new AggregateException(mainError, backupError));
            }
        }
    }

    /// <summary>
    /// Saves the given profiles to <see cref="FilePath"/> using an atomic temp-file replace.
    /// Editing-target state is not included; use <see cref="SaveDocument"/> to persist it.
    /// </summary>
    public void Save(IEnumerable<MappingProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        SaveDocument(new MappingProfileStoreDocument
        {
            Profiles = profiles.ToList(),
        });
    }

    /// <summary>
    /// Saves the full document to <see cref="FilePath"/> using an atomic temp-file replace and
    /// keeps the previous file as a <c>.bak</c> backup.
    /// </summary>
    public void SaveDocument(MappingProfileStoreDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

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

    /// <summary>Attempts to parse the backup as a recovery document.</summary>
    public bool TryLoadBackup(out MappingProfileStoreDocument? document)
    {
        document = null;
        var backupPath = GetBackupPath(FilePath);
        if (!File.Exists(backupPath))
        {
            return false;
        }

        try
        {
            document = ParseStoredDocument(File.ReadAllText(backupPath));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            document = null;
            return false;
        }
    }

    private bool TryCreateBackupCore(string sourcePath, string backupPath)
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

    private static MappingProfileStoreDocument ParseStoredDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Mapping profile file is empty.");
        }

        return FromJsonDocument(json);
    }

    public static string ToJson(IEnumerable<MappingProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return ToJson(new MappingProfileStoreDocument
        {
            Profiles = profiles.ToList(),
        });
    }

    public static string ToJson(MappingProfileStoreDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var dto = new MappingProfileDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            SelectedSlot = document.SelectedSlot,
            SlotProfiles = document.SlotProfiles is { Count: > 0 }
                ? document.SlotProfiles.ToDictionary(pair => pair.Key, pair => pair.Value)
                : null,
            MappingGroups = document.MappingGroups is { Count: > 0 }
                ? document.MappingGroups.Select(MappingGroupDto.FromModel).ToList()
                : null,
            AnalogConfigs = document.AnalogConfigs is { Count: > 0 }
                ? document.AnalogConfigs.Select(AnalogConfigDto.FromModel).ToList()
                : null,
            DeviceAssignments = document.DeviceAssignments is { Count: > 0 }
                ? document.DeviceAssignments.Select(SlotDeviceAssignmentDto.FromModel).ToList()
                : null,
            DeviceGroups = document.DeviceGroups is { Count: > 0 }
                ? document.DeviceGroups.Select(DeviceGroupDto.FromModel).ToList()
                : null,
            DeviceAssignmentConfigurations = document.DeviceAssignmentConfigurations is { Count: > 0 }
                ? document.DeviceAssignmentConfigurations.Select(DeviceAssignmentConfigurationDto.FromModel).ToList()
                : null,
            Profiles = document.Profiles.Select(MappingProfileDto.FromModel).ToList(),
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    public static IReadOnlyList<MappingProfile> FromJson(string json) =>
        FromJsonDocument(json).Profiles;

    public static MappingProfileStoreDocument FromJsonDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new MappingProfileStoreDocument();
        }

        var dto = JsonSerializer.Deserialize<MappingProfileDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("Mapping profile JSON is empty or invalid.");

        var documentSchema = dto.SchemaVersion > 0 ? dto.SchemaVersion : 1;
        if (documentSchema > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Mapping profile file uses schema version {documentSchema}, but this build supports up to version {CurrentSchemaVersion}. " +
                "Update Bread or restore a backup of the file.");
        }

        var profiles = (dto.Profiles ?? new List<MappingProfileDto>())
            .Where(profile => profile is not null)
            .Select(profile => profile.ToModel(documentSchema))
            .ToList();
        var document = new MappingProfileStoreDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Profiles = profiles,
        };

        if (documentSchema >= 4)
        {
            if (dto.SelectedSlot is >= 1 and <= 4)
            {
                document.SelectedSlot = dto.SelectedSlot;
            }

            if (dto.SlotProfiles is not null)
            {
                foreach (var pair in dto.SlotProfiles)
                {
                    if (pair.Key is >= 1 and <= 4 && !string.IsNullOrWhiteSpace(pair.Value))
                    {
                        document.SlotProfiles[pair.Key] = pair.Value;
                    }
                }
            }
        }

        if (documentSchema >= 6)
        {
            if (dto.MappingGroups is not null)
            {
                foreach (var group in dto.MappingGroups)
                {
                    if (group is not null)
                    {
                        document.MappingGroups.Add(group.ToModel(documentSchema));
                    }
                }
            }

            if (dto.AnalogConfigs is not null)
            {
                foreach (var config in dto.AnalogConfigs)
                {
                    if (config is not null)
                    {
                        document.AnalogConfigs.Add(config.ToModel());
                    }
                }
            }
        }

        if (documentSchema >= 7)
        {
            var deviceSet = new DeviceAssignmentSet(
                dto.DeviceAssignments?.Select(slot => slot?.ToModel()).OfType<SlotDeviceAssignment>(),
                dto.DeviceGroups?.Select(group => group?.ToModel()).OfType<DeviceGroup>(),
                dto.DeviceAssignmentConfigurations?.Select(configuration => configuration?.ToModel()).OfType<DeviceAssignmentConfiguration>());
            document.DeviceAssignments = deviceSet.Slots.Select(slot => slot.Clone()).ToList();
            document.DeviceGroups = deviceSet.Groups.Select(group => group.Clone()).ToList();
            document.DeviceAssignmentConfigurations = deviceSet.Configurations
                .Select(configuration => configuration.Clone())
                .ToList();
        }

        return document;
    }

    internal static JsonSerializerOptions CreateJsonOptions()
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

    private sealed class MappingProfileDocument
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public uint? SelectedSlot { get; set; }

        public Dictionary<uint, string>? SlotProfiles { get; set; }

        public List<MappingGroupDto>? MappingGroups { get; set; }

        public List<AnalogConfigDto>? AnalogConfigs { get; set; }

        public List<SlotDeviceAssignmentDto>? DeviceAssignments { get; set; }

        public List<DeviceGroupDto>? DeviceGroups { get; set; }

        public List<DeviceAssignmentConfigurationDto>? DeviceAssignmentConfigurations { get; set; }

        public List<MappingProfileDto> Profiles { get; set; } = new();
    }

    internal sealed class DeviceAssignmentDto
    {
        public string DeviceKey { get; set; } = string.Empty;
        public string DeviceName { get; set; } = string.Empty;
        public InputDeviceKind Kind { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Shared { get; set; }
        public string? MappingProfileId { get; set; }

        public static DeviceAssignmentDto FromModel(DeviceAssignment device) => new()
        {
            DeviceKey = device.DeviceKey,
            DeviceName = device.DeviceName,
            Kind = device.Kind,
            Enabled = device.Enabled,
            Shared = device.Shared,
            MappingProfileId = string.IsNullOrWhiteSpace(device.MappingProfileId) ? null : device.MappingProfileId,
        };

        public DeviceAssignment ToModel() => new()
        {
            DeviceKey = DeviceKey ?? string.Empty,
            DeviceName = DeviceName ?? string.Empty,
            Kind = Kind,
            Enabled = Enabled,
            Shared = Shared,
            MappingProfileId = string.IsNullOrWhiteSpace(MappingProfileId) ? null : MappingProfileId.Trim(),
        };
    }

    internal sealed class SlotDeviceAssignmentDto
    {
        public uint SlotNumber { get; set; }
        public List<DeviceAssignmentDto>? Devices { get; set; }

        public static SlotDeviceAssignmentDto FromModel(SlotDeviceAssignment slot) => new()
        {
            SlotNumber = slot.SlotNumber,
            Devices = slot.Devices.Select(DeviceAssignmentDto.FromModel).ToList(),
        };

        public SlotDeviceAssignment? ToModel()
        {
            if (SlotNumber is < DeviceAssignmentSet.MinSlot or > DeviceAssignmentSet.MaxSlot)
            {
                return null;
            }

            return new SlotDeviceAssignment
            {
                SlotNumber = SlotNumber,
                Devices = Devices?.Where(device => device is not null)
                    .Select(device => device!.ToModel())
                    .ToList() ?? new List<DeviceAssignment>(),
            };
        }
    }

    internal sealed class DeviceGroupDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<DeviceAssignmentDto>? Devices { get; set; }

        public static DeviceGroupDto FromModel(DeviceGroup group) => new()
        {
            Id = group.Id,
            Name = group.Name,
            Devices = group.Devices.Select(DeviceAssignmentDto.FromModel).ToList(),
        };

        public DeviceGroup? ToModel()
        {
            if (string.IsNullOrWhiteSpace(Id))
            {
                return null;
            }

            return new DeviceGroup
            {
                Id = Id,
                Name = Name ?? string.Empty,
                Devices = Devices?.Where(device => device is not null)
                    .Select(device => device!.ToModel())
                    .ToList() ?? new List<DeviceAssignment>(),
            };
        }
    }

    internal sealed class DeviceAssignmentConfigurationDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<SlotDeviceAssignmentDto>? Slots { get; set; }

        public static DeviceAssignmentConfigurationDto FromModel(DeviceAssignmentConfiguration configuration) => new()
        {
            Id = configuration.Id,
            Name = configuration.Name,
            Slots = configuration.Slots.Select(SlotDeviceAssignmentDto.FromModel).ToList(),
        };

        public DeviceAssignmentConfiguration? ToModel()
        {
            if (string.IsNullOrWhiteSpace(Id))
            {
                return null;
            }

            return new DeviceAssignmentConfiguration
            {
                Id = Id,
                Name = Name ?? string.Empty,
                Slots = Slots?.Where(slot => slot is not null)
                    .Select(slot => slot!.ToModel())
                    .Where(slot => slot is not null)
                    .Select(slot => slot!)
                    .ToList() ?? new List<SlotDeviceAssignment>(),
            };
        }
    }

    internal sealed class MappingGroupDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<InputMappingDto>? Mappings { get; set; }

        public static MappingGroupDto FromModel(MappingGroup group) => new()
        {
            Id = group.Id,
            Name = group.Name,
            Mappings = group.Mappings is { Count: > 0 }
                ? group.Mappings.Where(mapping => mapping is not null).Select(InputMappingDto.FromModel).ToList()
                : null,
        };

        public MappingGroup ToModel(int documentSchema)
        {
            var migrateFromLegacy = documentSchema < CurrentSchemaVersion;
            return new MappingGroup
            {
                Id = Id ?? string.Empty,
                Name = Name ?? string.Empty,
                Mappings = Mappings?.Where(mapping => mapping is not null)
                    .Select(mapping => mapping.ToModel(migrateFromLegacy))
                    .ToList() ?? new List<InputMapping>(),
            };
        }
    }

    internal sealed class AnalogConfigDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public AnalogCalibrationProfileDto? Calibration { get; set; }

        public static AnalogConfigDto FromModel(AnalogConfigDefinition config) => new()
        {
            Id = config.Id,
            Name = config.Name,
            Calibration = AnalogCalibrationProfileDto.FromModel(config.Calibration ?? new AnalogCalibrationProfile()),
        };

        public AnalogConfigDefinition ToModel() => new()
        {
            Id = Id ?? string.Empty,
            Name = Name ?? string.Empty,
            Calibration = Calibration?.ToModel() ?? new AnalogCalibrationProfile(),
        };
    }

    internal sealed class MappingProfileDto
    {
        public string ProfileId { get; set; } = "default";
        public string Name { get; set; } = "Default Profile";
        public string KeyboardLayoutId { get; set; } = AnsiKeyboardLayout.LayoutId;
        public string ControllerVisualLayoutId { get; set; } = XboxControllerLayout.LayoutId;

        // Zero means the property was absent in a legacy file; inherit the document version.
        public int SchemaVersion { get; set; }
        public string? SelectedPhysicalDeviceId { get; set; }
        public List<InputMappingDto> Mappings { get; set; } = new();
        public AnalogCalibrationProfileDto? AnalogCalibration { get; set; }
        public AnalogArbitrationProfileDto? AnalogArbitration { get; set; }
        public MouseStickOptionsDto? MouseStick { get; set; }
        public Dictionary<string, MouseStickOptionsDto>? GameMouseStickProfiles { get; set; }
        public Dictionary<string, AnalogCalibrationProfileDto>? BackendAnalogCalibrations { get; set; }
        public MouseLayoutDto? MouseLayout { get; set; }
        public List<MappingContextDto>? Contexts { get; set; }
        public string? ParentProfileId { get; set; }
        public List<string>? MappingGroupIds { get; set; }
        public string? AnalogConfigId { get; set; }

        public static MappingProfileDto FromModel(MappingProfile profile)
        {
            var gameProfiles = profile.GameMouseStickProfiles;
            var backendCalibrations = profile.BackendAnalogCalibrations;
            return new MappingProfileDto
            {
                ProfileId = profile.ProfileId,
                Name = profile.Name,
                KeyboardLayoutId = profile.KeyboardLayoutId,
                ControllerVisualLayoutId = profile.ControllerVisualLayoutId,
                SchemaVersion = profile.SchemaVersion,
                SelectedPhysicalDeviceId = profile.SelectedPhysicalDeviceId,
                Mappings = profile.Mappings.Select(InputMappingDto.FromModel).ToList(),
                AnalogCalibration = AnalogCalibrationProfileDto.FromModel(profile.AnalogCalibration ?? new AnalogCalibrationProfile()),
                AnalogArbitration = AnalogArbitrationProfileDto.FromModel(profile.AnalogArbitration ?? new AnalogArbitrationProfile()),
                MouseStick = MouseStickOptionsDto.FromModel(profile.MouseStick ?? new MouseStickOptions()),
                GameMouseStickProfiles = gameProfiles.Count == 0
                    ? null
                    : gameProfiles.ToDictionary(pair => pair.Key, pair => MouseStickOptionsDto.FromModel(pair.Value)),
                BackendAnalogCalibrations = backendCalibrations.Count == 0
                    ? null
                    : backendCalibrations.ToDictionary(pair => pair.Key, pair => AnalogCalibrationProfileDto.FromModel(pair.Value)),
                MouseLayout = MouseLayoutDto.FromModel(profile.MouseLayout),
                Contexts = profile.Contexts is { Count: > 0 }
                    ? profile.Contexts.Select(MappingContextDto.FromModel).ToList()
                    : null,
                ParentProfileId = string.IsNullOrWhiteSpace(profile.ParentProfileId) ? null : profile.ParentProfileId,
                MappingGroupIds = profile.MappingGroupIds is { Count: > 0 }
                    ? profile.MappingGroupIds.Where(id => id is not null).ToList()
                    : null,
                AnalogConfigId = string.IsNullOrWhiteSpace(profile.AnalogConfigId) ? null : profile.AnalogConfigId,
            };
        }

        public MappingProfile ToModel(int documentSchema)
        {
            var sourceSchema = SchemaVersion > 0 ? SchemaVersion : documentSchema;
            var migratedFromLegacy = sourceSchema < CurrentSchemaVersion;
            var targetSchema = migratedFromLegacy ? CurrentSchemaVersion : sourceSchema;

            var profile = new MappingProfile(
                ProfileId,
                Name,
                KeyboardLayoutId,
                ControllerVisualLayoutId,
                targetSchema,
                SelectedPhysicalDeviceId);

            foreach (var mapping in Mappings)
            {
                profile.AddOrUpdate(mapping.ToModel(migratedFromLegacy));
            }

            // Version 3 configuration defaults safely when absent in older files.
            profile.AnalogCalibration = AnalogCalibration?.ToModel() ?? new AnalogCalibrationProfile();
            profile.AnalogArbitration = AnalogArbitration?.ToModel() ?? new AnalogArbitrationProfile();
            profile.MouseStick = MouseStick?.ToModel() ?? new MouseStickOptions();
            if (GameMouseStickProfiles is not null)
            {
                foreach (var pair in GameMouseStickProfiles)
                {
                    if (pair.Value is not null)
                    {
                        profile.SetGameMouseStick(pair.Key, pair.Value.ToModel());
                    }
                }
            }

            if (BackendAnalogCalibrations is not null)
            {
                foreach (var pair in BackendAnalogCalibrations)
                {
                    if (pair.Value is not null)
                    {
                        profile.SetBackendCalibration(pair.Key, pair.Value.ToModel());
                    }
                }
            }

            // Version 4 mouse layout correction layer; absent in older files means defaults.
            profile.MouseLayout = MouseLayout?.ToModel() ?? new MouseLayoutProfile();

            // Version 5 mapping contexts; absent in older files means base mappings only.
            if (Contexts is not null)
            {
                foreach (var context in Contexts)
                {
                    if (context is not null)
                    {
                        profile.Contexts.Add(context.ToModel());
                    }
                }
            }

            // Version 6 composition references; absent in older files means no inheritance or libraries.
            if (documentSchema >= 6)
            {
                profile.ParentProfileId = string.IsNullOrWhiteSpace(ParentProfileId) ? null : ParentProfileId;
                profile.MappingGroupIds = MappingGroupIds?.Where(id => id is not null).ToList() ?? new List<string>();
                profile.AnalogConfigId = string.IsNullOrWhiteSpace(AnalogConfigId) ? null : AnalogConfigId;
            }

            return profile;
        }
    }

    internal sealed class MappingContextDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int Priority { get; set; }
        public bool Enabled { get; set; } = true;
        public MappingContextActivationKind Activation { get; set; } = MappingContextActivationKind.ModifiersHeld;
        public List<InputKey>? Modifiers { get; set; }
        public MappingApplicationStates RequiredStates { get; set; } = MappingApplicationStates.EmulationRunning;
        public List<InputMappingDto>? Mappings { get; set; }

        public static MappingContextDto FromModel(MappingContext context) => new()
        {
            Id = context.Id,
            Name = context.Name,
            Priority = context.Priority,
            Enabled = context.Enabled,
            Activation = context.Activation,
            Modifiers = context.Modifiers.Count == 0 ? null : context.Modifiers.ToList(),
            RequiredStates = context.RequiredStates,
            Mappings = context.Mappings.Count == 0 ? null : context.Mappings.Select(InputMappingDto.FromModel).ToList(),
        };

        public MappingContext ToModel() => new()
        {
            Id = Id ?? string.Empty,
            Name = Name ?? string.Empty,
            Priority = Priority,
            Enabled = Enabled,
            Activation = Activation,
            Modifiers = Modifiers?.ToList() ?? new List<InputKey>(),
            RequiredStates = RequiredStates,
            Mappings = Mappings?.Select(mapping => mapping.ToModel(false)).ToList() ?? new List<InputMapping>(),
        };
    }

    internal sealed class InputMappingDto
    {
        public string MappingId { get; set; } = string.Empty;
        public MappingDirection Direction { get; set; }
        public bool Enabled { get; set; } = true;
        public int Priority { get; set; }

        public string SourceDeviceId { get; set; } = "keyboard";
        public InputKind SourceInputKind { get; set; }
        public int SourceNativeCode { get; set; }
        public string? SourceSemanticId { get; set; }
        public int SourceSubIndex { get; set; }

        public TargetActionType TargetType { get; set; }
        public uint TargetControlId { get; set; }
        public string? TargetLabel { get; set; }
        public string? TargetSemanticId { get; set; }
        public bool TargetAxisInversion { get; set; }

        public static InputMappingDto FromModel(InputMapping mapping) => new()
        {
            MappingId = mapping.MappingId,
            Direction = mapping.Direction,
            Enabled = mapping.Enabled,
            Priority = mapping.Priority,
            SourceDeviceId = mapping.SourceInputId.DeviceId,
            SourceInputKind = mapping.SourceInputId.InputKind,
            SourceNativeCode = mapping.SourceInputId.NativeCode,
            SourceSemanticId = mapping.SourceInputId.SemanticId,
            SourceSubIndex = mapping.SourceInputId.SubIndex,
            TargetType = mapping.TargetAction.Type,
            TargetControlId = mapping.TargetAction.ControlId,
            TargetLabel = mapping.TargetAction.Label,
            TargetSemanticId = mapping.TargetAction.SemanticId,
            TargetAxisInversion = mapping.TargetAction.AxisInversion,
        };

        public InputMapping ToModel(bool migrateFromLegacy)
        {
            var source = new PhysicalInputId(
                SourceDeviceId,
                SourceInputKind,
                SourceNativeCode,
                SourceSemanticId,
                SourceSubIndex);
            var target = new TargetAction(TargetType, TargetControlId, TargetLabel)
            {
                SemanticId = TargetSemanticId,
                AxisInversion = TargetAxisInversion,
            };

            if (migrateFromLegacy && string.IsNullOrWhiteSpace(target.SemanticId))
            {
                var semantic = MappingTargetSemantics.ResolveSemanticId(target);
                if (!string.IsNullOrWhiteSpace(semantic)
                    && MappingTargetSemantics.IsKnownSemanticId(semantic))
                {
                    target = target with { SemanticId = semantic };
                }
            }

            return new InputMapping(MappingId, source, target, Direction, Enabled, Priority);
        }
    }
}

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
}

/// <summary>
/// Persists visual <see cref="MappingProfile"/> definitions as a human-readable JSON file
/// in the Bread data directory.
/// </summary>
public sealed class MappingProfileStore
{
    public const string FileName = "mapping_profiles.json";

    /// <summary>
    /// Current persisted mapping schema. Version 2 added per-mapping priority; version 3
    /// added analogue calibration, response curves, source arbitration and mouse-to-stick
    /// configuration; version 4 added the selected editing slot, per-slot profile assignment
    /// and the mouse model layout correction layer; version 5 adds mapping contexts (layers)
    /// with modifier, toggle and documented application-state activation. Older files migrate
    /// on load with safe defaults (no contexts).
    /// </summary>
    public const int CurrentSchemaVersion = 5;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public MappingProfileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>
    /// Loads all profiles from <see cref="FilePath"/>. A missing file yields an empty list.
    /// </summary>
    public IReadOnlyList<MappingProfile> Load() => LoadDocument().Profiles;

    /// <summary>
    /// Loads the full document (profiles, selected slot and slot assignments). A missing file
    /// yields an empty document at the current schema version.
    /// </summary>
    public MappingProfileStoreDocument LoadDocument()
    {
        if (!File.Exists(FilePath))
        {
            return new MappingProfileStoreDocument();
        }

        var json = File.ReadAllText(FilePath);
        return FromJsonDocument(json);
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
    /// Saves the full document to <see cref="FilePath"/> using an atomic temp-file replace.
    /// </summary>
    public void SaveDocument(MappingProfileStoreDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = ToJson(document);
        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, FilePath, overwrite: true);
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

        var profiles = dto.Profiles.Select(profile => profile.ToModel(documentSchema)).ToList();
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

        return document;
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

    private sealed class MappingProfileDocument
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public uint? SelectedSlot { get; set; }

        public Dictionary<uint, string>? SlotProfiles { get; set; }

        public List<MappingProfileDto> Profiles { get; set; } = new();
    }

    private sealed class MappingProfileDto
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

            return profile;
        }
    }

    private sealed class MappingContextDto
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

    private sealed class InputMappingDto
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

namespace Bread.Core.Input;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bread.Core.Analog;

/// <summary>
/// Persists visual <see cref="MappingProfile"/> definitions as a human-readable JSON file
/// in the Bread data directory.
/// </summary>
public sealed class MappingProfileStore
{
    public const string FileName = "mapping_profiles.json";

    /// <summary>
    /// Current persisted mapping schema. Version 2 added per-mapping priority; version 3
    /// adds analogue calibration, response curves, source arbitration and mouse-to-stick
    /// configuration. Older files migrate on load with safe defaults.
    /// </summary>
    public const int CurrentSchemaVersion = 3;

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
    public IReadOnlyList<MappingProfile> Load()
    {
        if (!File.Exists(FilePath))
        {
            return Array.Empty<MappingProfile>();
        }

        var json = File.ReadAllText(FilePath);
        return FromJson(json);
    }

    /// <summary>
    /// Saves the given profiles to <see cref="FilePath"/> using an atomic temp-file replace.
    /// </summary>
    public void Save(IEnumerable<MappingProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = ToJson(profiles);
        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, FilePath, overwrite: true);
    }

    public static string ToJson(IEnumerable<MappingProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        var document = new MappingProfileDocument
        {
            SchemaVersion = CurrentSchemaVersion,
            Profiles = profiles.Select(MappingProfileDto.FromModel).ToList(),
        };
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    public static IReadOnlyList<MappingProfile> FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<MappingProfile>();
        }

        var document = JsonSerializer.Deserialize<MappingProfileDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("Mapping profile JSON is empty or invalid.");

        var documentSchema = document.SchemaVersion > 0 ? document.SchemaVersion : 1;
        if (documentSchema > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Mapping profile file uses schema version {documentSchema}, but this build supports up to version {CurrentSchemaVersion}. " +
                "Update Bread or restore a backup of the file.");
        }

        return document.Profiles.Select(dto => dto.ToModel(documentSchema)).ToList();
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

            return profile;
        }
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

namespace Bread.Core.Input;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Persists visual <see cref="MappingProfile"/> definitions as a human-readable JSON file
/// in the Bread data directory.
/// </summary>
public sealed class MappingProfileStore
{
    public const string FileName = "mapping_profiles.json";
    public const int CurrentSchemaVersion = 1;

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

        return document.Profiles.Select(dto => dto.ToModel()).ToList();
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
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public string? SelectedPhysicalDeviceId { get; set; }
        public List<InputMappingDto> Mappings { get; set; } = new();

        public static MappingProfileDto FromModel(MappingProfile profile) => new()
        {
            ProfileId = profile.ProfileId,
            Name = profile.Name,
            KeyboardLayoutId = profile.KeyboardLayoutId,
            ControllerVisualLayoutId = profile.ControllerVisualLayoutId,
            SchemaVersion = profile.SchemaVersion,
            SelectedPhysicalDeviceId = profile.SelectedPhysicalDeviceId,
            Mappings = profile.Mappings.Select(InputMappingDto.FromModel).ToList(),
        };

        public MappingProfile ToModel()
        {
            var profile = new MappingProfile(
                ProfileId,
                Name,
                KeyboardLayoutId,
                ControllerVisualLayoutId,
                SchemaVersion,
                SelectedPhysicalDeviceId);

            foreach (var mapping in Mappings)
            {
                profile.AddOrUpdate(mapping.ToModel());
            }

            return profile;
        }
    }

    private sealed class InputMappingDto
    {
        public string MappingId { get; set; } = string.Empty;
        public MappingDirection Direction { get; set; }
        public bool Enabled { get; set; } = true;

        public string SourceDeviceId { get; set; } = "keyboard";
        public InputKind SourceInputKind { get; set; }
        public int SourceNativeCode { get; set; }
        public string? SourceSemanticId { get; set; }
        public int SourceSubIndex { get; set; }

        public TargetActionType TargetType { get; set; }
        public uint TargetControlId { get; set; }
        public string? TargetLabel { get; set; }
        public string? TargetSemanticId { get; set; }

        public static InputMappingDto FromModel(InputMapping mapping) => new()
        {
            MappingId = mapping.MappingId,
            Direction = mapping.Direction,
            Enabled = mapping.Enabled,
            SourceDeviceId = mapping.SourceInputId.DeviceId,
            SourceInputKind = mapping.SourceInputId.InputKind,
            SourceNativeCode = mapping.SourceInputId.NativeCode,
            SourceSemanticId = mapping.SourceInputId.SemanticId,
            SourceSubIndex = mapping.SourceInputId.SubIndex,
            TargetType = mapping.TargetAction.Type,
            TargetControlId = mapping.TargetAction.ControlId,
            TargetLabel = mapping.TargetAction.Label,
            TargetSemanticId = mapping.TargetAction.SemanticId,
        };

        public InputMapping ToModel()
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
            };
            return new InputMapping(MappingId, source, target, Direction, Enabled);
        }
    }
}

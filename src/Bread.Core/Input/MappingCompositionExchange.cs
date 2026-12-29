namespace Bread.Core.Input;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Portable result of importing a composition exchange or legacy mapping document.</summary>
public sealed class MappingCompositionExchangeResult
{
    public MappingCompositionExchangeResult(
        IReadOnlyList<MappingProfile> profiles,
        IReadOnlyList<MappingGroup> mappingGroups,
        IReadOnlyList<AnalogConfigDefinition> analogConfigs,
        string format,
        int schemaVersion,
        uint? selectedSlot = null,
        IReadOnlyDictionary<uint, string>? slotProfiles = null,
        IReadOnlyList<SlotDeviceAssignment>? deviceAssignments = null,
        IReadOnlyList<DeviceGroup>? deviceGroups = null,
        IReadOnlyList<DeviceAssignmentConfiguration>? deviceAssignmentConfigurations = null)
    {
        Profiles = profiles;
        MappingGroups = mappingGroups;
        AnalogConfigs = analogConfigs;
        Format = format;
        SchemaVersion = schemaVersion;
        SelectedSlot = selectedSlot;
        SlotProfiles = slotProfiles ?? new Dictionary<uint, string>();
        DeviceAssignments = deviceAssignments ?? Array.Empty<SlotDeviceAssignment>();
        DeviceGroups = deviceGroups ?? Array.Empty<DeviceGroup>();
        DeviceAssignmentConfigurations = deviceAssignmentConfigurations ?? Array.Empty<DeviceAssignmentConfiguration>();
    }

    public IReadOnlyList<MappingProfile> Profiles { get; }

    public IReadOnlyList<MappingGroup> MappingGroups { get; }

    public IReadOnlyList<AnalogConfigDefinition> AnalogConfigs { get; }

    /// <summary>Either <see cref="MappingCompositionExchange.FormatName"/> or the legacy mapping format.</summary>
    public string Format { get; }

    /// <summary>The schema version declared by the imported document.</summary>
    public int SchemaVersion { get; }

    public uint? SelectedSlot { get; }

    public IReadOnlyDictionary<uint, string> SlotProfiles { get; }

    public IReadOnlyList<SlotDeviceAssignment> DeviceAssignments { get; }

    public IReadOnlyList<DeviceGroup> DeviceGroups { get; }

    public IReadOnlyList<DeviceAssignmentConfiguration> DeviceAssignmentConfigurations { get; }

    public MappingProfileStoreDocument ToDocument() => new()
    {
        SchemaVersion = MappingProfileStore.CurrentSchemaVersion,
        SelectedSlot = SelectedSlot,
        SlotProfiles = SlotProfiles.ToDictionary(pair => pair.Key, pair => pair.Value),
        MappingGroups = MappingGroups.ToList(),
        AnalogConfigs = AnalogConfigs.ToList(),
        Profiles = Profiles.ToList(),
        DeviceAssignments = DeviceAssignments.Select(slot => slot.Clone()).ToList(),
        DeviceGroups = DeviceGroups.Select(group => group.Clone()).ToList(),
        DeviceAssignmentConfigurations = DeviceAssignmentConfigurations.Select(configuration => configuration.Clone()).ToList(),
    };
}

/// <summary>
/// Versioned JSON exchange and migration boundary for mapping composition. Exports use a
/// wrapper document <c>{ "format": "bread-mapping-composition", "schemaVersion": 1,
/// "profiles": [...], "mappingGroups": [...], "analogConfigs": [...] }</c>. Plain
/// <c>mapping_profiles.json</c> documents (any schema up to the current version) are accepted
/// on import and migrated through <see cref="MappingProfileStore.FromJsonDocument"/>.
/// Deserialization targets concrete DTOs with System.Text.Json only: no type names, no
/// polymorphism and no code from imported files is ever executed.
/// </summary>
public static class MappingCompositionExchange
{
    public const string FormatName = "bread-mapping-composition";

    public const int CurrentSchemaVersion = 2;

    /// <summary>Format label reported when a legacy/current mapping profiles document was imported.</summary>
    public const string LegacyMappingFormatName = "mapping-profiles-json";

    private static readonly JsonSerializerOptions DocumentOptions = CreateOptions();

    public static string Export(
        IEnumerable<MappingProfile> profiles,
        IEnumerable<MappingGroup>? mappingGroups = null,
        IEnumerable<AnalogConfigDefinition>? analogConfigs = null) =>
        ExportDocument(new MappingProfileStoreDocument
        {
            SchemaVersion = MappingProfileStore.CurrentSchemaVersion,
            Profiles = profiles?.ToList() ?? throw new ArgumentNullException(nameof(profiles)),
            MappingGroups = mappingGroups?.ToList() ?? new List<MappingGroup>(),
            AnalogConfigs = analogConfigs?.ToList() ?? new List<AnalogConfigDefinition>(),
        });

    public static string ExportDocument(MappingProfileStoreDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var wrapper = new CompositionDocument
        {
            Format = FormatName,
            SchemaVersion = CurrentSchemaVersion,
            SelectedSlot = document.SelectedSlot is >= 1 and <= 4 ? document.SelectedSlot : null,
            SlotProfiles = document.SlotProfiles is { Count: > 0 }
                ? document.SlotProfiles
                    .Where(pair => pair.Key is >= 1 and <= 4 && !string.IsNullOrWhiteSpace(pair.Value))
                    .ToDictionary(pair => pair.Key, pair => pair.Value)
                : null,
            Profiles = document.Profiles
                .Where(profile => profile is not null)
                .Select(MappingProfileStore.MappingProfileDto.FromModel)
                .ToList(),
            MappingGroups = document.MappingGroups is { Count: > 0 }
                ? document.MappingGroups
                    .Where(group => group is not null)
                    .Select(MappingProfileStore.MappingGroupDto.FromModel)
                    .ToList()
                : null,
            AnalogConfigs = document.AnalogConfigs is { Count: > 0 }
                ? document.AnalogConfigs
                    .Where(config => config is not null)
                    .Select(MappingProfileStore.AnalogConfigDto.FromModel)
                    .ToList()
                : null,
            DeviceAssignments = document.DeviceAssignments is { Count: > 0 }
                ? document.DeviceAssignments
                    .Where(slot => slot is not null)
                    .Select(MappingProfileStore.SlotDeviceAssignmentDto.FromModel)
                    .ToList()
                : null,
            DeviceGroups = document.DeviceGroups is { Count: > 0 }
                ? document.DeviceGroups
                    .Where(group => group is not null)
                    .Select(MappingProfileStore.DeviceGroupDto.FromModel)
                    .ToList()
                : null,
            DeviceAssignmentConfigurations = document.DeviceAssignmentConfigurations is { Count: > 0 }
                ? document.DeviceAssignmentConfigurations
                    .Where(configuration => configuration is not null)
                    .Select(MappingProfileStore.DeviceAssignmentConfigurationDto.FromModel)
                    .ToList()
                : null,
        };

        if (wrapper.SlotProfiles is { Count: 0 })
        {
            wrapper.SlotProfiles = null;
        }

        return JsonSerializer.Serialize(wrapper, DocumentOptions);
    }

    public static string ExportFile(MappingProfileStoreDocument document, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = ExportDocument(document);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return json;
    }

    public static MappingCompositionExchangeResult Import(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var trimmed = content.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (trimmed.Length == 0)
        {
            throw new InvalidOperationException("Mapping composition import content is empty.");
        }

        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(trimmed, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 64,
            });
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("Mapping composition JSON is not valid.", exception);
        }

        using (parsed)
        {
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("Mapping composition JSON must be an object.");
            }

            if (TryGetProperty(root, "format", out var formatElement))
            {
                var format = formatElement.ValueKind == JsonValueKind.String ? formatElement.GetString() : null;
                if (!string.Equals(format, FormatName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Mapping composition format '{format ?? "<non-string>"}' is not supported; expected '{FormatName}'.");
                }

                return ImportCompositionWrapper(trimmed, root);
            }

            return ImportLegacyDocument(trimmed, root);
        }
    }

    public static MappingCompositionExchangeResult ImportFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Mapping composition file was not found: {path}", path);
        }

        return Import(File.ReadAllText(path));
    }

    /// <summary>
    /// Compares two mapping documents (profiles, mapping groups and analogue configurations)
    /// without mutating or activating either. Slot state is intentionally not compared.
    /// </summary>
    public static MappingComparisonResult Compare(
        MappingProfileStoreDocument left,
        MappingProfileStoreDocument right,
        string leftLabel = "current",
        string rightLabel = "import")
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var differences = new List<string>();

        CompareGroups(differences, left, right, leftLabel, rightLabel);
        CompareAnalogConfigs(differences, left, right, leftLabel, rightLabel);
        CompareDeviceData(differences, left, right, leftLabel, rightLabel);
        CompareProfiles(differences, left, right, leftLabel, rightLabel);
        return new MappingComparisonResult(differences);
    }

    private static MappingCompositionExchangeResult ImportCompositionWrapper(string trimmed, JsonElement root)
    {
        var schemaVersion = 1;
        if (TryGetProperty(root, "schemaVersion", out var schemaElement))
        {
            if (schemaElement.ValueKind != JsonValueKind.Number || !schemaElement.TryGetInt32(out schemaVersion))
            {
                throw new InvalidDataException("Mapping composition schemaVersion must be an integer.");
            }
        }

        if (schemaVersion <= 0)
        {
            throw new InvalidDataException($"Mapping composition schema version {schemaVersion} is invalid.");
        }

        if (schemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Mapping composition schema version {schemaVersion} is newer than supported version {CurrentSchemaVersion}. " +
                "Update Bread or restore a backup of the file.");
        }

        CompositionDocument? wrapper;
        try
        {
            wrapper = JsonSerializer.Deserialize<CompositionDocument>(trimmed, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("Mapping composition JSON is not valid.", exception);
        }

        if (wrapper is null)
        {
            throw new InvalidDataException("Mapping composition document is empty or invalid.");
        }

        var profiles = (wrapper.Profiles ?? new List<MappingProfileStore.MappingProfileDto>())
            .Where(profile => profile is not null)
            .Select(profile => profile.ToModel(MappingProfileStore.CurrentSchemaVersion))
            .ToList();
        var groups = (wrapper.MappingGroups ?? new List<MappingProfileStore.MappingGroupDto>())
            .Where(group => group is not null)
            .Select(group => group.ToModel(MappingProfileStore.CurrentSchemaVersion))
            .ToList();
        var configs = (wrapper.AnalogConfigs ?? new List<MappingProfileStore.AnalogConfigDto>())
            .Where(config => config is not null)
            .Select(config => config.ToModel())
            .ToList();

        var slotProfiles = new Dictionary<uint, string>();
        if (wrapper.SlotProfiles is not null)
        {
            foreach (var pair in wrapper.SlotProfiles)
            {
                if (pair.Key is >= 1 and <= 4 && !string.IsNullOrWhiteSpace(pair.Value))
                {
                    slotProfiles[pair.Key] = pair.Value;
                }
            }
        }

        var deviceAssignments = (wrapper.DeviceAssignments ?? new List<MappingProfileStore.SlotDeviceAssignmentDto>())
            .Where(slot => slot is not null)
            .Select(slot => slot.ToModel())
            .Where(slot => slot is not null)
            .Select(slot => slot!)
            .ToList();
        var deviceGroups = (wrapper.DeviceGroups ?? new List<MappingProfileStore.DeviceGroupDto>())
            .Where(group => group is not null)
            .Select(group => group.ToModel())
            .Where(group => group is not null)
            .Select(group => group!)
            .ToList();
        var deviceConfigurations = (wrapper.DeviceAssignmentConfigurations ?? new List<MappingProfileStore.DeviceAssignmentConfigurationDto>())
            .Where(configuration => configuration is not null)
            .Select(configuration => configuration.ToModel())
            .Where(configuration => configuration is not null)
            .Select(configuration => configuration!)
            .ToList();

        var selectedSlot = wrapper.SelectedSlot is >= 1 and <= 4 ? wrapper.SelectedSlot : null;
        return new MappingCompositionExchangeResult(
            profiles,
            groups,
            configs,
            FormatName,
            schemaVersion,
            selectedSlot,
            slotProfiles,
            deviceAssignments,
            deviceGroups,
            deviceConfigurations);
    }

    private static MappingCompositionExchangeResult ImportLegacyDocument(string trimmed, JsonElement root)
    {
        var declaredSchema = 1;
        if (TryGetProperty(root, "schemaVersion", out var schemaElement)
            && schemaElement.ValueKind == JsonValueKind.Number
            && schemaElement.TryGetInt32(out var parsedSchema)
            && parsedSchema > 0)
        {
            declaredSchema = parsedSchema;
        }

        MappingProfileStoreDocument document;
        try
        {
            document = MappingProfileStore.FromJsonDocument(trimmed);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("Mapping composition JSON is not valid.", exception);
        }

        return new MappingCompositionExchangeResult(
            document.Profiles,
            document.MappingGroups,
            document.AnalogConfigs,
            LegacyMappingFormatName,
            declaredSchema,
            document.SelectedSlot,
            document.SlotProfiles,
            document.DeviceAssignments,
            document.DeviceGroups,
            document.DeviceAssignmentConfigurations);
    }

    private static void CompareGroups(
        List<string> differences,
        MappingProfileStoreDocument left,
        MappingProfileStoreDocument right,
        string leftLabel,
        string rightLabel)
    {
        var leftGroups = ToLibraryMap(left.MappingGroups, group => group.Id);
        var rightGroups = ToLibraryMap(right.MappingGroups, group => group.Id);

        foreach (var pair in leftGroups.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!rightGroups.TryGetValue(pair.Key, out var other))
            {
                differences.Add($"mapping group '{pair.Value.Id}' is only in {leftLabel}");
                continue;
            }

            if (!string.Equals(pair.Value.Name, other.Name, StringComparison.Ordinal))
            {
                differences.Add(
                    $"mapping group '{pair.Value.Id}' name differs: {leftLabel}='{pair.Value.Name}' {rightLabel}='{other.Name}'");
            }

            CompareMappingSets(
                differences,
                $"mapping group '{pair.Value.Id}'",
                pair.Value.Mappings,
                other.Mappings,
                leftLabel,
                rightLabel);
        }

        foreach (var pair in rightGroups.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!leftGroups.ContainsKey(pair.Key))
            {
                differences.Add($"mapping group '{pair.Value.Id}' is only in {rightLabel}");
            }
        }
    }

    private static void CompareAnalogConfigs(
        List<string> differences,
        MappingProfileStoreDocument left,
        MappingProfileStoreDocument right,
        string leftLabel,
        string rightLabel)
    {
        var leftConfigs = ToLibraryMap(left.AnalogConfigs, config => config.Id);
        var rightConfigs = ToLibraryMap(right.AnalogConfigs, config => config.Id);

        foreach (var pair in leftConfigs.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!rightConfigs.TryGetValue(pair.Key, out var other))
            {
                differences.Add($"analogue configuration '{pair.Value.Id}' is only in {leftLabel}");
                continue;
            }

            if (!string.Equals(pair.Value.Name, other.Name, StringComparison.Ordinal))
            {
                differences.Add(
                    $"analogue configuration '{pair.Value.Id}' name differs: {leftLabel}='{pair.Value.Name}' {rightLabel}='{other.Name}'");
            }

            var leftCalibration = JsonSerializer.Serialize(pair.Value.Calibration);
            var rightCalibration = JsonSerializer.Serialize(other.Calibration);
            if (!string.Equals(leftCalibration, rightCalibration, StringComparison.Ordinal))
            {
                differences.Add($"analogue configuration '{pair.Value.Id}' calibration differs");
            }
        }

        foreach (var pair in rightConfigs.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!leftConfigs.ContainsKey(pair.Key))
            {
                differences.Add($"analogue configuration '{pair.Value.Id}' is only in {rightLabel}");
            }
        }
    }

    private static void CompareDeviceData(
        List<string> differences,
        MappingProfileStoreDocument left,
        MappingProfileStoreDocument right,
        string leftLabel,
        string rightLabel)
    {
        var leftJson = SerializeDeviceData(left);
        var rightJson = SerializeDeviceData(right);
        if (!string.Equals(leftJson, rightJson, StringComparison.Ordinal))
        {
            differences.Add($"multi-device assignments, groups or configurations differ between {leftLabel} and {rightLabel}");
        }
    }

    private static string SerializeDeviceData(MappingProfileStoreDocument document)
    {
        var payload = new CompositionDocument
        {
            DeviceAssignments = (document.DeviceAssignments ?? new List<SlotDeviceAssignment>())
                .Where(slot => slot is not null)
                .OrderBy(slot => slot.SlotNumber)
                .Select(MappingProfileStore.SlotDeviceAssignmentDto.FromModel)
                .ToList(),
            DeviceGroups = (document.DeviceGroups ?? new List<DeviceGroup>())
                .Where(group => group is not null)
                .OrderBy(group => group.Id, StringComparer.OrdinalIgnoreCase)
                .Select(MappingProfileStore.DeviceGroupDto.FromModel)
                .ToList(),
            DeviceAssignmentConfigurations = (document.DeviceAssignmentConfigurations ?? new List<DeviceAssignmentConfiguration>())
                .Where(configuration => configuration is not null)
                .OrderBy(configuration => configuration.Id, StringComparer.OrdinalIgnoreCase)
                .Select(MappingProfileStore.DeviceAssignmentConfigurationDto.FromModel)
                .ToList(),
        };
        return JsonSerializer.Serialize(payload, DocumentOptions);
    }

    private static void CompareProfiles(
        List<string> differences,
        MappingProfileStoreDocument left,
        MappingProfileStoreDocument right,
        string leftLabel,
        string rightLabel)
    {
        var leftProfiles = ToLibraryMap(left.Profiles, profile => profile.ProfileId);
        var rightProfiles = ToLibraryMap(right.Profiles, profile => profile.ProfileId);

        foreach (var pair in leftProfiles.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!rightProfiles.TryGetValue(pair.Key, out var other))
            {
                differences.Add($"profile '{pair.Value.ProfileId}' is only in {leftLabel}");
                continue;
            }

            var profileResult = MappingCompositionComparer.Compare(
                pair.Value,
                other,
                $"{leftLabel}:{pair.Value.ProfileId}",
                $"{rightLabel}:{other.ProfileId}");
            differences.AddRange(profileResult.Differences);
        }

        foreach (var pair in rightProfiles.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!leftProfiles.ContainsKey(pair.Key))
            {
                differences.Add($"profile '{pair.Value.ProfileId}' is only in {rightLabel}");
            }
        }
    }

    private static void CompareMappingSets(
        List<string> differences,
        string label,
        IEnumerable<InputMapping> leftMappings,
        IEnumerable<InputMapping> rightMappings,
        string leftLabel,
        string rightLabel)
    {
        var left = leftMappings
            .GroupBy(mapping => SourceKey(mapping.SourceInputId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var right = rightMappings
            .GroupBy(mapping => SourceKey(mapping.SourceInputId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var pair in left.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!right.TryGetValue(pair.Key, out var other))
            {
                differences.Add($"{label}: {pair.Key} is only in {leftLabel}");
                continue;
            }

            if (pair.Value.TargetAction != other.TargetAction
                || pair.Value.Direction != other.Direction
                || pair.Value.Enabled != other.Enabled
                || pair.Value.Priority != other.Priority
                || !string.Equals(pair.Value.MappingId, other.MappingId, StringComparison.Ordinal))
            {
                differences.Add(
                    $"{label}: mapping for {pair.Key} differs ({leftLabel}={pair.Value.MappingId} {rightLabel}={other.MappingId})");
            }
        }

        foreach (var pair in right.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!left.ContainsKey(pair.Key))
            {
                differences.Add($"{label}: {pair.Key} is only in {rightLabel}");
            }
        }
    }

    private static string SourceKey(PhysicalInputId source) =>
        $"{source.DeviceId}:{source.SemanticId ?? $"{source.InputKind}:{source.NativeCode}:{source.SubIndex}"}";

    private static Dictionary<string, T> ToLibraryMap<T>(IEnumerable<T>? items, Func<T, string> idSelector)
    {
        var map = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (items is null)
        {
            return map;
        }

        foreach (var item in items)
        {
            if (item is null)
            {
                continue;
            }

            var id = idSelector(item)?.Trim();
            if (!string.IsNullOrEmpty(id))
            {
                map.TryAdd(id, item);
            }
        }

        return map;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = 64,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class CompositionDocument
    {
        public string Format { get; set; } = FormatName;

        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        public uint? SelectedSlot { get; set; }

        public Dictionary<uint, string>? SlotProfiles { get; set; }

        public List<MappingProfileStore.MappingProfileDto>? Profiles { get; set; }

        public List<MappingProfileStore.MappingGroupDto>? MappingGroups { get; set; }

        public List<MappingProfileStore.AnalogConfigDto>? AnalogConfigs { get; set; }

        public List<MappingProfileStore.SlotDeviceAssignmentDto>? DeviceAssignments { get; set; }

        public List<MappingProfileStore.DeviceGroupDto>? DeviceGroups { get; set; }

        public List<MappingProfileStore.DeviceAssignmentConfigurationDto>? DeviceAssignmentConfigurations { get; set; }
    }
}

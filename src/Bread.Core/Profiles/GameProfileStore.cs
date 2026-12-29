namespace Bread.Core.Profiles;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Loads and saves <see cref="GameProfile"/> collections as JSON or YAML. Saves are atomic
/// and keep the previous file as a <c>.bak</c> backup; a corrupt main file is recovered from
/// a valid backup on load.
/// </summary>
public sealed class GameProfileStore
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public GameProfileStore()
    {
        Profiles = new List<GameProfile>();
    }

    public GameProfileStore(IEnumerable<GameProfile> profiles)
    {
        Profiles = profiles?.ToList() ?? throw new ArgumentNullException(nameof(profiles));
    }

    public List<GameProfile> Profiles { get; }

    /// <summary>Gets the backup path used by <see cref="Save"/> and recovery.</summary>
    public static string GetBackupPath(string path) => path + ".bak";

    /// <summary>Gets whether the last <see cref="Load"/> recovered from the backup file.</summary>
    public bool LastLoadRecoveredFromBackup { get; private set; }

    /// <summary>Gets the last validation result produced by <see cref="Save"/> or <see cref="Load"/>.</summary>
    public GameProfileValidationResult? LastValidation { get; private set; }

    /// <summary>Loads profiles from a <c>.json</c>, <c>.yaml</c> or <c>.yml</c> file.</summary>
    public void Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        LastLoadRecoveredFromBackup = false;
        try
        {
            var text = File.ReadAllText(path);
            var loaded = Parse(path, text);
            ApplyLoaded(loaded);
        }
        catch (Exception mainError) when (mainError is IOException or UnauthorizedAccessException or FormatException or JsonException or InvalidDataException)
        {
            var backupPath = GetBackupPath(path);
            if (!File.Exists(backupPath))
            {
                throw;
            }

            try
            {
                var backupText = File.ReadAllText(backupPath);
                var recovered = Parse(path, backupText);
                ApplyLoaded(recovered);
                LastLoadRecoveredFromBackup = true;
            }
            catch (Exception backupError)
            {
                // Never overwrite an existing backup from a failed recovery attempt.
                throw new InvalidOperationException(
                    $"Game profiles file is unreadable and the backup is invalid: {mainError.Message}",
                    new AggregateException(mainError, backupError));
            }
        }
    }

    /// <summary>Saves profiles atomically using the format implied by the file extension.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var validation = GameProfileValidator.Validate(Profiles);
        LastValidation = validation;
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                $"Game profiles are invalid: {string.Join("; ", validation.Errors)}");
        }

        var text = IsYamlPath(path) ? ToYaml(Profiles) : ToJson(Profiles);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(fullPath))
        {
            File.Copy(fullPath, GetBackupPath(fullPath), overwrite: true);
        }

        var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(text);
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

    /// <summary>Returns the first enabled profile matching the process name, or <see langword="null"/>.</summary>
    public GameProfile? FindForProcess(string? processName) =>
        Profiles.FirstOrDefault(p => p.MatchesProcess(processName));

    public static bool IsYamlPath(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".yml", StringComparison.OrdinalIgnoreCase);
    }

    public static string ToJson(IEnumerable<GameProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return JsonSerializer.Serialize(
            new GameProfileDocument { SchemaVersion = CurrentSchemaVersion, Profiles = profiles.ToList() },
            JsonOptions);
    }

    public static List<GameProfile> FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<GameProfile>();
        }

        var document = JsonSerializer.Deserialize<GameProfileDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("Game profile JSON document is empty.");
        if (document.SchemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Game profile schema version {document.SchemaVersion} is newer than supported version {CurrentSchemaVersion}.");
        }

        return (document.Profiles ?? new List<GameProfile>())
            .Select(NormalizeProfile)
            .ToList();
    }

    /// <summary>
    /// Writes the profile collection as a small, human-editable YAML document.
    /// </summary>
    public static string ToYaml(IEnumerable<GameProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        var builder = new StringBuilder();
        builder.AppendLine("profiles:");

        foreach (var profile in profiles)
        {
            builder.Append("  - name: ").AppendLine(Quote(profile.Name));
            builder.Append("    preset: ").AppendLine(Quote(profile.PresetName ?? string.Empty));
            if (!string.IsNullOrWhiteSpace(profile.PresetFile))
            {
                builder.Append("    presetFile: ").AppendLine(Quote(profile.PresetFile));
            }

            builder.Append("    enabled: ").AppendLine(profile.Enabled ? "true" : "false");
            if (profile.Priority != 0)
            {
                builder.Append("    priority: ").AppendLine(profile.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            WriteList(builder, "processes", profile.Processes);
            if (profile.Executables.Count > 0)
            {
                WriteList(builder, "executables", profile.Executables);
            }

            if (profile.Launchers.Count > 0)
            {
                WriteList(builder, "launchers", profile.Launchers);
            }

            if (profile.SlotNumbers.Count > 0)
            {
                builder.AppendLine("    slots:");
                foreach (var slot in profile.SlotNumbers)
                {
                    builder.Append("      - ").AppendLine(slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>
    /// Parses the subset of YAML produced by <see cref="ToYaml"/>: a top-level
    /// <c>profiles</c> list with scalar properties and list properties (<c>processes</c>,
    /// <c>executables</c>, <c>launchers</c>, <c>slots</c>).
    /// </summary>
    public static List<GameProfile> FromYaml(string yaml)
    {
        var profiles = new List<GameProfile>();
        if (string.IsNullOrWhiteSpace(yaml))
        {
            return profiles;
        }

        GameProfile? current = null;
        var listProperty = string.Empty;

        foreach (var rawLine in yaml.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
        {
            var line = StripComment(rawLine);
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var indent = CountIndent(line);
            var content = line.Trim();

            if (indent == 0)
            {
                listProperty = string.Empty;
                if (!content.Equals("profiles:", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException($"Unexpected top-level YAML content: '{content}'.");
                }

                continue;
            }

            if (content.StartsWith("- ", StringComparison.Ordinal) && indent <= 4 && IsProfileStart(indent, content))
            {
                listProperty = string.Empty;
                current = new GameProfile();
                profiles.Add(current);
                ApplyProperty(current, content[2..], ref listProperty);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            if (content.StartsWith("- ", StringComparison.Ordinal) && listProperty.Length > 0)
            {
                var item = Unquote(content[2..].Trim());
                AppendListItem(current, listProperty, item);
                continue;
            }

            if (indent <= 4)
            {
                listProperty = string.Empty;
            }

            ApplyProperty(current, content, ref listProperty);
        }

        return profiles.Select(NormalizeProfile).ToList();
    }

    private static void WriteList(StringBuilder builder, string key, List<string> values)
    {
        if (values.Count == 0)
        {
            builder.Append("    ").Append(key).AppendLine(": []");
            return;
        }

        builder.Append("    ").Append(key).AppendLine(":");
        foreach (var value in values)
        {
            builder.Append("      - ").AppendLine(Quote(value));
        }
    }

    private static List<GameProfile> Parse(string path, string text)
    {
        var loaded = IsYamlPath(path) ? FromYaml(text) : FromJson(text);
        var validation = GameProfileValidator.Validate(loaded);
        if (!validation.IsValid)
        {
            throw new InvalidDataException($"Game profiles are invalid: {string.Join("; ", validation.Errors)}");
        }

        return loaded;
    }

    private void ApplyLoaded(List<GameProfile> loaded)
    {
        LastValidation = GameProfileValidator.Validate(loaded);
        Profiles.Clear();
        Profiles.AddRange(loaded);
    }

    private static GameProfile NormalizeProfile(GameProfile profile)
    {
        profile.Name ??= string.Empty;
        profile.Processes ??= new List<string>();
        profile.Executables ??= new List<string>();
        profile.Launchers ??= new List<string>();
        profile.SlotNumbers ??= new List<uint>();
        return profile;
    }

    private static void AppendListItem(GameProfile profile, string listProperty, string item)
    {
        if (string.IsNullOrWhiteSpace(item))
        {
            return;
        }

        switch (listProperty)
        {
            case "processes":
                profile.Processes.Add(item);
                break;
            case "executables":
                profile.Executables.Add(item);
                break;
            case "launchers":
                profile.Launchers.Add(item);
                break;
            case "slots":
                if (uint.TryParse(item, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var slot))
                {
                    profile.SlotNumbers.Add(slot);
                }
                else
                {
                    throw new FormatException($"Invalid slot number '{item}' in game profile YAML.");
                }

                break;
        }
    }

    private static bool IsProfileStart(int indent, string content)
    {
        var remainder = content[2..];
        return indent <= 2 || remainder.StartsWith("name:", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyProperty(GameProfile profile, string content, ref string listProperty)
    {
        var separator = content.IndexOf(':');
        if (separator < 0)
        {
            return;
        }

        var key = content[..separator].Trim();
        var value = content[(separator + 1)..].Trim();
        var lowerKey = key.ToLowerInvariant();

        if (lowerKey is "processes" or "executables" or "launchers" or "slots" or "slotnumbers")
        {
            listProperty = lowerKey == "slotnumbers" ? "slots" : lowerKey;
            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                foreach (var raw in value[1..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    AppendListItem(profile, listProperty, Unquote(raw));
                }

                listProperty = string.Empty;
            }
            else if (value.Length > 0)
            {
                AppendListItem(profile, listProperty, Unquote(value));
                listProperty = string.Empty;
            }

            return;
        }

        listProperty = string.Empty;
        switch (lowerKey)
        {
            case "name":
                profile.Name = Unquote(value);
                break;
            case "preset":
            case "presetname":
                profile.PresetName = NullIfEmpty(Unquote(value));
                break;
            case "presetfile":
                profile.PresetFile = NullIfEmpty(Unquote(value));
                break;
            case "enabled":
                profile.Enabled = !value.Equals("false", StringComparison.OrdinalIgnoreCase)
                    && !value.Equals("0", StringComparison.Ordinal);
                break;
            case "priority":
                if (int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var priority))
                {
                    profile.Priority = priority;
                }
                else
                {
                    throw new FormatException($"Invalid priority '{value}' in game profile YAML.");
                }

                break;
        }
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static int CountIndent(string line)
    {
        var count = 0;
        while (count < line.Length && line[count] == ' ')
        {
            count++;
        }

        return count;
    }

    private static string StripComment(string line)
    {
        var inSingle = false;
        var inDouble = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
            }
            else if (c == '"' && !inSingle && (i == 0 || line[i - 1] != '\\'))
            {
                inDouble = !inDouble;
            }
            else if (c == '#' && !inSingle && !inDouble && (i == 0 || char.IsWhiteSpace(line[i - 1])))
            {
                return line[..i];
            }
        }

        return line;
    }

    private static string Quote(string value)
    {
        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return "\"" + escaped + "\"";
    }

    private static string Unquote(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1]
                .Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal);
        }

        if (trimmed.Length >= 2 && trimmed[0] == '\'' && trimmed[^1] == '\'')
        {
            return trimmed[1..^1].Replace("''", "'", StringComparison.Ordinal);
        }

        if (trimmed.Equals("null", StringComparison.OrdinalIgnoreCase) || trimmed == "~")
        {
            return string.Empty;
        }

        return trimmed;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class GameProfileDocument
    {
        public int SchemaVersion { get; set; } = GameProfileStore.CurrentSchemaVersion;

        public List<GameProfile> Profiles { get; set; } = new();
    }
}

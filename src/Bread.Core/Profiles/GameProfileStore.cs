namespace Bread.Core.Profiles;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Loads and saves <see cref="GameProfile"/> collections as JSON or YAML and resolves
/// which profile applies to a running process.
/// </summary>
public sealed class GameProfileStore
{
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

    /// <summary>Loads profiles from a <c>.json</c>, <c>.yaml</c> or <c>.yml</c> file.</summary>
    public void Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var text = File.ReadAllText(path);
        var loaded = IsYamlPath(path) ? FromYaml(text) : FromJson(text);
        Profiles.Clear();
        Profiles.AddRange(loaded);
    }

    /// <summary>Saves profiles using the format implied by the file extension.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var text = IsYamlPath(path) ? ToYaml(Profiles) : ToJson(Profiles);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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
        return JsonSerializer.Serialize(new GameProfileDocument { Profiles = profiles.ToList() }, JsonOptions);
    }

    public static List<GameProfile> FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<GameProfile>();
        }

        var document = JsonSerializer.Deserialize<GameProfileDocument>(json, JsonOptions);
        return document?.Profiles ?? new List<GameProfile>();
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
            if (profile.Processes.Count == 0)
            {
                builder.AppendLine("    processes: []");
            }
            else
            {
                builder.AppendLine("    processes:");
                foreach (var process in profile.Processes)
                {
                    builder.Append("      - ").AppendLine(Quote(process));
                }
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>
    /// Parses the subset of YAML produced by <see cref="ToYaml"/>: a top-level
    /// <c>profiles</c> list with scalar properties and a <c>processes</c> list.
    /// </summary>
    public static List<GameProfile> FromYaml(string yaml)
    {
        var profiles = new List<GameProfile>();
        if (string.IsNullOrWhiteSpace(yaml))
        {
            return profiles;
        }

        GameProfile? current = null;
        var inProcesses = false;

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
                inProcesses = false;
                if (!content.Equals("profiles:", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException($"Unexpected top-level YAML content: '{content}'.");
                }

                continue;
            }

            if (content.StartsWith("- ", StringComparison.Ordinal) && indent <= 4 && IsProfileStart(indent, content))
            {
                inProcesses = false;
                current = new GameProfile();
                profiles.Add(current);
                ApplyProperty(current, content[2..], ref inProcesses, indent);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            if (content.StartsWith("- ", StringComparison.Ordinal) && inProcesses)
            {
                var process = Unquote(content[2..].Trim());
                if (!string.IsNullOrWhiteSpace(process))
                {
                    current.Processes.Add(process);
                }

                continue;
            }

            if (inProcesses && indent <= 4)
            {
                inProcesses = false;
            }

            ApplyProperty(current, content, ref inProcesses, indent);
        }

        return profiles;
    }

    private static bool IsProfileStart(int indent, string content)
    {
        var remainder = content[2..];
        return indent <= 2 || remainder.StartsWith("name:", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyProperty(GameProfile profile, string content, ref bool inProcesses, int indent)
    {
        var separator = content.IndexOf(':');
        if (separator < 0)
        {
            return;
        }

        var key = content[..separator].Trim();
        var value = content[(separator + 1)..].Trim();

        if (key.Equals("processes", StringComparison.OrdinalIgnoreCase))
        {
            if (value.StartsWith('[') && value.EndsWith(']'))
            {
                foreach (var item in value[1..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var process = Unquote(item);
                    if (!string.IsNullOrWhiteSpace(process))
                    {
                        profile.Processes.Add(process);
                    }
                }

                inProcesses = false;
            }
            else if (value.Length == 0)
            {
                inProcesses = true;
            }

            return;
        }

        inProcesses = false;
        switch (key.ToLowerInvariant())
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
        public List<GameProfile> Profiles { get; set; } = new();
    }
}

namespace Bread.Core.Preset;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Serializes a <see cref="Preset"/> to and from JSON (for export, sharing and
/// per-game profile files). Enums are written as readable names.
/// </summary>
public static class PresetJsonSerializer
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static string ToJson(Preset preset, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var options = indented ? Options : new JsonSerializerOptions(Options) { WriteIndented = false };
        return JsonSerializer.Serialize(preset, options);
    }

    public static Preset FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidOperationException("Preset JSON is empty.");
        }

        return JsonSerializer.Deserialize<Preset>(json, Options)
            ?? throw new InvalidOperationException("Preset JSON is empty or invalid.");
    }

    private static JsonSerializerOptions CreateOptions()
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
}

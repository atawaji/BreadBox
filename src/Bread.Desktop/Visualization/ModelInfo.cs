namespace Bread.Desktop.Visualization;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Media3D;

/// <summary>
/// Metadata for a single mesh part inside a 3D controller/keyboard model, as stored in the
/// reference <c>info.json</c> files that accompany the OBJ artwork.
/// </summary>
public sealed class ModelPartInfo
{
    public int Index { get; init; }

    public string FileName { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string InputBinding { get; init; } = string.Empty;

    public int ParentIndex { get; init; } = -1;

    public Color Color { get; init; } = Colors.Gray;

    public Vector3D Position { get; init; }

    public Vector3D Travel { get; init; }

    public Vector3D Rotation { get; init; }

    public Vector3D PivotOffset { get; init; }

    public double TriggerMax { get; init; }

    public double StickMax { get; init; }

    public double Specular { get; init; } = 0.1;

    public double Shininess { get; init; } = 32.0;

    public bool Visible { get; init; } = true;

    public bool IsTrigger { get; init; }

    public bool IsTouchpad { get; init; }
}

/// <summary>
/// Parsed model manifest (<c>info.json</c>) describing the parts, their bindings and colors.
/// </summary>
public sealed class ModelInfo
{
    private ModelInfo(
        IReadOnlyList<ModelPartInfo> parts,
        Color globalColor,
        string source,
        string description,
        string author,
        string license)
    {
        Parts = parts;
        GlobalColor = globalColor;
        Source = source;
        Description = description;
        Author = author;
        License = license;
    }

    public IReadOnlyList<ModelPartInfo> Parts { get; }

    public Color GlobalColor { get; }

    /// <summary>Original download/source URL recorded by the model author.</summary>
    public string Source { get; }

    /// <summary>Model author credit text recorded in the manifest.</summary>
    public string Description { get; }

    /// <summary>Author name recorded in the manifest (or parsed from the description).</summary>
    public string Author { get; }

    /// <summary>Licence / credit terms recorded in the manifest.</summary>
    public string License { get; }

    public static ModelInfo Load(string path)
    {
        var json = File.ReadAllText(path);
        return Parse(json);
    }

    public static ModelInfo Parse(string json)
    {
        json = json.TrimStart('\uFEFF');
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });

        var root = document.RootElement;
        var globalColor = root.TryGetProperty("global_material", out var globalMaterial) && globalMaterial.ValueKind == JsonValueKind.Object
            ? ReadColor(globalMaterial, "color", Color.FromRgb(77, 77, 77))
            : Color.FromRgb(77, 77, 77);

        var parts = new List<ModelPartInfo>();
        if (root.TryGetProperty("parts", out var partsElement) && partsElement.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var element in partsElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    index++;
                    continue;
                }

                parts.Add(new ModelPartInfo
                {
                    Index = index,
                    FileName = ReadString(element, "filename"),
                    Name = ReadString(element, "name"),
                    InputBinding = ReadString(element, "input_binding"),
                    ParentIndex = ReadInt(element, "parent", -1),
                    Color = ReadColor(element, "color", globalColor),
                    Position = ReadVector(element, "position"),
                    Travel = ReadVector(element, "travel"),
                    Rotation = ReadVector(element, "rotation"),
                    PivotOffset = ReadVector(element, "pivot_offset"),
                    TriggerMax = ReadDouble(element, "trigger_max"),
                    StickMax = ReadDouble(element, "stick_max"),
                    Specular = ReadDouble(element, "specular", 0.1),
                    Shininess = ReadDouble(element, "shininess", 32.0),
                    Visible = ReadBool(element, "visible", true),
                    IsTrigger = ReadBool(element, "isTrigger", false),
                    IsTouchpad = ReadBool(element, "isTouchpad", false),
                });
                index++;
            }
        }

        return new ModelInfo(
            parts,
            globalColor,
            ReadString(root, "source"),
            ReadString(root, "description"),
            ReadString(root, "author"),
            ReadString(root, "license"));
    }

    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int ReadInt(JsonElement element, string name, int fallback)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            return fallback;
        }

        if (value.TryGetInt32(out var integer))
        {
            return integer;
        }

        return value.TryGetDouble(out var real) ? (int)Math.Round(real) : fallback;
    }

    private static double ReadDouble(JsonElement element, string name, double fallback = 0.0)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            return fallback;
        }

        return value.TryGetDouble(out var real) ? real : fallback;
    }

    private static bool ReadBool(JsonElement element, string name, bool fallback)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };
    }

    private static Vector3D ReadVector(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return default;
        }

        double x = 0, y = 0, z = 0;
        var ordinal = 0;
        foreach (var component in value.EnumerateArray())
        {
            var parsed = component.ValueKind == JsonValueKind.Number && component.TryGetDouble(out var real) ? real : 0.0;
            switch (ordinal)
            {
                case 0: x = parsed; break;
                case 1: y = parsed; break;
                case 2: z = parsed; break;
            }

            ordinal++;
        }

        return new Vector3D(x, y, z);
    }

    private static Color ReadColor(JsonElement element, string name, Color fallback)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return fallback;
        }

        double r = 0, g = 0, b = 0;
        var ordinal = 0;
        foreach (var component in value.EnumerateArray())
        {
            var parsed = component.ValueKind == JsonValueKind.Number && component.TryGetDouble(out var real) ? real : 0.0;
            switch (ordinal)
            {
                case 0: r = parsed; break;
                case 1: g = parsed; break;
                case 2: b = parsed; break;
            }

            ordinal++;
        }

        return Color.FromRgb(ToByte(r), ToByte(g), ToByte(b));
    }

    private static byte ToByte(double value) =>
        (byte)Math.Round(Math.Clamp(value, 0.0, 1.0) * 255.0, MidpointRounding.AwayFromZero);
}

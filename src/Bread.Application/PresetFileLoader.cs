namespace Bread.Application;

using System.Xml;
using System.Xml.Serialization;
using Bread.Core.Preset;

/// <summary>
/// Loads a standalone preset file referenced by a game profile. JSON is detected by the
/// <c>.json</c> extension or a leading <c>{</c>; everything else is treated as XML with
/// either a <c>&lt;preset&gt;</c> or <c>&lt;Preset&gt;</c> root element.
/// </summary>
public static class PresetFileLoader
{
    public static Preset Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Preset file was not found: {path}", path);
        }

        return Parse(File.ReadAllText(path), path);
    }

    public static Preset Parse(string content, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var trimmed = content.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (trimmed.Length == 0)
        {
            throw new InvalidOperationException("Preset file is empty.");
        }

        if (trimmed[0] == '{' || string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return PresetJsonSerializer.FromJson(trimmed);
            }
            catch (System.Text.Json.JsonException exception)
            {
                throw new InvalidOperationException("Preset file is not a valid JSON preset document.", exception);
            }
        }

        return FromXml(trimmed);
    }

    public static Preset FromXml(string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        Exception? lastError = null;
        foreach (var rootName in new[] { "preset", "Preset" })
        {
            try
            {
                var serializer = new XmlSerializer(typeof(Preset), new XmlRootAttribute(rootName));
                using var reader = XmlReader.Create(
                    new StringReader(xml),
                    new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null,
                        IgnoreComments = true,
                        IgnoreWhitespace = true
                    });

                if (serializer.Deserialize(reader) is Preset preset)
                {
                    return preset;
                }
            }
            catch (InvalidOperationException exception)
            {
                lastError = exception;
            }
        }

        throw new InvalidOperationException("Preset file is not a valid preset XML document.", lastError);
    }
}

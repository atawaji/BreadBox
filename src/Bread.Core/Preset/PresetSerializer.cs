namespace Bread.Core.Preset;

using System.Xml.Serialization;

/// <summary>
/// Serializes an individual <see cref="Preset"/> to XML (used for change detection and diagnostics).
/// </summary>
public static class PresetSerializer
{
    public static string ToXml(this Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        var serializer = new XmlSerializer(typeof(Preset));
        using var writer = new StringWriter();
        serializer.Serialize(writer, preset);
        return writer.ToString();
    }
}

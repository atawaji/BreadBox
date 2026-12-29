namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Xml.Serialization;

/// <summary>
/// Root of the <c>splitter_presets.xml</c> file and owner of the preset collection.
/// </summary>
/// <remarks>
/// The XML layout is kept compatible with presets saved by earlier versions of Keyboard Splitter.
/// The <c>schemaVersion</c> root attribute records the document format; older files without it
/// load as version 1 and are migrated automatically.
/// </remarks>
[Serializable]
[XmlType("preset_data")]
public class PresetData
{
    public const int CurrentSchemaVersion = 2;

    public PresetData()
    {
        Presets = new ObservableCollection<Preset>();
        InsertImmutablePresets(this);
    }

    [XmlAttribute("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [XmlElement("preset")]
    public ObservableCollection<Preset> Presets { get; set; }

    public static PresetData Deserialize(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Presets file was not found.", path);
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var data = PresetXmlSerializer.Deserialize(stream);

        // Protected presets are never persisted; always re-insert the current built-in versions.
        var array = new Preset[data.Presets.Count];
        data.Presets.CopyTo(array, 0);
        foreach (var item in array)
        {
            if (Preset.ImmutablePresets.Any(x => string.Equals(x.Name, item.Name, StringComparison.InvariantCultureIgnoreCase)))
            {
                data.Presets.Remove(item);
            }
        }

        InsertImmutablePresets(data);
        data.SchemaVersion = CurrentSchemaVersion;
        return data;
    }

    public void Serialize(string path)
    {
        var filteredData = CreatePersistableCopy();
        var serializer = new XmlSerializer(GetType());
        using var writer = new StreamWriter(path, append: false, encoding: Encoding.Unicode);
        serializer.Serialize(writer, filteredData);
    }

    /// <summary>
    /// Serializes to a temporary file in the same directory, flushes it to disk and
    /// atomically moves it over the target path. Prevents partial writes from corrupting
    /// the presets file.
    /// </summary>
    public void SerializeAtomically(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            var filteredData = CreatePersistableCopy();
            var serializer = new XmlSerializer(GetType());
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Encoding.Unicode, bufferSize: 4096, leaveOpen: true))
            {
                serializer.Serialize(writer, filteredData);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private PresetData CreatePersistableCopy()
    {
        var filteredPresets = new ObservableCollection<Preset>();
        foreach (var preset in Presets)
        {
            if (Preset.ImmutablePresets.Any(x => string.Equals(x.Name, preset.Name, StringComparison.InvariantCultureIgnoreCase)))
            {
                continue;
            }

            filteredPresets.Add(preset);
        }

        return new PresetData
        {
            SchemaVersion = CurrentSchemaVersion,
            Presets = filteredPresets,
        };
    }

    private static void InsertImmutablePresets(PresetData data)
    {
        for (var i = 0; i < Preset.ImmutablePresets.Count; i++)
        {
            data.Presets.Insert(i, Preset.ImmutablePresets[i]);
        }
    }
}

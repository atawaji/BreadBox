namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

/// <summary>
/// Root of the <c>splitter_presets.xml</c> file and owner of the preset collection.
/// </summary>
/// <remarks>
/// The XML layout is kept compatible with presets saved by earlier versions of Keyboard Splitter.
/// </remarks>
[Serializable]
[XmlType("preset_data")]
public class PresetData
{
    public PresetData()
    {
        Presets = new ObservableCollection<Preset>();
        InsertImmutablePresets(this);
    }

    [XmlElement("preset")]
    public ObservableCollection<Preset> Presets { get; set; }

    public static PresetData Deserialize(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Presets file was not found.", path);
        }

        var serializer = new XmlSerializer(typeof(PresetData));
        serializer.UnknownNode += (_, _) =>
            throw new InvalidOperationException("Deserialize found unknown node.");

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true
        });

        if (serializer.Deserialize(reader) is not PresetData data)
        {
            throw new InvalidOperationException("Presets file is empty or invalid.");
        }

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
        return data;
    }

    public void Serialize(string path)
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

        var filteredData = new PresetData { Presets = filteredPresets };

        var serializer = new XmlSerializer(GetType());
        using var writer = new StreamWriter(path, append: false, encoding: Encoding.Unicode);
        serializer.Serialize(writer, filteredData);
    }

    /// <summary>
    /// Serializes to a temporary file in the same directory, then atomically moves it to
    /// the target path. Prevents partial writes from corrupting the presets file.
    /// </summary>
    public void SerializeAtomically(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty;
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(path)}.tmp");

        try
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

            var filteredData = new PresetData { Presets = filteredPresets };

            var serializer = new XmlSerializer(GetType());
            using var writer = new StreamWriter(tempPath, append: false, encoding: Encoding.Unicode);
            serializer.Serialize(writer, filteredData);
            writer.Flush();

            if (File.Exists(path))
            {
                File.Delete(path);
            }

            File.Move(tempPath, path);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    private static void InsertImmutablePresets(PresetData data)
    {
        for (var i = 0; i < Preset.ImmutablePresets.Count; i++)
        {
            data.Presets.Insert(i, Preset.ImmutablePresets[i]);
        }
    }
}

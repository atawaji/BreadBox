namespace Bread.Core.Preset;

using System.Xml.Serialization;
using Bread.Core.Domain;

/// <summary>
/// A combination of keys that, while all held together, presses a single Xbox button.
/// The keys listed in <see cref="Keys"/> are reserved for the chord and are not translated
/// through the regular bindings.
/// </summary>
[XmlType("chord")]
public class PresetChord : PresetElementBase
{
    private uint _button;
    private string _keys = string.Empty;

    public PresetChord()
    {
    }

    public PresetChord(uint button, params InputKey[] keys)
    {
        Button = button;
        Keys = FormatKeys(keys);
    }

    [XmlAttribute("button")]
    public uint Button
    {
        get => _button;
        set
        {
            EnsureMutable();
            _button = value;
        }
    }

    /// <summary>
    /// Gets or sets the comma-separated <see cref="InputKey"/> names (or numeric values)
    /// that make up the chord.
    /// </summary>
    [XmlAttribute("keys")]
    public string Keys
    {
        get => _keys;
        set
        {
            EnsureMutable();
            _keys = value ?? string.Empty;
        }
    }

    /// <summary>
    /// Parses <see cref="Keys"/> into the list of keys that must be held simultaneously.
    /// Unknown or empty tokens are ignored.
    /// </summary>
    public IReadOnlyList<InputKey> GetKeys() => ParseKeys(Keys);

    public static string FormatKeys(IEnumerable<InputKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return string.Join(',', keys.Select(static key => key.ToString()));
    }

    public static IReadOnlyList<InputKey> ParseKeys(string? keys)
    {
        if (string.IsNullOrWhiteSpace(keys))
        {
            return Array.Empty<InputKey>();
        }

        var result = new List<InputKey>();
        foreach (var token in keys.Split(new[] { ',', ';', '|', '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<InputKey>(token, ignoreCase: true, out var key)
                && key != InputKey.None
                && !result.Contains(key))
            {
                result.Add(key);
            }
        }

        return result;
    }

    public override string ToString() => $"{Button} <- {Keys}";
}

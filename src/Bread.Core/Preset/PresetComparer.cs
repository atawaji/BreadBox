namespace Bread.Core.Preset;

using System.Globalization;
using System.Text;
using Bread.Core.Analog;

/// <summary>Result of comparing a baseline preset with a modified copy.</summary>
public sealed class PresetComparison
{
    public PresetComparison(IReadOnlyList<string> differences)
    {
        Differences = differences;
    }

    public IReadOnlyList<string> Differences { get; }

    public bool AreEqual => Differences.Count == 0;

    public bool HasChanges => Differences.Count > 0;

    public string Summary => AreEqual
        ? "No changes."
        : $"{Differences.Count} change(s): {string.Join("; ", Differences)}";
}

/// <summary>
/// Deterministic, human-readable comparison of two presets. Used for change tracking
/// against the saved file copy and for showing what a reset would discard.
/// </summary>
public static class PresetComparer
{
    public static PresetComparison Compare(Preset baseline, Preset current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);

        var differences = new List<string>();
        if (!string.Equals(baseline.Name, current.Name, StringComparison.Ordinal))
        {
            differences.Add($"Name: '{baseline.Name}' -> '{current.Name}'");
        }

        if (baseline.SocdMode != current.SocdMode)
        {
            differences.Add($"SOCD mode: {baseline.SocdMode} -> {current.SocdMode}");
        }

        CompareByKey(
            "Button",
            baseline.Buttons,
            current.Buttons,
            b => b.Button.ToString(CultureInfo.InvariantCulture),
            b => b.Key.ToString(),
            differences);
        CompareByKey(
            "Trigger",
            baseline.Triggers,
            current.Triggers,
            t => t.Trigger.ToString(CultureInfo.InvariantCulture),
            t => t.Key.ToString(),
            differences);
        CompareByKey(
            "Axis",
            baseline.Axes,
            current.Axes,
            a => $"{a.Axis}/{a.Value}",
            a => a.Key.ToString(),
            differences);
        CompareByKey(
            "D-pad",
            baseline.Dpads,
            current.Dpads,
            d => d.Direction.ToString(CultureInfo.InvariantCulture),
            d => d.Key.ToString(),
            differences);
        CompareByKey(
            "Custom",
            baseline.CustomFunctions,
            current.CustomFunctions,
            c => c.Function.ToString(CultureInfo.InvariantCulture),
            c => c.Key.ToString(),
            differences);
        CompareByKey(
            "Chord",
            baseline.Chords,
            current.Chords,
            c => c.Button.ToString(CultureInfo.InvariantCulture),
            c => NormalizeChordKeys(c),
            differences);
        CompareByKey(
            "Toggle",
            baseline.Toggles,
            current.Toggles,
            t => t.Button.ToString(CultureInfo.InvariantCulture),
            t => t.Key.ToString(),
            differences);
        CompareByKey(
            "Macro",
            baseline.Macros,
            current.Macros,
            m => m.Key.ToString(),
            DescribeMacro,
            differences);
        CompareByKey(
            "Full rotation",
            baseline.FullRotations,
            current.FullRotations,
            r => $"{r.Stick}/{r.Direction}",
            r => r.Key.ToString(),
            differences);

        if (!CircularEqual(baseline.CircularMotion, current.CircularMotion))
        {
            differences.Add("Circular motion settings changed");
        }

        return new PresetComparison(differences);
    }

    public static bool AreEqual(Preset first, Preset second) => Compare(first, second).AreEqual;

    private static void CompareByKey<T>(
        string label,
        IEnumerable<T> baseline,
        IEnumerable<T> current,
        Func<T, string> keySelector,
        Func<T, string> valueSelector,
        List<string> differences)
    {
        var before = ToDictionary(baseline, keySelector, valueSelector);
        var after = ToDictionary(current, keySelector, valueSelector);

        foreach (var pair in before)
        {
            if (!after.TryGetValue(pair.Key, out var value))
            {
                differences.Add($"{label} {pair.Key}: removed");
            }
            else if (!string.Equals(pair.Value, value, StringComparison.Ordinal))
            {
                differences.Add($"{label} {pair.Key}: {pair.Value} -> {value}");
            }
        }

        foreach (var pair in after)
        {
            if (!before.ContainsKey(pair.Key))
            {
                differences.Add($"{label} {pair.Key}: added ({pair.Value})");
            }
        }
    }

    private static Dictionary<string, string> ToDictionary<T>(
        IEnumerable<T> items,
        Func<T, string> keySelector,
        Func<T, string> valueSelector)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var item in items)
        {
            var key = keySelector(item);
            if (result.ContainsKey(key))
            {
                index++;
                key = $"{key}#{index}";
            }

            result[key] = valueSelector(item);
        }

        return result;
    }

    private static string NormalizeChordKeys(PresetChord chord)
    {
        var keys = chord.GetKeys().Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal);
        return string.Join("+", keys);
    }

    private static string DescribeMacro(PresetMacro macro)
    {
        var builder = new StringBuilder();
        builder.Append(macro.IsToggle ? "toggle[" : "once[");
        builder.AppendJoin(",", macro.Steps.Select(s => $"{s.Function}:{s.HoldMilliseconds}:{s.DelayMilliseconds}"));
        builder.Append(']');
        return builder.ToString();
    }

    private static bool CircularEqual(AnalogCircularMotionProfile? left, AnalogCircularMotionProfile? right)
    {
        var a = left ?? new AnalogCircularMotionProfile();
        var b = right ?? new AnalogCircularMotionProfile();
        return StickEqual(a.LeftStick, b.LeftStick) && StickEqual(a.RightStick, b.RightStick);
    }

    private static bool StickEqual(StickCircularMotionSettings? left, StickCircularMotionSettings? right)
    {
        var a = left ?? new StickCircularMotionSettings();
        var b = right ?? new StickCircularMotionSettings();
        return a.Enabled == b.Enabled
            && a.Direction == b.Direction
            && a.DurationMode == b.DurationMode
            && a.HalfTurnDurationMs.Equals(b.HalfTurnDurationMs)
            && a.AngularSpeedDegreesPerSecond.Equals(b.AngularSpeedDegreesPerSecond)
            && a.Easing == b.Easing
            && a.CustomAcceleration.Equals(b.CustomAcceleration)
            && a.CustomDeceleration.Equals(b.CustomDeceleration)
            && a.InterruptionPolicy == b.InterruptionPolicy
            && a.QueueCapacity == b.QueueCapacity
            && a.EnableKey == b.EnableKey
            && a.EnableKeyMode == b.EnableKeyMode;
    }
}

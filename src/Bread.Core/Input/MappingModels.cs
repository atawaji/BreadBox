namespace Bread.Core.Input;

using System.Diagnostics;

/// <summary>
/// The direction of a mapping.
/// </summary>
public enum MappingDirection
{
    /// <summary>Physical keyboard input → virtual gamepad control.</summary>
    KeyboardToGamepad,

    /// <summary>Physical gamepad control → keyboard key output.</summary>
    GamepadToKeyboard,
}

/// <summary>
/// The type of a mapping target action.
/// </summary>
public enum TargetActionType
{
    VirtualGamepadButton,
    VirtualGamepadAxis,
    VirtualGamepadTrigger,
    VirtualGamepadDpad,
    KeyboardKey,
}

/// <summary>
/// A typed target action for a mapping.
/// </summary>
public readonly record struct TargetAction
{
    public TargetAction(TargetActionType type, uint controlId, string? label = null)
    {
        Type = type;
        ControlId = controlId;
        Label = label;
    }

    public TargetActionType Type { get; }
    public uint ControlId { get; }
    public string? Label { get; }

    /// <summary>
    /// Optional layout-independent semantic id of the target control (for example
    /// <c>Pad.FaceSouth</c>). Lets runtime execution and highlights follow the same physical
    /// control across Xbox and DualSense layouts.
    /// </summary>
    public string? SemanticId { get; init; }

    public override string ToString() =>
        $"{Type}:{ControlId}" + (Label is { } l ? $" ({l})" : string.Empty);
}

/// <summary>
/// A single input-to-action mapping.
/// </summary>
public sealed class InputMapping
{
    public InputMapping(
        string mappingId,
        PhysicalInputId sourceInputId,
        TargetAction targetAction,
        MappingDirection direction,
        bool enabled = true)
    {
        MappingId = mappingId ?? throw new ArgumentNullException(nameof(mappingId));
        SourceInputId = sourceInputId;
        TargetAction = targetAction;
        Direction = direction;
        Enabled = enabled;
        CreatedAt = Stopwatch.GetTimestamp();
    }

    public string MappingId { get; }

    public PhysicalInputId SourceInputId { get; }

    public TargetAction TargetAction { get; set; }

    public MappingDirection Direction { get; }

    public bool Enabled { get; set; }

    public long CreatedAt { get; }

    /// <summary>Last time this mapping was activated by physical input.</summary>
    public long LastActivatedAt { get; set; }

    public override string ToString() =>
        $"{SourceInputId} → {TargetAction} ({Direction})";
}

/// <summary>
/// A collection of mappings for a profile, with validation.
/// </summary>
public sealed class MappingProfile
{
    private readonly object _profileSync = new();
    private readonly Dictionary<string, InputMapping> _mappings = new();

    public MappingProfile(
        string profileId,
        string name,
        string keyboardLayoutId,
        string controllerVisualLayoutId,
        int schemaVersion = 1,
        string? selectedPhysicalDeviceId = null)
    {
        ProfileId = profileId ?? throw new ArgumentNullException(nameof(profileId));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        KeyboardLayoutId = keyboardLayoutId ?? throw new ArgumentNullException(nameof(keyboardLayoutId));
        ControllerVisualLayoutId = controllerVisualLayoutId ?? throw new ArgumentNullException(nameof(controllerVisualLayoutId));
        SchemaVersion = schemaVersion;
        SelectedPhysicalDeviceId = selectedPhysicalDeviceId;
    }

    public string ProfileId { get; }
    public string Name { get; set; }
    public string KeyboardLayoutId { get; set; }
    public string ControllerVisualLayoutId { get; set; }
    public int SchemaVersion { get; set; }
    public string? SelectedPhysicalDeviceId { get; set; }

    public IReadOnlyList<InputMapping> Mappings
    {
        get
        {
            lock (_profileSync)
            {
                return _mappings.Values.ToList();
            }
        }
    }

    public void AddOrUpdate(InputMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        lock (_profileSync)
        {
            _mappings[mapping.MappingId] = mapping;
        }
    }

    public bool Remove(string mappingId)
    {
        lock (_profileSync)
        {
            return _mappings.Remove(mappingId);
        }
    }

    public InputMapping? Find(string mappingId)
    {
        lock (_profileSync)
        {
            return _mappings.TryGetValue(mappingId, out var mapping) ? mapping : null;
        }
    }

    public InputMapping? FindBySource(PhysicalInputId sourceInputId)
    {
        lock (_profileSync)
        {
            return _mappings.Values.FirstOrDefault(m => m.SourceInputId.Equals(sourceInputId));
        }
    }

    /// <summary>Validates all mappings and returns any errors.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        IReadOnlyList<InputMapping> snapshot;
        lock (_profileSync)
        {
            snapshot = _mappings.Values.ToList();
        }

        // Check for duplicate source assignments (same physical input mapped twice)
        var duplicateSources = snapshot
            .GroupBy(m => m.SourceInputId)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in duplicateSources)
        {
            errors.Add($"Duplicate source assignment: {group.Key} mapped {group.Count()} times.");
        }

        // Check for mappings referencing unknown layout controls
        foreach (var mapping in snapshot)
        {
            if (mapping.TargetAction.ControlId == 0 && mapping.TargetAction.Type != TargetActionType.KeyboardKey)
            {
                errors.Add($"Mapping {mapping.MappingId} has an invalid target control ID.");
            }
        }

        return errors;
    }

    public void Clear()
    {
        lock (_profileSync)
        {
            _mappings.Clear();
        }
    }
}

namespace Bread.Core.Input;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;

/// <summary>
/// The direction of a mapping.
/// </summary>
public enum MappingDirection
{
    /// <summary>Physical keyboard input → virtual gamepad control.</summary>
    KeyboardToGamepad,

    /// <summary>Physical gamepad control → keyboard key output.</summary>
    GamepadToKeyboard,

    /// <summary>Physical mouse button, wheel or relative movement → virtual gamepad control.</summary>
    MouseToGamepad,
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
    VirtualGamepadFullRotation,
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

    /// <summary>
    /// For axis targets only: negates the produced axis value. Lets a keyboard key drive the
    /// negative direction of a stick axis (for example S on Left Stick Y).
    /// </summary>
    public bool AxisInversion { get; init; }

    public override string ToString() =>
        $"{Type}:{ControlId}" + (Label is { } l ? $" ({l})" : string.Empty)
        + (AxisInversion ? " [inverted]" : string.Empty);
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
        bool enabled = true,
        int priority = 0)
    {
        MappingId = mappingId ?? throw new ArgumentNullException(nameof(mappingId));
        SourceInputId = sourceInputId;
        TargetAction = targetAction;
        Direction = direction;
        Enabled = enabled;
        Priority = priority;
        CreatedAt = Stopwatch.GetTimestamp();
    }

    public string MappingId { get; }

    public PhysicalInputId SourceInputId { get; }

    public TargetAction TargetAction { get; set; }

    public MappingDirection Direction { get; }

    public bool Enabled { get; set; }

    /// <summary>
    /// Conflict priority (0..100). When two enabled mappings in the same profile target
    /// the same analogue control, the higher priority wins; ties fall back to the larger
    /// absolute value and then deterministic mapping id ordering.
    /// </summary>
    public int Priority { get; set; }

    public long CreatedAt { get; }

    private long _lastActivatedAt;

    /// <summary>Last time this mapping was activated by physical input.</summary>
    public long LastActivatedAt
    {
        get => Interlocked.Read(ref _lastActivatedAt);
        set => Interlocked.Exchange(ref _lastActivatedAt, value);
    }

    /// <summary>Records an activation using the supplied monotonic timestamp.</summary>
    public void MarkActivated(long timestamp) => Interlocked.Exchange(ref _lastActivatedAt, timestamp);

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
        int schemaVersion = MappingProfileStore.CurrentSchemaVersion,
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

    /// <summary>Software calibration and response configuration applied to the virtual controller.</summary>
    public AnalogCalibrationProfile AnalogCalibration { get; set; } = new();

    /// <summary>Source arbitration policy for the left and right analogue sticks.</summary>
    public AnalogArbitrationProfile AnalogArbitration { get; set; } = new();

    /// <summary>Default mouse-to-stick configuration for this mapping profile.</summary>
    public MouseStickOptions MouseStick { get; set; } = new();

    /// <summary>Per-profile mouse model layout corrections (part overrides and hidden controls).</summary>
    public MouseLayoutProfile MouseLayout { get; set; } = new();

    /// <summary>
    /// Context layers that temporarily add or override base mappings. Empty for legacy profiles,
    /// which behave as base mappings only.
    /// </summary>
    public List<MappingContext> Contexts { get; set; } = new();

    /// <summary>
    /// Optional single-parent profile id. The parent chain is resolved root first, then the
    /// child's groups and own mappings overlay it (schema 6, phase 5D composition).
    /// </summary>
    public string? ParentProfileId { get; set; }

    /// <summary>
    /// Reusable mapping group ids applied by this profile in list order before its own
    /// mappings. A later group or own mapping with the same source overrides earlier ones.
    /// </summary>
    public List<string> MappingGroupIds { get; set; } = new();

    /// <summary>
    /// Optional reusable analogue configuration id. When absent the nearest ancestor's
    /// referenced configuration applies, otherwise the profile's inline calibration is used.
    /// </summary>
    public string? AnalogConfigId { get; set; }

    /// <summary>
    /// Optional per-game mouse-to-stick overrides keyed by game profile name or process name.
    /// </summary>
    public Dictionary<string, MouseStickOptions> GameMouseStickProfiles { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional software calibrations keyed by output backend id (for example <c>hidmaestro</c>
    /// or <c>xinput</c>). The generic calibration remains the fallback.
    /// </summary>
    public Dictionary<string, AnalogCalibrationProfile> BackendAnalogCalibrations { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Resolves the software calibration to use for the given output backend.</summary>
    public AnalogCalibrationProfile GetAnalogCalibration(string? backendId)
    {
        if (string.IsNullOrWhiteSpace(backendId))
        {
            return AnalogCalibration;
        }

        lock (_profileSync)
        {
            return BackendAnalogCalibrations.TryGetValue(backendId.Trim(), out var calibration)
                ? calibration
                : AnalogCalibration;
        }
    }

    public void SetBackendCalibration(string backendId, AnalogCalibrationProfile calibration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        ArgumentNullException.ThrowIfNull(calibration);
        lock (_profileSync)
        {
            BackendAnalogCalibrations[backendId.Trim()] = calibration;
        }
    }

    /// <summary>Removes a per-backend calibration override so the default calibration applies again.</summary>
    public bool RemoveBackendCalibration(string backendId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        lock (_profileSync)
        {
            return BackendAnalogCalibrations.Remove(backendId.Trim());
        }
    }

    public void SetGameMouseStick(string gameKey, MouseStickOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameKey);
        ArgumentNullException.ThrowIfNull(options);
        lock (_profileSync)
        {
            GameMouseStickProfiles[gameKey.Trim()] = options;
        }
    }

    /// <summary>Removes a per-game mouse-to-stick override so the profile default applies again.</summary>
    public bool RemoveGameMouseStick(string gameKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameKey);
        lock (_profileSync)
        {
            return GameMouseStickProfiles.Remove(gameKey.Trim());
        }
    }

    /// <summary>
    /// Resolves the mouse-to-stick options for a game profile/process name, falling back to
    /// the profile default.
    /// </summary>
    public MouseStickOptions ResolveMouseStick(string? gameKey)
    {
        if (!string.IsNullOrWhiteSpace(gameKey))
        {
            lock (_profileSync)
            {
                if (GameMouseStickProfiles.TryGetValue(gameKey.Trim(), out var options))
                {
                    return options;
                }
            }
        }

        return MouseStick;
    }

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

    /// <summary>
    /// Validates the profile metadata and all mappings, returning actionable errors.
    /// An empty list means the profile can be saved and activated safely.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ProfileId))
        {
            errors.Add("Profile id must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Profile name must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(KeyboardLayoutId))
        {
            errors.Add("Profile keyboard layout id must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(ControllerVisualLayoutId))
        {
            errors.Add("Profile controller layout id must not be empty.");
        }

        IReadOnlyList<InputMapping> snapshot;
        lock (_profileSync)
        {
            snapshot = _mappings.Values.ToList();
        }

        // Check for duplicate source assignments (same physical input mapped twice)
        this.CheckDuplicateSources(snapshot, errors);

        foreach (var mapping in snapshot)
        {
            ValidateMapping(mapping, errors);
        }

        ValidateContexts(errors);

        if (AnalogCalibration is null)
        {
            errors.Add("Analog calibration configuration is missing.");
        }
        else
        {
            errors.AddRange(AnalogCalibration.Validate());
        }

        if (AnalogArbitration is null)
        {
            errors.Add("Analog source arbitration configuration is missing.");
        }
        else
        {
            errors.AddRange(AnalogArbitration.Validate());
        }

        if (MouseStick is null)
        {
            errors.Add("Mouse-to-stick configuration is missing.");
        }
        else
        {
            errors.AddRange(MouseStick.Validate("Mouse-to-stick"));
        }

        Dictionary<string, MouseStickOptions> gameProfiles;
        Dictionary<string, AnalogCalibrationProfile> backendCalibrations;
        lock (_profileSync)
        {
            gameProfiles = new Dictionary<string, MouseStickOptions>(GameMouseStickProfiles, StringComparer.OrdinalIgnoreCase);
            backendCalibrations = new Dictionary<string, AnalogCalibrationProfile>(BackendAnalogCalibrations, StringComparer.OrdinalIgnoreCase);
        }

        foreach (var pair in gameProfiles)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                errors.Add("A per-game mouse-to-stick profile has an empty game key.");
                continue;
            }

            if (pair.Value is null)
            {
                errors.Add($"Per-game mouse-to-stick profile '{pair.Key}' is missing its configuration.");
                continue;
            }

            errors.AddRange(pair.Value.Validate($"Mouse-to-stick '{pair.Key}'"));
        }

        foreach (var pair in backendCalibrations)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                errors.Add("A backend analogue calibration has an empty backend id.");
                continue;
            }

            if (pair.Value is null)
            {
                errors.Add($"Backend analogue calibration '{pair.Key}' is missing its configuration.");
                continue;
            }

            errors.AddRange(pair.Value.Validate().Select(error => $"Backend calibration '{pair.Key}': {error}"));
        }

        if (MouseLayout is null)
        {
            errors.Add("Mouse layout configuration is missing.");
        }
        else
        {
            errors.AddRange(MouseLayout.Validate());
        }

        return errors;
    }

    private void ValidateContexts(List<string> errors)
    {
        var contextIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var context in Contexts)
        {
            if (context is null)
            {
                errors.Add("A mapping context entry is missing.");
                continue;
            }

            var label = string.IsNullOrWhiteSpace(context.Name) ? context.Id : context.Name;
            if (string.IsNullOrWhiteSpace(context.Id))
            {
                errors.Add($"Mapping context '{label}' must have an id.");
            }
            else if (!contextIds.Add(context.Id.Trim()))
            {
                errors.Add($"Duplicate mapping context id '{context.Id}'.");
            }

            if (string.IsNullOrWhiteSpace(context.Name))
            {
                errors.Add($"Mapping context '{context.Id}' must have a name.");
            }

            if (context.Priority is < 0 or > 100)
            {
                errors.Add($"Mapping context '{label}' has priority {context.Priority}; expected a value between 0 and 100.");
            }

            if (context.Activation is MappingContextActivationKind.ModifiersHeld or MappingContextActivationKind.Toggle
                && context.Modifiers.Count == 0)
            {
                errors.Add($"Mapping context '{label}' must list at least one modifier key.");
            }

            if (context.Modifiers.Distinct().Count() != context.Modifiers.Count)
            {
                errors.Add($"Mapping context '{label}' has duplicate modifier keys.");
            }

            foreach (var modifier in context.Modifiers)
            {
                if (modifier == InputKey.None || !Enum.IsDefined(modifier))
                {
                    errors.Add($"Mapping context '{label}' has invalid modifier key '{modifier}'.");
                }
            }

            if (context.Activation == MappingContextActivationKind.ApplicationState
                && context.RequiredStates == MappingApplicationStates.None)
            {
                errors.Add($"Mapping context '{label}' must select at least one application state.");
            }

            var sources = new HashSet<PhysicalInputId>();
            foreach (var mapping in context.Mappings)
            {
                if (!sources.Add(mapping.SourceInputId))
                {
                    errors.Add($"Mapping context '{label}' assigns {mapping.SourceInputId} more than once.");
                }

                ValidateMapping(mapping, errors);
            }
        }
    }

    private void CheckDuplicateSources(IReadOnlyList<InputMapping> snapshot, List<string> errors)
    {
        var duplicateSources = snapshot
            .GroupBy(m => m.SourceInputId)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in duplicateSources)
        {
            var ids = string.Join(", ", group.Select(m => $"'{m.MappingId}'"));
            errors.Add(
                $"Duplicate source assignment: {group.Key} is mapped by {group.Count()} mappings ({ids}). " +
                "Keep one mapping per physical input.");
        }
    }

    internal static void ValidateMapping(InputMapping mapping, List<string> errors)
    {
        var id = string.IsNullOrWhiteSpace(mapping.MappingId) ? "<unnamed>" : mapping.MappingId;

        if (string.IsNullOrWhiteSpace(mapping.MappingId))
        {
            errors.Add("A mapping has an empty mapping id.");
        }

        if (string.IsNullOrWhiteSpace(mapping.SourceInputId.DeviceId))
        {
            errors.Add($"Mapping '{id}' has an empty source device id.");
        }

        if (!Enum.IsDefined(mapping.Direction))
        {
            errors.Add($"Mapping '{id}' has an unknown direction '{mapping.Direction}'.");
        }

        if (mapping.Priority is < 0 or > 100)
        {
            errors.Add($"Mapping '{id}' has priority {mapping.Priority}; expected a value between 0 and 100.");
        }

        var action = mapping.TargetAction;
        if (!Enum.IsDefined(action.Type))
        {
            errors.Add($"Mapping '{id}' has an unknown target action type '{action.Type}'.");
            return;
        }

        if (mapping.Direction == MappingDirection.GamepadToKeyboard)
        {
            if (action.Type != TargetActionType.KeyboardKey)
            {
                errors.Add(
                    $"Mapping '{id}' maps a controller input to keyboard output, so its target must be KeyboardKey " +
                    $"but was {action.Type}.");
                return;
            }

            if (action.ControlId is 0 or > ushort.MaxValue)
            {
                errors.Add(
                    $"Mapping '{id}' has invalid keyboard target control id {action.ControlId}; " +
                    "expected an InputKey value between 1 and 65535.");
            }
            else if (!Enum.IsDefined(typeof(InputKey), (ushort)action.ControlId))
            {
                errors.Add($"Mapping '{id}' targets unknown keyboard key {(InputKey)(ushort)action.ControlId}.");
            }

            return;
        }

        if (mapping.Direction == MappingDirection.MouseToGamepad)
        {
            if (!MouseControls.IsMouseDevice(mapping.SourceInputId.DeviceId))
            {
                errors.Add(
                    $"Mapping '{id}' is a mouse mapping but its source device id is " +
                    $"'{mapping.SourceInputId.DeviceId}'; expected '{MouseControls.DeviceId}' or a mouse device key.");
                return;
            }

            var mouseSource = mapping.SourceInputId.SemanticId;
            if (!MouseControls.IsMovementSource(mapping.SourceInputId)
                && !MouseControls.TryGetBySemantic(mouseSource, out _))
            {
                errors.Add($"Mapping '{id}' has an unknown mouse source; expected a Mouse.* control id.");
                return;
            }

            if (MouseControls.IsMovementSource(mapping.SourceInputId))
            {
                if (action.Type != TargetActionType.VirtualGamepadAxis)
                {
                    errors.Add(
                        $"Mapping '{id}' maps relative mouse movement, so its target must be a stick axis " +
                        $"(VirtualGamepadAxis) but was {action.Type}.");
                    return;
                }

                var movementSemantic = MappingTargetSemantics.ResolveSemanticId(action);
                var expectsX = string.Equals(mouseSource, MouseControls.MoveX, StringComparison.OrdinalIgnoreCase);
                var validAxis = expectsX
                    ? movementSemantic is "Pad.LeftStickX" or "Pad.RightStickX"
                    : movementSemantic is "Pad.LeftStickY" or "Pad.RightStickY";
                if (movementSemantic is null || !validAxis)
                {
                    errors.Add(
                        $"Mapping '{id}' maps {(expectsX ? "horizontal (X)" : "vertical (Y)")} mouse movement to " +
                        $"'{movementSemantic ?? action.Label ?? action.ControlId.ToString()}'; movement X must target a stick X " +
                        "axis and movement Y a stick Y axis.");
                    return;
                }

                return;
            }
        }
        else if (mapping.Direction == MappingDirection.KeyboardToGamepad
            && MouseControls.IsMouseDevice(mapping.SourceInputId.DeviceId))
        {
            errors.Add($"Mapping '{id}' has a mouse source but uses the keyboard direction; use MouseToGamepad.");
            return;
        }

        if (mapping.Direction == MappingDirection.MouseToGamepad
            && action.Type == TargetActionType.KeyboardKey)
        {
            errors.Add($"Mapping '{id}' maps mouse input to the controller, so its target cannot be KeyboardKey.");
            return;
        }

        if (mapping.Direction != MappingDirection.KeyboardToGamepad
            && mapping.Direction != MappingDirection.MouseToGamepad)
        {
            return;
        }

        if (action.Type == TargetActionType.KeyboardKey)
        {
            errors.Add(
                $"Mapping '{id}' maps input to the controller, so its target cannot be KeyboardKey.");
            return;
        }

        if (action.ControlId == 0)
        {
            errors.Add($"Mapping '{id}' has an invalid target control id 0.");
            return;
        }

        if (MappingTargetSemantics.TryResolve(action, out var target))
        {
            var expectedType = MappingTargetSemantics.ToActionType(target.Kind);
            if (action.Type != expectedType)
            {
                errors.Add(
                    $"Mapping '{id}' targets {MappingTargetSemantics.ResolveSemanticId(action)} which is a " +
                    $"{expectedType}, but the target type is {action.Type}.");
            }

            return;
        }

        var semantic = MappingTargetSemantics.ResolveSemanticId(action);
        if (!string.IsNullOrWhiteSpace(semantic))
        {
            errors.Add(
                $"Mapping '{id}' targets unknown controller control '{semantic}'. " +
                $"Supported semantic ids: {string.Join(", ", MappingTargetSemantics.GetSemanticIds(ResolvedTargetKind.Button).Concat(MappingTargetSemantics.GetSemanticIds(ResolvedTargetKind.Trigger)).Concat(MappingTargetSemantics.GetSemanticIds(ResolvedTargetKind.Dpad)).Concat(MappingTargetSemantics.GetSemanticIds(ResolvedTargetKind.Axis)).Concat(MappingTargetSemantics.GetSemanticIds(ResolvedTargetKind.Rotation)))}.");
        }
        else
        {
            errors.Add(
                $"Mapping '{id}' has no resolvable controller target; set a known semantic id " +
                $"(for example Pad.FaceSouth) or a recognized display label.");
        }
    }

    public void Clear()
    {
        lock (_profileSync)
        {
            _mappings.Clear();
        }
    }
}

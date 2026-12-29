namespace Bread.Core.Input;

/// <summary>
/// The current mode of the mapping editor state machine.
/// </summary>
public enum MappingEditorMode
{
    /// <summary>No selection in progress.</summary>
    Idle,

    /// <summary>User selected a source control, waiting for target.</summary>
    SelectingSource,

    /// <summary>User selected a source, now selecting a target.</summary>
    SelectingTarget,

    /// <summary>Waiting for the next physical input (detect mode).</summary>
    DetectingPhysicalInput,

    /// <summary>Editing an existing mapping's properties.</summary>
    EditingExistingMapping,
}

/// <summary>
/// The result of a mapping validation attempt.
/// </summary>
public sealed class MappingValidationResult
{
    public MappingValidationResult(bool isValid, string? errorMessage = null)
    {
        IsValid = isValid;
        ErrorMessage = errorMessage;
    }

    public bool IsValid { get; }
    public string? ErrorMessage { get; }

    public static MappingValidationResult Valid() => new(true);
    public static MappingValidationResult Invalid(string errorMessage) => new(false, errorMessage);
}

/// <summary>
/// State machine for the click-to-map workflow.
/// </summary>
/// <remarks>
/// Tracks selection, mapping direction, pending source/target, detect mode,
/// and validation errors. Owns mapping create/update/delete operations.
/// </remarks>
public sealed class MappingEditorState
{
    private readonly MappingProfile _profile;
    private readonly VisualLayoutRegistry _layoutRegistry;
    private PhysicalInputId? _pendingSource;
    private PhysicalInputId? _pendingTarget;
    private MappingDirection _pendingDirection;
    private string? _detectTargetControlId;
    private InputMapping? _editingMapping;

    public MappingEditorState(MappingProfile profile, VisualLayoutRegistry layoutRegistry)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _layoutRegistry = layoutRegistry ?? throw new ArgumentNullException(nameof(layoutRegistry));
    }

    public MappingEditorMode Mode { get; private set; } = MappingEditorMode.Idle;

    public PhysicalInputId? SelectedSource => _pendingSource;
    public PhysicalInputId? SelectedTarget => _pendingTarget;
    public MappingDirection PendingDirection => _pendingDirection;

    public bool IsDetecting => Mode == MappingEditorMode.DetectingPhysicalInput;
    public string? DetectTargetControlId => _detectTargetControlId;

    public InputMapping? EditingMapping => _editingMapping;

    public IReadOnlyList<InputMapping> Mappings => _profile.Mappings;

    /// <summary>Starts selecting a source control for a new mapping.</summary>
    public void StartSelectingSource(MappingDirection direction)
    {
        Mode = MappingEditorMode.SelectingSource;
        _pendingDirection = direction;
        _pendingSource = null;
        _pendingTarget = null;
        _editingMapping = null;
    }

    /// <summary>Selects a source control. Transitions to SelectingTarget.</summary>
    public MappingValidationResult SelectSource(PhysicalInputId sourceInputId)
    {
        if (Mode != MappingEditorMode.SelectingSource && Mode != MappingEditorMode.DetectingPhysicalInput)
        {
            return MappingValidationResult.Invalid("Not in source selection mode.");
        }

        _pendingSource = sourceInputId;
        Mode = MappingEditorMode.SelectingTarget;
        return MappingValidationResult.Valid();
    }

    /// <summary>Selects a target control and creates/updates the mapping.</summary>
    public MappingValidationResult SelectTarget(PhysicalInputId targetInputId, TargetAction targetAction)
    {
        if (Mode != MappingEditorMode.SelectingTarget || _pendingSource is null)
        {
            return MappingValidationResult.Invalid("Not in target selection mode or no source selected.");
        }

        // Replacing an existing mapping for this source keeps its id and priority.
        var existing = _profile.FindBySource(_pendingSource.Value);
        var previousEditing = _editingMapping;
        var mappingId = existing?.MappingId ?? Guid.NewGuid().ToString("N");
        var newMapping = new InputMapping(
            mappingId,
            _pendingSource.Value,
            targetAction,
            _pendingDirection,
            enabled: true,
            priority: existing?.Priority ?? 0);

        _profile.AddOrUpdate(newMapping);

        var validationErrors = _profile.Validate();
        if (validationErrors.Count > 0)
        {
            // Roll back the tentative mapping so an invalid target never stays persisted or
            // highlighted in the profile while the user retries target selection.
            if (existing is not null)
            {
                _profile.AddOrUpdate(existing);
            }
            else
            {
                _profile.Remove(mappingId);
            }

            _editingMapping = previousEditing;
            return MappingValidationResult.Invalid(string.Join("; ", validationErrors));
        }

        _editingMapping = newMapping;
        Mode = MappingEditorMode.Idle;
        _pendingSource = null;
        _pendingTarget = null;
        return MappingValidationResult.Valid();
    }

    /// <summary>Starts detect-input mode for a given control.</summary>
    public void StartDetecting(string? targetControlId)
    {
        Mode = MappingEditorMode.DetectingPhysicalInput;
        _detectTargetControlId = targetControlId;
    }

    /// <summary>Completes detect mode with the detected physical input.</summary>
    public MappingValidationResult CompleteDetect(PhysicalInputId detectedInputId, TargetAction targetAction)
    {
        if (Mode != MappingEditorMode.DetectingPhysicalInput)
        {
            return MappingValidationResult.Invalid("Not in detect mode.");
        }

        // Detect mode has no pre-selected direction; derive it from the detected target
        // type so a controller-to-keyboard detection is not validated as keyboard-to-gamepad.
        _pendingDirection = targetAction.Type == TargetActionType.KeyboardKey
            ? MappingDirection.GamepadToKeyboard
            : MappingDirection.KeyboardToGamepad;

        var result = SelectSource(detectedInputId);
        if (!result.IsValid) return result;

        var completed = SelectTarget(detectedInputId, targetAction);
        if (completed.IsValid)
        {
            _detectTargetControlId = null;
        }

        return completed;
    }

    /// <summary>Cancels the current operation and returns to idle.</summary>
    public void Cancel()
    {
        Mode = MappingEditorMode.Idle;
        _pendingSource = null;
        _pendingTarget = null;
        _editingMapping = null;
        _detectTargetControlId = null;
    }

    /// <summary>Clears the mapping for the given source input.</summary>
    public bool ClearMapping(PhysicalInputId sourceInputId)
    {
        var mapping = _profile.FindBySource(sourceInputId);
        if (mapping is null) return false;

        _profile.Remove(mapping.MappingId);
        if (_editingMapping?.MappingId == mapping.MappingId)
        {
            _editingMapping = null;
        }
        return true;
    }

    /// <brief>Enables or disables a mapping.</brief>
    public bool SetMappingEnabled(string mappingId, bool enabled)
    {
        var mapping = _profile.Find(mappingId);
        if (mapping is null) return false;

        mapping.Enabled = enabled;
        return true;
    }
}

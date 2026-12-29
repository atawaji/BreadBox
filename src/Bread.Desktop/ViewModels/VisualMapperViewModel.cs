namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.Commands;

/// <summary>Which stick axis a mapper click targets when a stick control is selected.</summary>
public enum StickAxisTarget
{
    X,
    Y,
}

/// <summary>
/// View model for the visual keyboard/mapper workspace.
/// Drives the real 3D keyboard and controller models side by side, exposes per-key and
/// per-control visual states (hover, selected, pressed, mapped), and implements the
/// click-to-map workflow in both directions.
/// </summary>
public sealed class VisualMapperViewModel : ObservableObject, IDisposable
{
    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly InputStateStore _inputStateStore;
    private readonly VisualLayoutRegistry _layoutRegistry;
    private readonly MappingProfile _profile;
    private readonly MappingEditorState _editor;

    private readonly ObservableCollection<VisualKeyState> _keyStates = new();
    private readonly ObservableCollection<VisualControlState> _controlStates = new();
    private readonly Dictionary<InputKey, VisualKeyState> _keysByInputKey = new();
    private readonly Dictionary<string, VisualControlState> _controlsById = new();

    private VisualKeyState? _selectedKey;
    private VisualControlState? _selectedControl;
    private string _searchText = string.Empty;
    private string _statusMessage = "Ready.";
    private bool _isDetecting;
    private string _detectPrompt = "Select a control to begin mapping.";
    private StickAxisTarget _selectedStickAxis = StickAxisTarget.X;

    public VisualMapperViewModel(
        BreadHost host,
        StatusReporter setStatus,
        InputStateStore inputStateStore,
        VisualLayoutRegistry layoutRegistry,
        MappingProfile profile)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        _inputStateStore = inputStateStore ?? throw new ArgumentNullException(nameof(inputStateStore));
        _layoutRegistry = layoutRegistry ?? throw new ArgumentNullException(nameof(layoutRegistry));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));

        _editor = new MappingEditorState(_profile, _layoutRegistry);

        // Initialize layouts
        _layoutRegistry.Register(AnsiKeyboardLayout.Create());
        _layoutRegistry.Register(IsoKeyboardLayout.Create());
        _layoutRegistry.Register(XboxControllerLayout.Create());
        _layoutRegistry.Register(DualSenseControllerLayout.Create());

        var initialKeyboardLayout = _layoutRegistry.GetKeyboardLayout(profile.KeyboardLayoutId)
            ?? _layoutRegistry.GetKeyboardLayout(AnsiKeyboardLayout.LayoutId)!;
        SelectedKeyboardLayout = initialKeyboardLayout;
        var initialControllerLayout = _layoutRegistry.GetControllerLayout(profile.ControllerVisualLayoutId)
            ?? _layoutRegistry.GetControllerLayout(XboxControllerLayout.LayoutId)!;
        SelectedControllerLayout = initialControllerLayout;
        StatusMessage = "Ready.";

        // Subscribe to live input
        _host.InputManager.InputActivity += OnInputActivity;
        _inputStateStore.StateChanged += OnInputStateChanged;

        // Commands
        SelectKeyCommand = new RelayCommand<InputKey>(key => SelectKey(key));
        SelectControlCommand = new RelayCommand<string>(id => SelectControl(id));
        DetectInputCommand = new RelayCommand(() => StartDetect(), () => !_isDetecting);
        CancelCommand = new RelayCommand(CancelMapping);
        ClearMappingCommand = new RelayCommand<InputKey>(key => ClearKeyMapping(key),
            key => _selectedKey is not null);
        ClearSelectedMappingCommand = new RelayCommand(() => ClearSelectedMapping(),
            () => _selectedKey is not null || _selectedControl is not null);
        ClearAllMappingsCommand = new RelayCommand(ClearAllMappings, () => _profile.Mappings.Count > 0);
        SaveProfileCommand = new RelayCommand(SaveProfile);
        StartKeyboardToGamepadCommand = new RelayCommand(() => StartMapping(MappingDirection.KeyboardToGamepad));
        StartGamepadToKeyboardCommand = new RelayCommand(() => StartMapping(MappingDirection.GamepadToKeyboard));
    }

    // Layouts
    private KeyboardLayoutDefinition? _selectedKeyboardLayout;
    public KeyboardLayoutDefinition SelectedKeyboardLayout
    {
        get => _selectedKeyboardLayout!;
        set
        {
            if (value is null || ReferenceEquals(_selectedKeyboardLayout, value))
            {
                return;
            }

            if (SetProperty(ref _selectedKeyboardLayout, value))
            {
                _profile.KeyboardLayoutId = value.LayoutId;
                RebuildKeyboardKeys();
                StatusMessage = $"Keyboard layout: {value.DisplayName}";
            }
        }
    }

    private ControllerLayoutDefinition? _selectedControllerLayout;
    public ControllerLayoutDefinition SelectedControllerLayout
    {
        get => _selectedControllerLayout!;
        set
        {
            if (value is null || ReferenceEquals(_selectedControllerLayout, value))
            {
                return;
            }

            if (SetProperty(ref _selectedControllerLayout, value))
            {
                _profile.ControllerVisualLayoutId = value.LayoutId;
                RebuildControllerControls();
                StatusMessage = $"Controller layout: {value.DisplayName}";
            }
        }
    }

    public IReadOnlyList<KeyboardLayoutDefinition> KeyboardLayouts =>
        _layoutRegistry.KeyboardLayouts;

    public IReadOnlyList<ControllerLayoutDefinition> ControllerLayouts =>
        _layoutRegistry.ControllerLayouts;

    // Visual states
    public ObservableCollection<VisualKeyState> KeyStates => _keyStates;
    public ObservableCollection<VisualControlState> ControlStates => _controlStates;

    // Selection
    public VisualKeyState? SelectedKey
    {
        get => _selectedKey;
        set
        {
            if (SetProperty(ref _selectedKey, value))
            {
                ClearMappingCommand?.RaiseCanExecuteChanged();
                ClearSelectedMappingCommand?.RaiseCanExecuteChanged();
                UpdateMappingHighlights();
                OnPropertyChanged(nameof(SelectionSummary));
            }
        }
    }

    public VisualControlState? SelectedControl
    {
        get => _selectedControl;
        set
        {
            if (SetProperty(ref _selectedControl, value))
            {
                ClearSelectedMappingCommand?.RaiseCanExecuteChanged();
                UpdateMappingHighlights();
                OnPropertyChanged(nameof(SelectionSummary));
            }
        }
    }

    /// <summary>Human readable summary of the currently selected key or controller control.</summary>
    public string SelectionSummary
    {
        get
        {
            if (_selectedKey is not null)
            {
                return $"Keyboard key: {_selectedKey.Label}";
            }

            if (_selectedControl is not null)
            {
                return _selectedControl.Definition.ControlType == ControllerControlType.Stick
                    ? $"Controller control: {_selectedControl.Label} ({GetSelectedAxisLabel(_selectedControl.Definition)})"
                    : $"Controller control: {_selectedControl.Label}";
            }

            return "Nothing selected - click a key or controller control to inspect it.";
        }
    }

    /// <summary>
    /// Chooses which axis of a stick control a keyboard-to-gamepad mapping targets.
    /// Applies to subsequent stick target selections; existing mappings are not rewritten.
    /// </summary>
    public StickAxisTarget SelectedStickAxis
    {
        get => _selectedStickAxis;
        set
        {
            if (SetProperty(ref _selectedStickAxis, value))
            {
                OnPropertyChanged(nameof(SelectedStickAxisIndex));
                OnPropertyChanged(nameof(SelectionSummary));
                UpdateMappingHighlights();
                StatusMessage = $"Stick target axis: {(value == StickAxisTarget.Y ? "Y" : "X")}";
            }
        }
    }

    /// <summary>Two-way index adapter for the mapper axis selector (0 = X, 1 = Y).</summary>
    public int SelectedStickAxisIndex
    {
        get => _selectedStickAxis == StickAxisTarget.Y ? 1 : 0;
        set => SelectedStickAxis = value == 1 ? StickAxisTarget.Y : StickAxisTarget.X;
    }

    // Editor state
    public MappingEditorMode EditorMode => _editor.Mode;

    public bool IsCapturing => _isDetecting;

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string DetectPrompt
    {
        get => _detectPrompt;
        private set => SetProperty(ref _detectPrompt, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplySearchFilter();
            }
        }
    }

    public IReadOnlyList<InputMapping> Mappings => _editor.Mappings;

    /// <summary>Human readable mapping count for the mapper inspector.</summary>
    public string MappingSummary => _profile.Mappings.Count == 1
        ? "1 mapping"
        : $"{_profile.Mappings.Count} mappings";

    // Commands
    public RelayCommand<InputKey> SelectKeyCommand { get; }
    public RelayCommand<string> SelectControlCommand { get; }
    public RelayCommand DetectInputCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand<InputKey> ClearMappingCommand { get; }
    public RelayCommand ClearSelectedMappingCommand { get; }
    public RelayCommand ClearAllMappingsCommand { get; }
    public RelayCommand SaveProfileCommand { get; }
    public RelayCommand StartKeyboardToGamepadCommand { get; }
    public RelayCommand StartGamepadToKeyboardCommand { get; }

    // Layout selection
    public void SelectKeyboardLayout(KeyboardLayoutDefinition layout)
    {
        SelectedKeyboardLayout = layout;
        _setStatus($"Keyboard layout: {layout.DisplayName}");
    }

    public void SelectControllerLayout(ControllerLayoutDefinition layout)
    {
        SelectedControllerLayout = layout;
        _setStatus($"Controller layout: {layout.DisplayName}");
    }

    // Key selection (click-to-map source or target)
    public void SelectKey(InputKey key)
    {
        if (!_keysByInputKey.TryGetValue(key, out var keyState))
        {
            return;
        }

        if (_editor.Mode == MappingEditorMode.SelectingSource)
        {
            if (_editor.PendingDirection != MappingDirection.KeyboardToGamepad)
            {
                StatusMessage = "Select a controller control as the source.";
                return;
            }

            SelectedControl = null;
            SelectedKey = keyState;
            var physicalId = keyState.Definition.ToPhysicalInputId("keyboard");
            var result = _editor.SelectSource(physicalId);
            if (result.IsValid)
            {
                StatusMessage = $"Source: {keyState.Label}. Choose a controller control as target.";
                keyState.IsSelected = true;
            }
            else
            {
                StatusMessage = result.ErrorMessage ?? "Invalid source.";
            }

            return;
        }

        if (_editor.Mode == MappingEditorMode.SelectingTarget && _editor.SelectedSource is { } source)
        {
            if (_editor.PendingDirection != MappingDirection.GamepadToKeyboard)
            {
                StatusMessage = "Choose a controller control as the target.";
                return;
            }

            SelectedControl = null;
            SelectedKey = keyState;
            var targetPhysicalId = keyState.Definition.ToPhysicalInputId("keyboard");
            var targetAction = new TargetAction(TargetActionType.KeyboardKey, (uint)key, keyState.Label);
            var result = _editor.SelectTarget(targetPhysicalId, targetAction);
            if (result.IsValid)
            {
                FinishMapping($"Mapped: {DescribeSource(source)} → {keyState.Label}");
            }
            else
            {
                StatusMessage = result.ErrorMessage ?? "Failed to create mapping.";
            }

            return;
        }

        // Idle mode - just select for inspection
        SelectedControl = null;
        SelectedKey = keyState;
        StatusMessage = $"Selected: {keyState.Label}";
        UpdateMappingHighlights();
    }

    // Control selection (click-to-map source or target)
    public void SelectControl(string controlId)
    {
        if (!_controlsById.TryGetValue(controlId, out var controlState))
        {
            return;
        }

        if (_editor.Mode == MappingEditorMode.SelectingSource)
        {
            if (_editor.PendingDirection != MappingDirection.GamepadToKeyboard)
            {
                StatusMessage = "Select a keyboard key as the source.";
                return;
            }

            SelectedKey = null;
            SelectedControl = controlState;
            var physicalId = controlState.Definition.ToButtonInputId(
                "controller",
                unchecked((int)ComputeControlCode(controlId)));
            var result = _editor.SelectSource(physicalId);
            if (result.IsValid)
            {
                StatusMessage = $"Source: {controlState.Label}. Choose a keyboard key as target.";
                controlState.IsSelected = true;
            }
            else
            {
                StatusMessage = result.ErrorMessage ?? "Invalid source.";
            }

            return;
        }

        if (_editor.Mode == MappingEditorMode.SelectingTarget && _editor.SelectedSource is { } source)
        {
            if (_editor.PendingDirection != MappingDirection.KeyboardToGamepad)
            {
                StatusMessage = "Choose a keyboard key as the target.";
                return;
            }

            SelectedKey = null;
            SelectedControl = controlState;
            var isStick = controlState.Definition.ControlType == ControllerControlType.Stick;
            var axisControl = ResolveSelectedAxis(controlState.Definition);
            var targetControlId = isStick && axisControl is not null
                ? ComputeControlCode(axisControl.ControlId)
                : ComputeControlCode(controlId);
            var targetLabel = isStick && axisControl is not null
                ? axisControl.DisplayLabel
                : controlState.Label;
            var targetSemanticId = isStick && axisControl is not null
                ? axisControl.SemanticId
                : controlState.SemanticId;
            var targetPhysicalId = controlState.Definition.ToButtonInputId(
                "controller",
                unchecked((int)targetControlId));
            var targetAction = new TargetAction(
                GetTargetActionType(controlState.Definition),
                targetControlId,
                targetLabel)
            {
                SemanticId = targetSemanticId,
            };
            var result = _editor.SelectTarget(targetPhysicalId, targetAction);
            if (result.IsValid)
            {
                FinishMapping($"Mapped: {DescribeSource(source)} → {controlState.Label}");
            }
            else
            {
                StatusMessage = result.ErrorMessage ?? "Failed to create mapping.";
            }

            return;
        }

        // Idle mode - just select for inspection
        SelectedKey = null;
        SelectedControl = controlState;
        StatusMessage = $"Selected: {controlState.Label}";
        UpdateMappingHighlights();
    }

    /// <summary>Clears the current inspection selection when no mapping operation is in progress.</summary>
    public void ClearSelection()
    {
        if (_editor.Mode != MappingEditorMode.Idle || (_selectedKey is null && _selectedControl is null))
        {
            return;
        }

        SelectedKey = null;
        SelectedControl = null;
        StatusMessage = "Selection cleared.";
        UpdateMappingHighlights();
    }

    public void StartMapping(MappingDirection direction)
    {
        _editor.StartSelectingSource(direction);
        SelectedKey = null;
        SelectedControl = null;
        StatusMessage = direction == MappingDirection.KeyboardToGamepad
            ? "Select a keyboard key as source."
            : "Select a controller control as source.";
        OnPropertyChanged(nameof(EditorMode));
    }

    private void StartDetect()
    {
        _isDetecting = true;
        _editor.StartDetecting(null);
        _detectPrompt = "Press any physical key or controller button to detect it.";
        StatusMessage = "Detect mode: waiting for physical input...";
        OnPropertyChanged(nameof(IsCapturing));
    }

    private static TargetActionType GetTargetActionType(ControllerVisualControlDefinition definition) =>
        definition.ControlType switch
        {
            ControllerControlType.DpadDirection => TargetActionType.VirtualGamepadDpad,
            ControllerControlType.Trigger => TargetActionType.VirtualGamepadTrigger,
            ControllerControlType.Stick => TargetActionType.VirtualGamepadAxis,
            _ => TargetActionType.VirtualGamepadButton,
        };

    private ControllerControl? ResolveSelectedAxis(ControllerVisualControlDefinition definition) =>
        definition.GetAxisControl(_selectedStickAxis == StickAxisTarget.Y);

    private string GetSelectedAxisLabel(ControllerVisualControlDefinition definition)
    {
        var axis = ResolveSelectedAxis(definition);
        return axis?.SemanticId switch
        {
            "Pad.LeftStickX" or "Pad.RightStickX" => "X axis",
            "Pad.LeftStickY" or "Pad.RightStickY" => "Y axis",
            _ => "X axis",
        };
    }

    private void FinishMapping(string message)
    {
        _editor.Cancel();
        _isDetecting = false;
        SelectedKey = null;
        SelectedControl = null;
        UpdateMappingHighlights();
        NotifyMappingsChanged();
        OnPropertyChanged(nameof(IsCapturing));
        OnPropertyChanged(nameof(EditorMode));
        StatusMessage = message;
    }

    private void NotifyMappingsChanged()
    {
        OnPropertyChanged(nameof(Mappings));
        OnPropertyChanged(nameof(MappingSummary));
        ClearAllMappingsCommand?.RaiseCanExecuteChanged();
        ClearSelectedMappingCommand?.RaiseCanExecuteChanged();
    }

    private void CancelMapping()
    {
        FinishMapping("Mapping cancelled.");
        _detectPrompt = "Select a control to begin mapping.";
    }

    private void ClearKeyMapping(InputKey key)
    {
        if (!_keysByInputKey.TryGetValue(key, out var keyState))
        {
            return;
        }

        var physicalId = keyState.Definition.ToPhysicalInputId("keyboard");
        if (_editor.ClearMapping(physicalId))
        {
            StatusMessage = $"Cleared mapping for {keyState.Label}";
            UpdateMappingHighlights();
            NotifyMappingsChanged();
        }
    }

    private void ClearSelectedMapping()
    {
        InputMapping? toRemove = null;
        string? label = null;

        if (_selectedKey is { } keyState)
        {
            var physicalId = keyState.Definition.ToPhysicalInputId("keyboard");
            label = keyState.Label;
            toRemove = _profile.Mappings.FirstOrDefault(mapping =>
                mapping.SourceInputId.Equals(physicalId)
                || (mapping.TargetAction.Type == TargetActionType.KeyboardKey
                    && mapping.TargetAction.ControlId == (uint)keyState.InputKey));
        }
        else if (_selectedControl is { } controlState)
        {
            label = controlState.Label;
            var selectedAxis = ResolveSelectedAxis(controlState.Definition);
            var targetCode = selectedAxis is not null
                ? ComputeControlCode(selectedAxis.ControlId)
                : ComputeControlCode(controlState.ControlId);
            var targetSemantic = selectedAxis?.SemanticId ?? controlState.SemanticId;
            var sourceSemantics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                controlState.SemanticId,
            };
            foreach (var axisSemantic in controlState.Definition.GetOwnedTargetSemanticIds())
            {
                sourceSemantics.Add(axisSemantic);
            }

            toRemove = _profile.Mappings.FirstOrDefault(mapping =>
                (!string.IsNullOrEmpty(mapping.SourceInputId.SemanticId)
                    && sourceSemantics.Contains(mapping.SourceInputId.SemanticId))
                || mapping.TargetAction.ControlId == targetCode
                || string.Equals(mapping.TargetAction.SemanticId, targetSemantic, StringComparison.OrdinalIgnoreCase));
        }

        if (toRemove is null)
        {
            StatusMessage = "No mapping found for the selection.";
            return;
        }

        _profile.Remove(toRemove.MappingId);
        UpdateMappingHighlights();
        NotifyMappingsChanged();
        StatusMessage = $"Cleared mapping for {label}.";
    }

    private void ClearAllMappings()
    {
        if (_profile.Mappings.Count == 0)
        {
            return;
        }

        _profile.Clear();
        UpdateMappingHighlights();
        NotifyMappingsChanged();
        StatusMessage = "All mappings cleared.";
    }

    private void SaveProfile()
    {
        var errors = _profile.Validate();
        if (errors.Count > 0)
        {
            StatusMessage = $"Save failed: {string.Join("; ", errors)}";
            return;
        }

        try
        {
            _profile.KeyboardLayoutId = SelectedKeyboardLayout.LayoutId;
            _profile.ControllerVisualLayoutId = SelectedControllerLayout.LayoutId;
            _host.SaveMappingProfile(_profile);
            StatusMessage = $"Profile '{_profile.Name}' saved.";
            _setStatus($"Mapping profile '{_profile.Name}' saved.");
        }
        catch (Exception exception)
        {
            StatusMessage = $"Save failed: {exception.Message}";
            _setStatus($"Saving mapping profile failed: {exception.Message}", true);
        }
    }

    // Input handling
    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    private void OnInputActivity(object? sender, InputEventArgs e)
    {
        RunOnUiThread(() =>
        {
            if (_keysByInputKey.TryGetValue(e.Key, out var keyState))
            {
                keyState.IsPressed = e.IsDown;

                // Handle detect mode
                if (_isDetecting && e.IsDown)
                {
                    var physicalId = keyState.Definition.ToPhysicalInputId("keyboard");
                    CompleteDetectFromInput(physicalId, new TargetAction(TargetActionType.KeyboardKey, (uint)e.Key));
                }
            }
        });
    }

    private void OnInputStateChanged(object? sender, InputSnapshot snapshot)
    {
        RunOnUiThread(() =>
        {
            // Update keyboard key pressed states from snapshot. Prefer the semantic key id:
            // hardware backends store the logical InputKey as the native code, while visual
            // layouts carry scan codes, and those differ for several extended keys.
            foreach (var keyState in _keyStates)
            {
                var physicalId = keyState.Definition.ToPhysicalInputId("keyboard");
                if (!string.IsNullOrEmpty(physicalId.SemanticId)
                    && snapshot.TryGetKeyboardValue(physicalId.SemanticId, out var keyboardValue))
                {
                    keyState.IsPressed = keyboardValue.IsPressed;
                }
                else
                {
                    keyState.IsPressed = snapshot.IsPressed(physicalId);
                }
            }

            // Update controller control states from snapshot. Resolve by semantic id first
            // so readings from XInput (or any hardware backend) light up the same physical
            // control on every controller layout; fall back to the layout-specific native code.
            foreach (var controlState in _controlStates)
            {
                if (!string.IsNullOrEmpty(controlState.SemanticId)
                    && snapshot.TryGetGamepadValue(controlState.SemanticId, out var semanticValue))
                {
                    controlState.IsPressed = semanticValue.IsPressed;
                    controlState.AnalogValue = semanticValue.IsDigital ? 0 : semanticValue.AnalogValue;
                }
                else
                {
                    var physicalId = controlState.Definition.ToButtonInputId(
                        "controller",
                        unchecked((int)ComputeControlCode(controlState.ControlId)));
                    controlState.IsPressed = snapshot.IsPressed(physicalId);
                    controlState.AnalogValue = snapshot.GetAnalogValue(physicalId);
                }
            }

            // Handle detect mode
            if (_isDetecting)
            {
                // Check for any newly pressed input
                foreach (var (id, value) in snapshot.KeyboardState)
                {
                    if (value.IsPressed)
                    {
                        CompleteDetectFromInput(id, new TargetAction(TargetActionType.KeyboardKey, (uint)value.InputId.NativeCode));
                        return;
                    }
                }
                foreach (var (id, value) in snapshot.GamepadState)
                {
                    if (value.IsPressed)
                    {
                        CompleteDetectFromInput(id, new TargetAction(TargetActionType.VirtualGamepadButton, (uint)value.InputId.NativeCode));
                        return;
                    }
                }
            }
        });
    }

    private void CompleteDetectFromInput(PhysicalInputId inputId, TargetAction targetAction)
    {
        _isDetecting = false;
        OnPropertyChanged(nameof(IsCapturing));
        var direction = inputId.InputKind == InputKind.Key
            ? MappingDirection.KeyboardToGamepad
            : MappingDirection.GamepadToKeyboard;
        _editor.StartSelectingSource(direction);
        var result = _editor.SelectSource(inputId);
        if (!result.IsValid)
        {
            FinishMapping(result.ErrorMessage ?? "Detect failed.");
            return;
        }

        // Auto-select target based on input type
        if (direction == MappingDirection.KeyboardToGamepad)
        {
            // Keyboard source → need controller target
            StatusMessage = $"Detected: {DescribeSource(inputId)}. Choose a controller control as target.";
        }
        else
        {
            // Controller source → need keyboard target
            StatusMessage = $"Detected: {DescribeSource(inputId)}. Choose a keyboard key as target.";
        }
    }

    // Visual mapping highlights
    private void UpdateMappingHighlights()
    {
        foreach (var key in _keyStates)
        {
            key.IsSelected = false;
            key.IsMapped = false;
        }

        foreach (var control in _controlStates)
        {
            control.IsSelected = false;
            control.IsMapped = false;
        }

        foreach (var mapping in _profile.Mappings)
        {
            if (!mapping.Enabled)
            {
                continue;
            }

            if (mapping.SourceInputId.InputKind == InputKind.Key)
            {
                var sourceKey = FindKeyForSource(mapping.SourceInputId);
                if (sourceKey is not null)
                {
                    sourceKey.IsMapped = true;
                }
            }
            else
            {
                var sourceControl = FindControlForSource(mapping.SourceInputId);
                if (sourceControl is not null)
                {
                    sourceControl.IsMapped = true;
                }
            }

            ApplyTargetHighlight(mapping.TargetAction);
        }

        if (_selectedKey is not null)
        {
            _selectedKey.IsSelected = true;
        }

        if (_selectedControl is not null)
        {
            _selectedControl.IsSelected = true;
        }
    }

    private void ApplyTargetHighlight(TargetAction targetAction)
    {
        if (targetAction.Type == TargetActionType.KeyboardKey)
        {
            if (targetAction.ControlId <= int.MaxValue &&
                _keysByInputKey.TryGetValue((InputKey)(int)targetAction.ControlId, out var targetKey))
            {
                targetKey.IsMapped = true;
            }

            return;
        }

        var targetControl = FindControlForTarget(targetAction);
        if (targetControl is not null)
        {
            targetControl.IsMapped = true;
        }
    }

    private VisualKeyState? FindKeyForSource(PhysicalInputId source)
    {
        const string keyPrefix = "Key.";
        if (source.SemanticId is { } semantic && semantic.StartsWith(keyPrefix, StringComparison.Ordinal))
        {
            var keyName = semantic[keyPrefix.Length..];
            var bySemantic = _keyStates.FirstOrDefault(state =>
                string.Equals(state.InputKey.ToString(), keyName, StringComparison.Ordinal));
            if (bySemantic is not null)
            {
                return bySemantic;
            }
        }

        return _keyStates.FirstOrDefault(state => state.Definition.ScanCode == source.NativeCode);
    }

    private VisualControlState? FindControlForSource(PhysicalInputId source)
    {
        if (!string.IsNullOrEmpty(source.SemanticId))
        {
            var bySemantic = _controlStates.FirstOrDefault(state =>
                string.Equals(state.SemanticId, source.SemanticId, StringComparison.OrdinalIgnoreCase)
                || state.Definition.GetOwnedTargetSemanticIds()
                    .Any(id => string.Equals(id, source.SemanticId, StringComparison.OrdinalIgnoreCase)));
            if (bySemantic is not null)
            {
                return bySemantic;
            }
        }

        var code = unchecked((uint)source.NativeCode);
        return _controlStates.FirstOrDefault(state =>
            ComputeControlCode(state.ControlId) == code
            || state.Definition.GetOwnedAxisControlIds()
                .Any(id => ComputeControlCode(id) == code));
    }

    private VisualControlState? FindControlForTarget(TargetAction targetAction)
    {
        foreach (var state in _controlStates)
        {
            if (ComputeControlCode(state.ControlId) == targetAction.ControlId
                || state.Definition.GetOwnedAxisControlIds()
                    .Any(id => ComputeControlCode(id) == targetAction.ControlId))
            {
                return state;
            }

            if (!string.IsNullOrEmpty(targetAction.SemanticId)
                && (string.Equals(state.SemanticId, targetAction.SemanticId, StringComparison.OrdinalIgnoreCase)
                    || state.Definition.GetOwnedTargetSemanticIds()
                        .Any(id => string.Equals(id, targetAction.SemanticId, StringComparison.OrdinalIgnoreCase))))
            {
                return state;
            }
        }

        // The stored target code belongs to the controller layout that was active when the
        // mapping was created. Resolve its semantic id across every registered layout so the
        // highlight follows the same physical control on a different visual layout.
        var semanticId = ResolveSemanticFromRegisteredLayouts(targetAction);
        if (!string.IsNullOrEmpty(semanticId))
        {
            var bySemantic = _controlStates.FirstOrDefault(state =>
                string.Equals(state.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase)
                || state.Definition.GetOwnedTargetSemanticIds()
                    .Any(id => string.Equals(id, semanticId, StringComparison.OrdinalIgnoreCase)));
            if (bySemantic is not null)
            {
                return bySemantic;
            }
        }

        if (targetAction.Label is { Length: > 0 } label)
        {
            return _controlStates.FirstOrDefault(state =>
                string.Equals(state.Label, label, StringComparison.OrdinalIgnoreCase)
                || state.Definition.GetAxisControl(false)?.DisplayLabel.Equals(label, StringComparison.OrdinalIgnoreCase) == true
                || state.Definition.GetAxisControl(true)?.DisplayLabel.Equals(label, StringComparison.OrdinalIgnoreCase) == true);
        }

        return null;
    }

    private string? ResolveSemanticFromRegisteredLayouts(TargetAction targetAction)
    {
        foreach (var control in _layoutRegistry.ControllerLayouts.SelectMany(layout => layout.Controls))
        {
            if (ComputeControlCode(control.ControlId) == targetAction.ControlId
                || control.GetOwnedAxisControlIds()
                    .Any(id => ComputeControlCode(id) == targetAction.ControlId))
            {
                return control.SemanticId;
            }

            if (!string.IsNullOrEmpty(targetAction.SemanticId)
                && control.GetOwnedTargetSemanticIds()
                    .Any(id => string.Equals(id, targetAction.SemanticId, StringComparison.OrdinalIgnoreCase)))
            {
                return control.SemanticId;
            }
        }

        return null;
    }

    /// <summary>
    /// Computes a stable, non-zero numeric identifier for a controller control id. Unlike
    /// <see cref="string.GetHashCode()"/> the FNV-1a hash does not change between processes,
    /// so stored mappings and visual highlights stay consistent across sessions.
    /// </summary>
    internal static uint ComputeControlCode(string controlId)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;

        var hash = offsetBasis;
        foreach (var character in controlId)
        {
            hash ^= character;
            hash *= prime;
        }

        return hash == 0 ? 1u : hash;
    }

    private string DescribeSource(PhysicalInputId source)
    {
        if (source.InputKind == InputKind.Key)
        {
            const string keyPrefix = "Key.";
            var keySemantic = source.SemanticId;
            if (!string.IsNullOrEmpty(keySemantic))
            {
                return keySemantic.StartsWith(keyPrefix, StringComparison.Ordinal)
                    ? keySemantic[keyPrefix.Length..]
                    : keySemantic;
            }
        }
        else if (!string.IsNullOrEmpty(source.SemanticId))
        {
            var control = _selectedControllerLayout?.FindBySemanticId(source.SemanticId);
            if (control is not null)
            {
                return control.DisplayLabel;
            }

            return source.SemanticId;
        }

        return source.NativeCode.ToString();
    }

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        foreach (var key in _keyStates)
        {
            var matches = string.IsNullOrEmpty(term)
                || key.Label.Contains(term, System.StringComparison.OrdinalIgnoreCase)
                || key.InputKey.ToString().Contains(term, System.StringComparison.OrdinalIgnoreCase);
            // Visibility handled by view through data template
        }
    }

    // Layout rebuild
    private void RebuildKeyboardKeys()
    {
        if (_selectedKey is not null)
        {
            SelectedKey = null;
        }

        _keyStates.Clear();
        _keysByInputKey.Clear();

        if (SelectedKeyboardLayout is null) return;

        foreach (var def in SelectedKeyboardLayout.Keys)
        {
            var keyState = new VisualKeyState(def);
            _keyStates.Add(keyState);
            _keysByInputKey[def.InputKey] = keyState;
        }

        UpdateMappingHighlights();
    }

    private void RebuildControllerControls()
    {
        if (_selectedControl is not null)
        {
            SelectedControl = null;
        }

        _controlStates.Clear();
        _controlsById.Clear();

        if (SelectedControllerLayout is null) return;

        foreach (var def in SelectedControllerLayout.Controls)
        {
            var controlState = new VisualControlState(def);
            _controlStates.Add(controlState);
            _controlsById[def.ControlId] = controlState;
        }

        UpdateMappingHighlights();
    }

    public void Dispose()
    {
        _host.InputManager.InputActivity -= OnInputActivity;
        _inputStateStore.StateChanged -= OnInputStateChanged;
    }
}

/// <summary>
/// Visual state of a single keyboard key on the mapper.
/// </summary>
public sealed class VisualKeyState : ObservableObject
{
    private readonly KeyboardKeyDefinition _definition;
    private bool _isPressed;
    private bool _isSelected;
    private bool _isMapped;
    private bool _isHovered;

    public VisualKeyState(KeyboardKeyDefinition definition)
    {
        _definition = definition;
    }

    public KeyboardKeyDefinition Definition => _definition;

    public string KeyId => _definition.KeyId;
    public InputKey InputKey => _definition.InputKey;
    public string Label => _definition.DisplayLabel;
    public string? SecondaryLabel => _definition.SecondaryLabel;
    public double X => _definition.X;
    public double Y => _definition.Y;
    public double Width => _definition.Width;
    public double Height => _definition.Height;
    public KeyCategory Category => _definition.Category;
    public bool IsLeftSide => _definition.IsLeftSide;

    public bool IsPressed
    {
        get => _isPressed;
        set => SetProperty(ref _isPressed, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsMapped
    {
        get => _isMapped;
        set => SetProperty(ref _isMapped, value);
    }

    public bool IsHovered
    {
        get => _isHovered;
        set => SetProperty(ref _isHovered, value);
    }
}

/// <summary>
/// Visual state of a single controller control on the mapper.
/// </summary>
public sealed class VisualControlState : ObservableObject
{
    private readonly ControllerVisualControlDefinition _definition;
    private bool _isPressed;
    private bool _isSelected;
    private bool _isMapped;
    private bool _isHovered;
    private double _analogValue;

    public VisualControlState(ControllerVisualControlDefinition definition)
    {
        _definition = definition;
    }

    public ControllerVisualControlDefinition Definition => _definition;

    public string ControlId => _definition.ControlId;
    public string SemanticId => _definition.SemanticId;
    public string Label => _definition.DisplayLabel;
    public double CenterX => _definition.CenterX;
    public double CenterY => _definition.CenterY;
    public double RadiusX => _definition.RadiusX;
    public double RadiusY => _definition.RadiusY;
    public ControllerControlType ControlType => _definition.ControlType;
    public bool IsLeftSide => _definition.IsLeftSide;

    public bool IsPressed
    {
        get => _isPressed;
        set => SetProperty(ref _isPressed, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsMapped
    {
        get => _isMapped;
        set => SetProperty(ref _isMapped, value);
    }

    public bool IsHovered
    {
        get => _isHovered;
        set => SetProperty(ref _isHovered, value);
    }

    public double AnalogValue
    {
        get => _analogValue;
        set => SetProperty(ref _analogValue, value);
    }

    /// <summary>For sticks: normalized deflection magnitude (0-1).</summary>
    public double Deflection => Math.Abs(_analogValue);
}

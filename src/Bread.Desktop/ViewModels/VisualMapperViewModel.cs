namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Preset;
using Bread.Desktop.Commands;

/// <summary>
/// View model for the visual keyboard/mouse mapper.
/// Tracks live pressed-key state and preset assignments for each graphical key.
/// </summary>
public sealed class VisualMapperViewModel : ObservableObject
{
    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly Dictionary<InputKey, VisualKeyViewModel> _keysByInputKey = new();
    private readonly ObservableCollection<VisualKeyViewModel> _keys = new();
    private readonly List<KeyboardRowViewModel> _rows = new();
    private string _searchText = string.Empty;
    private VisualKeyViewModel? _selectedKey;
    private bool _isCapturing;
    private string _capturePrompt = "Press a key to assign...";

    public VisualMapperViewModel(BreadHost host, StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

        // Build visual keys from the QWERTY layout.
        foreach (var layoutKey in KeyboardLayouts.Qwerty.Keys)
        {
            var vk = new VisualKeyViewModel(layoutKey, this);
            _keys.Add(vk);
            _keysByInputKey[layoutKey.InputKey] = vk;
        }

        // Group keys by row for row-based rendering.
        _rows = _keys
            .GroupBy(k => k.Row)
            .OrderBy(g => g.Key)
            .Select(g => new KeyboardRowViewModel(g.Key, g.ToList()))
            .ToList();

        // Subscribe to live input for highlighting.
        _host.InputManager.InputActivity += OnInputActivity;

        RefreshAssignments();

        CaptureKeyCommand = new RelayCommand<InputKey>(key => StartCapture(key),
            key => !_isCapturing);
        ClearKeyCommand = new RelayCommand<InputKey>(key => ClearAssignment(key),
            key => _selectedKey is not null && !_isCapturing);
        CancelCaptureCommand = new RelayCommand(() => StopCapture());
        RefreshAssignmentsCommand = new RelayCommand(() => RefreshAssignments());
    }

    public ObservableCollection<VisualKeyViewModel> Keys => _keys;

    /// <summary>Keys grouped by row, for row-based keyboard rendering.</summary>
    public IReadOnlyList<KeyboardRowViewModel> KeyboardRows => _rows;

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

    public VisualKeyViewModel? SelectedKey
    {
        get => _selectedKey;
        set
        {
            if (SetProperty(ref _selectedKey, value))
            {
                ClearKeyCommand?.RaiseCanExecuteChanged();
                ApplySearchFilter();
            }
        }
    }

    public bool IsCapturing
    {
        get => _isCapturing;
        private set => SetProperty(ref _isCapturing, value);
    }

    public string CapturePrompt
    {
        get => _capturePrompt;
        private set => SetProperty(ref _capturePrompt, value);
    }

    public RelayCommand<InputKey> CaptureKeyCommand { get; }
    public RelayCommand<InputKey> ClearKeyCommand { get; }
    public RelayCommand CancelCaptureCommand { get; }
    public RelayCommand RefreshAssignmentsCommand { get; }

    /// <summary>Gets whether the given input key is currently physically pressed.</summary>
    public bool IsKeyPressed(InputKey key) =>
        _keysByInputKey.TryGetValue(key, out var vk) && vk.IsPressed;

    /// <summary>Gets the Xbox function(s) assigned to the given key, or empty if none.</summary>
    public string GetAssignmentText(InputKey key)
    {
        if (_keysByInputKey.TryGetValue(key, out var vk))
        {
            return vk.AssignmentSummary;
        }

        return string.Empty;
    }

    public void Dispose()
    {
        _host.InputManager.InputActivity -= OnInputActivity;
    }

    private void OnInputActivity(object? sender, InputEventArgs e)
    {
        // Marshal to UI thread for live highlighting.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_keysByInputKey.TryGetValue(e.Key, out var vk))
            {
                vk.IsPressed = e.IsDown;
            }
        });
    }

    private void RefreshAssignments()
    {
        foreach (var vk in _keys)
        {
            vk.RefreshAssignment(_host);
        }
    }

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        foreach (var vk in _keys)
        {
            var matches = string.IsNullOrEmpty(term)
                || vk.Label.Contains(term, System.StringComparison.OrdinalIgnoreCase)
                || vk.InputKey.ToString().Contains(term, System.StringComparison.OrdinalIgnoreCase)
                || vk.AssignmentSummary.Contains(term, System.StringComparison.OrdinalIgnoreCase);
            vk.IsVisible = matches;
        }
    }

    private void StartCapture(InputKey key)
    {
        if (_isCapturing)
        {
            return;
        }

        _isCapturing = true;
        CapturePrompt = $"Press a key to assign to '{key}'...";
        _setStatus($"Capture mode: press a key to assign it to {key}.");

        // Hook input activity to capture the next key press.
        _host.InputManager.InputActivity += OnCaptureInput;
    }

    private void OnCaptureInput(object? sender, InputEventArgs e)
    {
        if (!_isCapturing || !e.IsDown)
        {
            return;
        }

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            StopCapture();
            AssignCapturedKey(e.Key);
        });
    }

    private void StopCapture()
    {
        _isCapturing = false;
        CapturePrompt = "Press a key to assign...";
        _host.InputManager.InputActivity -= OnCaptureInput;
    }

    private void AssignCapturedKey(InputKey capturedKey)
    {
        if (SelectedKey is null)
        {
            _setStatus("No key selected for assignment.", true);
            return;
        }

        var targetKey = SelectedKey.Model.InputKey;
        var slot = _host.EmulationManager.Slots.FirstOrDefault();
        if (slot is null)
        {
            _setStatus("No emulation slot configured.", true);
            return;
        }

        // Assign the captured key to toggle the A button on the selected slot's preset.
        // This is a starting point; the full editor supports all mapping types.
        var preset = slot.Preset;
        var existing = preset.Buttons.FirstOrDefault(b => b.Button == (uint)XboxButton.A);
        if (existing is not null)
        {
            existing.Key = capturedKey;
        }
        else
        {
            preset.Buttons.Add(new PresetButton((uint)XboxButton.A, capturedKey));
        }

        RefreshAssignments();
        _setStatus($"Assigned {capturedKey} to {targetKey} → Xbox A button.");
    }

    private void ClearAssignment(InputKey key)
    {
        if (_keysByInputKey.TryGetValue(key, out var vk))
        {
            var slot = _host.EmulationManager.Slots.FirstOrDefault();
            if (slot is not null)
            {
                var preset = slot.Preset;
                var toRemove = preset.Buttons.Where(b => b.Key == key).ToList();
                foreach (var r in toRemove)
                {
                    preset.Buttons.Remove(r);
                }

                RefreshAssignments();
                _setStatus($"Cleared assignment for {key}.");
            }
        }
    }
}

/// <summary>
/// View model for a single graphical key.
/// </summary>
public sealed class VisualKeyViewModel : ObservableObject
{
    private readonly KeyboardKey _layoutKey;
    private readonly VisualMapperViewModel _owner;
    private bool _isPressed;
    private bool _isVisible = true;
    private bool _isAssigned;

    public VisualKeyViewModel(KeyboardKey layoutKey, VisualMapperViewModel owner)
    {
        _layoutKey = layoutKey ?? throw new ArgumentNullException(nameof(layoutKey));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    public KeyboardKey Model => _layoutKey;

    public InputKey InputKey => _layoutKey.InputKey;

    public string Label => _layoutKey.Label;

    public int Row => _layoutKey.Row;

    public int Column => _layoutKey.Column;

    public double X => _layoutKey.X;

    public double Y => _layoutKey.Y;

    public double Width => _layoutKey.Width;

    public double Height => _layoutKey.Height;

    public KeyboardKeyType Type => _layoutKey.Type;

    public bool IsPressed
    {
        get => _isPressed;
        set => SetProperty(ref _isPressed, value);
    }

    public bool IsVisible
    {
        get => _isVisible;
        set => SetProperty(ref _isVisible, value);
    }

    public bool IsAssigned
    {
        get => _isAssigned;
        internal set => SetProperty(ref _isAssigned, value);
    }

    public string AssignmentSummary => _owner.GetAssignmentText(InputKey);

    public void RefreshAssignment(BreadHost host)
    {
        var slot = host.EmulationManager.Slots.FirstOrDefault();
        IsAssigned = slot is not null
            && (slot.Preset.Buttons.Any(b => b.Key == InputKey)
                || slot.Preset.Triggers.Any(t => t.Key == InputKey)
                || slot.Preset.Axes.Any(a => a.Key == InputKey)
                || slot.Preset.Dpads.Any(d => d.Key == InputKey)
                || slot.Preset.CustomFunctions.Any(c => c.Key == InputKey));
    }
}

/// <summary>
/// One row of keys on the visual keyboard.
/// </summary>
public sealed class KeyboardRowViewModel
{
    private readonly List<VisualKeyViewModel> _keys;

    public KeyboardRowViewModel(int row, List<VisualKeyViewModel> keys)
    {
        Row = row;
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
    }

    public int Row { get; }

    public IReadOnlyList<VisualKeyViewModel> Keys => _keys;
}

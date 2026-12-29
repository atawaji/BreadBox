namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using Bread.Application;
using Bread.Core.Analog;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Bread.Infrastructure.HidMaestro;
using Bread.Desktop.Commands;

/// <summary>
/// One controller slot card on the Controllers tab. Wraps an <see cref="IEmulationSlot"/>,
/// validates ComboBox selections and exposes commands for resetting the slot and driving
/// the deterministic output test patterns.
/// </summary>
public sealed class SlotViewModel : ObservableObject, IDisposable
{
    private readonly BreadHost _host;
    private readonly IEmulationSlot _slot;
    private readonly INotifyPropertyChanged? _notifyingSlot;
    private readonly Action<Action> _dispatch;
    private readonly StatusReporter _setStatus;
    private Preset? _selectedPreset;
    private int _selectedTestPatternIndex;
    private bool _disposed;
    private string _leftCircularStateText = "Circular motion: Off (instant)";
    private string _rightCircularStateText = "Circular motion: Off (instant)";
    private double _leftStickMarkerX = 41;
    private double _leftStickMarkerY = 41;
    private double _rightStickMarkerX = 41;
    private double _rightStickMarkerY = 41;

    public SlotViewModel(
        BreadHost host,
        IEmulationSlot slot,
        Action<Action> dispatch,
        StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

        _selectedPreset = slot.Preset as Preset;

        ResetSlotCommand = new RelayCommand(ResetSlot, () => !_host.IsEmulationStarted);
        ApplyOutputPatternCommand = new RelayCommand(ApplyOutputPattern, () => _host.IsEmulationStarted);
        ResetOutputTestCommand = new RelayCommand(ResetOutputTest, () => _host.IsEmulationStarted);

        _notifyingSlot = slot as INotifyPropertyChanged;
        if (_notifyingSlot is not null)
        {
            _notifyingSlot.PropertyChanged += OnSlotPropertyChanged;
        }

        RefreshFromHost();
    }

    public IEmulationSlot Slot => _slot;

    public uint SlotNumber => _slot.SlotNumber;

    public string SlotTitle => $"Slot #{_slot.SlotNumber}";

    public ObservableCollection<Keyboard> AvailableKeyboards { get; } = new();

    public ObservableCollection<Mouse> AvailableMice { get; } = new();

    public ObservableCollection<Preset> AvailablePresets { get; } = new();

    /// <summary>Gets the human readable descriptions of the output test patterns.</summary>
    public IReadOnlyList<string> TestPatternDescriptions { get; } = Enumerable
        .Range(0, HidMaestroOutputTester.PatternCount)
        .Select(HidMaestroOutputTester.DescribePattern)
        .ToArray();

    public RelayCommand ResetSlotCommand { get; }

    public RelayCommand ApplyOutputPatternCommand { get; }

    public RelayCommand ResetOutputTestCommand { get; }

    public Keyboard SelectedKeyboard
    {
        get => _slot.Keyboard;
        set
        {
            // ComboBox writes null while its ItemsSource is rebuilt; never unset a device.
            if (value is null)
            {
                return;
            }

            if (ReferenceEquals(_slot.Keyboard, value))
            {
                return;
            }

            if (_host.IsEmulationStarted)
            {
                _setStatus($"Stop emulation before changing devices in {SlotTitle}.", true);
                OnPropertyChanged();
                return;
            }

            try
            {
                if (!_host.SelectDevicesForSlot(_slot.SlotNumber, value, _slot.Mouse))
                {
                    _setStatus($"{SlotTitle} could not be updated.", true);
                }
            }
            catch (Exception exception)
            {
                _setStatus($"Changing the keyboard for {SlotTitle} failed: {exception.Message}", true);
            }

            RefreshFromHost();
        }
    }

    public Mouse SelectedMouse
    {
        get => _slot.Mouse;
        set
        {
            if (value is null)
            {
                return;
            }

            if (ReferenceEquals(_slot.Mouse, value))
            {
                return;
            }

            if (_host.IsEmulationStarted)
            {
                _setStatus($"Stop emulation before changing devices in {SlotTitle}.", true);
                OnPropertyChanged();
                return;
            }

            try
            {
                if (!_host.SelectDevicesForSlot(_slot.SlotNumber, _slot.Keyboard, value))
                {
                    _setStatus($"{SlotTitle} could not be updated.", true);
                }
            }
            catch (Exception exception)
            {
                _setStatus($"Changing the mouse for {SlotTitle} failed: {exception.Message}", true);
            }

            RefreshFromHost();
        }
    }

    public Preset? SelectedPreset
    {
        get => _selectedPreset ?? _slot.Preset as Preset;
        set
        {
            if (value is null)
            {
                return;
            }

            if (ReferenceEquals(_selectedPreset, value))
            {
                return;
            }

            try
            {
                if (_host.SelectPresetForSlot(_slot.SlotNumber, value))
                {
                    _selectedPreset = value;
                    _setStatus($"Preset '{value.Name}' selected for {SlotTitle}.");
                }
                else
                {
                    _setStatus($"{SlotTitle} could not be updated.", true);
                }
            }
            catch (Exception exception)
            {
                _setStatus($"Selecting the preset for {SlotTitle} failed: {exception.Message}", true);
            }

            RefreshFromHost();
        }
    }

    public int SelectedTestPatternIndex
    {
        get => _selectedTestPatternIndex;
        set
        {
            if (value < 0 || value >= TestPatternDescriptions.Count || value == _selectedTestPatternIndex)
            {
                return;
            }

            _selectedTestPatternIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedTestPatternDescription));
        }
    }

    public string SelectedTestPatternDescription => TestPatternDescriptions[_selectedTestPatternIndex];

    public SlotInvalidationReason InvalidateReason => _slot.InvalidateReason;

    public bool IsInvalidated => _slot.IsInvalidated;

    public string InvalidationText => InvalidateReason switch
    {
        SlotInvalidationReason.None => "Ready",
        SlotInvalidationReason.No_Input_Device_Selected => "Select a keyboard or mouse",
        SlotInvalidationReason.Keyboard_Unplugged => "Keyboard unplugged",
        SlotInvalidationReason.Mouse_Unplugged => "Mouse unplugged",
        SlotInvalidationReason.Presets_Parse_Failed => "Presets file could not be read",
        SlotInvalidationReason.Controller_Already_Plugged_In => "Virtual controller already plugged in",
        SlotInvalidationReason.Controller_In_Use => "Virtual controller is in use",
        SlotInvalidationReason.Controller_Plug_In_Failed => "Virtual controller plug-in failed",
        SlotInvalidationReason.Controller_Unplugged => "Virtual controller unplugged",
        SlotInvalidationReason.VirtualBus_Not_Installed => "Virtual controller driver is not installed",
        SlotInvalidationReason.Additional_Drivers_Not_Installed => "Required drivers are not installed",
        SlotInvalidationReason.VirtualBus_Full => "Virtual controller slots are full",
        SlotInvalidationReason.XinputBus_Full => "XInput bus is full",
        _ => InvalidateReason.ToString().Replace('_', ' ')
    };

    public string StatusText => _slot.IsInvalidated
        ? InvalidationText
        : _host.IsEmulationStarted ? "Emulating" : "Ready";

    public string DeviceSummary
    {
        get
        {
            var keyboard = _slot.Keyboard;
            var mouse = _slot.Mouse;
            var hasKeyboard = keyboard.DeviceID != 0;
            var hasMouse = mouse.DeviceID != 0;
            if (!hasKeyboard && !hasMouse)
            {
                return "No input devices selected";
            }

            var parts = new List<string>(2);
            if (hasKeyboard)
            {
                parts.Add(keyboard.FriendlyName);
            }

            if (hasMouse)
            {
                parts.Add(mouse.FriendlyName);
            }

            return string.Join("  ·  ", parts);
        }
    }

    public bool CanEditDevices => !_host.IsEmulationStarted;

    public bool CanTestOutput => _host.IsEmulationStarted;

    /// <summary>Human-readable circular-motion state for the slot card's left stick.</summary>
    public string LeftCircularStateText
    {
        get => _leftCircularStateText;
        private set => SetProperty(ref _leftCircularStateText, value);
    }

    /// <summary>Human-readable circular-motion state for the slot card's right stick.</summary>
    public string RightCircularStateText
    {
        get => _rightCircularStateText;
        private set => SetProperty(ref _rightCircularStateText, value);
    }

    /// <summary>Left stick preview marker X (top-left in a 100x100 canvas, 18 px marker).</summary>
    public double LeftStickMarkerX
    {
        get => _leftStickMarkerX;
        private set => SetProperty(ref _leftStickMarkerX, value);
    }

    /// <summary>Left stick preview marker Y (top-left in a 100x100 canvas, 18 px marker).</summary>
    public double LeftStickMarkerY
    {
        get => _leftStickMarkerY;
        private set => SetProperty(ref _leftStickMarkerY, value);
    }

    /// <summary>Right stick preview marker X (top-left in a 100x100 canvas, 18 px marker).</summary>
    public double RightStickMarkerX
    {
        get => _rightStickMarkerX;
        private set => SetProperty(ref _rightStickMarkerX, value);
    }

    /// <summary>Right stick preview marker Y (top-left in a 100x100 canvas, 18 px marker).</summary>
    public double RightStickMarkerY
    {
        get => _rightStickMarkerY;
        private set => SetProperty(ref _rightStickMarkerY, value);
    }

    /// <summary>
    /// Refreshes the per-stick circular-motion state text and emitted stick position preview.
    /// Safe to call periodically from the page timer and from tests.
    /// </summary>
    public void RefreshLive()
    {
        if (_disposed)
        {
            return;
        }

        var left = _host.GetSlotCircularState(_slot.SlotNumber, AnalogStickId.Left);
        var right = _host.GetSlotCircularState(_slot.SlotNumber, AnalogStickId.Right);
        LeftCircularStateText = DescribeCircularState(left);
        RightCircularStateText = DescribeCircularState(right);
        LeftStickMarkerX = MarkerCoordinate(left.EmittedX, xAxis: true);
        LeftStickMarkerY = MarkerCoordinate(left.EmittedY, xAxis: false);
        RightStickMarkerX = MarkerCoordinate(right.EmittedX, xAxis: true);
        RightStickMarkerY = MarkerCoordinate(right.EmittedY, xAxis: false);
    }

    private static string DescribeCircularState(CircularStickState state)
    {
        if (!state.Enabled)
        {
            return "Circular motion: Off (instant)";
        }

        if (!state.GateOpen)
        {
            return "Circular motion: On (enable key released)";
        }

        if (state.Rotating)
        {
            return "Circular motion: On (360\u00b0 rotation)";
        }

        if (state.Transitioning)
        {
            return state.QueuedTransitions > 0
                ? $"Circular motion: On (turning, {state.QueuedTransitions} queued)"
                : "Circular motion: On (turning)";
        }

        return state.QueuedTransitions > 0
            ? $"Circular motion: On ({state.QueuedTransitions} queued)"
            : "Circular motion: On (idle)";
    }

    private static double MarkerCoordinate(double value, bool xAxis)
    {
        var clamped = double.IsFinite(value) ? Math.Clamp(value, -1.0, 1.0) : 0.0;
        return xAxis ? 41.0 + (clamped * 40.0) : 41.0 - (clamped * 40.0);
    }

    /// <summary>Rebuilds the choice lists and refreshes every binding after a host change.</summary>
    public void RefreshFromHost()
    {
        if (_disposed)
        {
            return;
        }

        RefreshKeyboardOptions();
        RefreshMouseOptions();
        RefreshPresetOptions();

        OnPropertyChanged(nameof(SlotTitle));
        OnPropertyChanged(nameof(SelectedKeyboard));
        OnPropertyChanged(nameof(SelectedMouse));
        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(SelectedTestPatternIndex));
        OnPropertyChanged(nameof(SelectedTestPatternDescription));
        OnPropertyChanged(nameof(InvalidateReason));
        OnPropertyChanged(nameof(IsInvalidated));
        OnPropertyChanged(nameof(InvalidationText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DeviceSummary));
        OnPropertyChanged(nameof(CanEditDevices));
        OnPropertyChanged(nameof(CanTestOutput));
        RaiseCommandStates();
        RefreshLive();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_notifyingSlot is not null)
        {
            _notifyingSlot.PropertyChanged -= OnSlotPropertyChanged;
        }

        GC.SuppressFinalize(this);
    }

    private void OnSlotPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(IEmulationSlot.Preset))
            {
                _selectedPreset = _slot.Preset as Preset;
            }

            RefreshFromHost();
        });
    }

    private void RefreshKeyboardOptions()
    {
        var current = _slot.Keyboard;
        var hostKeyboards = _host.InputManager.Keyboards;
        var none = hostKeyboards.FirstOrDefault(device => device.DeviceID == 0)
            ?? (Keyboard.None.Match(current) ? current : Keyboard.None);

        var options = new List<Keyboard> { none };
        if (!ReferenceEquals(current, none))
        {
            options.Add(current);
        }

        foreach (var device in hostKeyboards)
        {
            if (device.DeviceID == 0 || options.Any(existing => ReferenceEquals(existing, device) || existing.DeviceID == device.DeviceID))
            {
                continue;
            }

            options.Add(device);
        }

        SyncCollection(AvailableKeyboards, options);
    }

    private void RefreshMouseOptions()
    {
        var current = _slot.Mouse;
        var hostMice = _host.InputManager.Mice;
        var none = hostMice.FirstOrDefault(device => device.DeviceID == 0)
            ?? (Mouse.None.Match(current) ? current : Mouse.None);

        var options = new List<Mouse> { none };
        if (!ReferenceEquals(current, none))
        {
            options.Add(current);
        }

        foreach (var device in hostMice)
        {
            if (device.DeviceID == 0 || options.Any(existing => ReferenceEquals(existing, device) || existing.DeviceID == device.DeviceID))
            {
                continue;
            }

            options.Add(device);
        }

        SyncCollection(AvailableMice, options);
    }

    private void RefreshPresetOptions()
    {
        var hostPresets = _host.Presets;
        var slotPreset = _slot.Preset as Preset;
        var selected = _selectedPreset;

        // A game profile override keeps the slot's preset while the user chooses the base
        // preset beneath it. If presets were reloaded, remap that base choice by name.
        if (selected is not null
            && !ReferenceEquals(selected, slotPreset)
            && !hostPresets.Any(preset => ReferenceEquals(preset, selected)))
        {
            var replacement = hostPresets.FirstOrDefault(preset =>
                string.Equals(preset.Name, selected.Name, StringComparison.OrdinalIgnoreCase));
            if (replacement is not null)
            {
                selected = replacement;
                _selectedPreset = replacement;
            }
        }

        selected ??= slotPreset;

        var options = new List<Preset>(hostPresets.Count + 2);
        foreach (var preset in hostPresets)
        {
            if (!options.Any(existing => ReferenceEquals(existing, preset)))
            {
                options.Add(preset);
            }
        }

        if (selected is not null && !options.Any(existing => ReferenceEquals(existing, selected)))
        {
            options.Add(selected);
        }

        if (slotPreset is not null && !options.Any(existing => ReferenceEquals(existing, slotPreset)))
        {
            options.Add(slotPreset);
        }

        SyncCollection(AvailablePresets, options);
    }

    private static void SyncCollection<T>(ObservableCollection<T> target, IReadOnlyList<T> options)
    {
        if (target.Count == options.Count)
        {
            var same = true;
            for (var index = 0; index < options.Count; index++)
            {
                if (!EqualityComparer<T>.Default.Equals(target[index], options[index]))
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return;
            }
        }

        target.Clear();
        foreach (var option in options)
        {
            target.Add(option);
        }
    }

    private void ResetSlot()
    {
        if (_host.IsEmulationStarted)
        {
            _setStatus($"Stop emulation before resetting {SlotTitle}.", true);
            return;
        }

        try
        {
            if (_host.ResetSlot(_slot.SlotNumber))
            {
                _setStatus($"{SlotTitle} reset.");
            }
            else
            {
                _setStatus($"{SlotTitle} could not be reset.", true);
            }
        }
        catch (Exception exception)
        {
            _setStatus($"Resetting {SlotTitle} failed: {exception.Message}", true);
        }
    }

    private void ApplyOutputPattern()
    {
        try
        {
            _host.ApplyOutputTestPattern(_slot.SlotNumber, _selectedTestPatternIndex);
            _setStatus($"{SlotTitle}: applied output test '{SelectedTestPatternDescription}'.");
        }
        catch (Exception exception)
        {
            _setStatus($"Applying the output test to {SlotTitle} failed: {exception.Message}", true);
        }
    }

    private void ResetOutputTest()
    {
        try
        {
            _host.ResetOutputTest(_slot.SlotNumber);
            _setStatus($"{SlotTitle}: output test reset.");
        }
        catch (Exception exception)
        {
            _setStatus($"Resetting the output test for {SlotTitle} failed: {exception.Message}", true);
        }
    }

    private void RaiseCommandStates()
    {
        ResetSlotCommand.RaiseCanExecuteChanged();
        ApplyOutputPatternCommand.RaiseCanExecuteChanged();
        ResetOutputTestCommand.RaiseCanExecuteChanged();
    }
}

namespace Bread.Core.Emulation;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Preset;
using Microsoft.Extensions.Logging;

/// <summary>
/// Default UI-agnostic implementation of <see cref="IEmulationManager"/>.
/// Mirrors the lifecycle rules of the legacy WPF manager: at most four slots, a start/stop
/// throttle interval, slot invalidation reasons and gamepad unplug handling.
/// </summary>
public sealed class EmulationManager : ObservableObject, IEmulationManager
{
    private readonly Func<uint, IVirtualGamepad> _gamepadFactory;
    private readonly IInputManager? _inputManager;
    private readonly IXInputBus? _xinputBus;
    private readonly EmulationManagerOptions _options;
    private readonly ILogger<EmulationManager>? _logger;
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset? _lastStartOrStopTime;
    private bool _isEmulationStarted;
    private bool _disposed;

    public EmulationManager(
        ObservableCollection<IEmulationSlot> slots,
        Func<uint, IVirtualGamepad> gamepadFactory,
        IInputManager? inputManager = null,
        IXInputBus? xinputBus = null,
        EmulationManagerOptions? options = null,
        ILogger<EmulationManager>? logger = null,
        TimeProvider? timeProvider = null)
    {
        Slots = slots ?? throw new ArgumentNullException(nameof(slots));
        _gamepadFactory = gamepadFactory ?? throw new ArgumentNullException(nameof(gamepadFactory));
        _inputManager = inputManager;
        _xinputBus = xinputBus;
        _options = options ?? new EmulationManagerOptions();
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;

        foreach (var slot in slots)
        {
            slot.ResetRequested += OnSlotResetRequested;
        }

        Slots.CollectionChanged += OnSlotsCollectionChanged;
    }

    public event EventHandler? EmulationStarted;

    public event EventHandler? EmulationStopped;

    public ObservableCollection<IEmulationSlot> Slots { get; }

    public bool IsEmulationStarted
    {
        get => _isEmulationStarted;
        private set
        {
            if (SetProperty(ref _isEmulationStarted, value))
            {
                OnPropertyChanged(nameof(IsStarted));
            }
        }
    }

    /// <summary>
    /// Alias kept for binding/readability symmetry with <see cref="IsEmulationStarted"/>.
    /// </summary>
    public bool IsStarted => IsEmulationStarted;

    public void Start(bool forced = false)
    {
        ThrowIfDisposed();

        if (_isEmulationStarted)
        {
            throw new EmulationException("Emulation is already started.");
        }

        if (!forced)
        {
            EnsureStartStopInterval();
            _lastStartOrStopTime = _timeProvider.GetUtcNow();
        }

        CheckForInvalidatedSlots();
        CheckXInputBus();

        _xinputBus?.ClearAllTags();

        foreach (var slot in Slots)
        {
            if (!IsDeviceSelected(slot.Keyboard) && !IsDeviceSelected(slot.Mouse))
            {
                slot.InvalidateReason = SlotInvalidationReason.No_Input_Device_Selected;
                RollbackStartup();
                throw new SlotInvalidatedException($"Slot #{slot.SlotNumber} has no valid input device selected.");
            }

            // Guarantee a clean neutral state before a (re)start.
            slot.Output.ResetAll();

            bool success;
            try
            {
                success = slot.Gamepad.PlugIn();
            }
            catch (GamepadException exception)
            {
                var reason = exception switch
                {
                    VirtualBusNotInstalledException => SlotInvalidationReason.VirtualBus_Not_Installed,
                    XboxAccessoriesNotInstalledException => SlotInvalidationReason.Additional_Drivers_Not_Installed,
                    VirtualBusFullException => SlotInvalidationReason.VirtualBus_Full,
                    GamepadIsInUseException => SlotInvalidationReason.Controller_Already_Plugged_In,
                    GamepadOwnedException => SlotInvalidationReason.Controller_In_Use,
                    XinputSlotsFullException => SlotInvalidationReason.XinputBus_Full,
                    _ => SlotInvalidationReason.Controller_Plug_In_Failed
                };

                slot.InvalidateReason = reason;
                _logger?.LogError(exception, "Plug in {Gamepad} failed: {Reason}", slot.Gamepad.FriendlyName, reason);
                RollbackStartup();
                throw;
            }
            catch (Exception exception)
            {
                slot.InvalidateReason = SlotInvalidationReason.Controller_Plug_In_Failed;
                _logger?.LogError(exception, "Plug in {Gamepad} failed unexpectedly", slot.Gamepad.FriendlyName);
                RollbackStartup();
                throw;
            }

            if (success)
            {
                slot.Lock();
                slot.Gamepad.Disconnected += OnGamepadDisconnected;
                _logger?.LogInformation(
                    "Plug in {Gamepad} - OK | User Index: {UserIndex} | {Keyboard} | {Mouse} | Slot #{Slot}",
                    slot.Gamepad.FriendlyName,
                    slot.Gamepad.UserIndex,
                    slot.Keyboard.StrongName,
                    slot.Mouse.StrongName,
                    slot.SlotNumber);
            }
            else
            {
                slot.InvalidateReason = SlotInvalidationReason.Controller_Plug_In_Failed;
                _logger?.LogWarning("Plug in {Gamepad} - failed!", slot.Gamepad.FriendlyName);
                RollbackStartup();
                return;
            }
        }

        IsEmulationStarted = true;
        _logger?.LogInformation("Emulation started. Slots count: {Count}", Slots.Count);
        EmulationStarted?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        ThrowIfDisposed();

        if (!_isEmulationStarted)
        {
            return;
        }

        foreach (var slot in Slots)
        {
            slot.Gamepad.Disconnected -= OnGamepadDisconnected;
            slot.Output.ResetAll();

            if (slot.Gamepad.LedNumber != 0)
            {
                _xinputBus?.ClearTagForLed(slot.Gamepad.LedNumber);
                slot.Gamepad.LedNumber = 0;
            }

            slot.Unlock();

            if (slot.Gamepad.IsOwned)
            {
                if (slot.Gamepad.Unplug(true))
                {
                    _logger?.LogInformation("Successfully unplugged {Gamepad}", slot.Gamepad.FriendlyName);
                }
                else
                {
                    _logger?.LogWarning("Unplug failed: {Gamepad}", slot.Gamepad.FriendlyName);
                }
            }
        }

        _xinputBus?.ClearAllTags();
        _lastStartOrStopTime = _timeProvider.GetUtcNow();
        IsEmulationStarted = false;
        _logger?.LogInformation("Emulation stopped");
        EmulationStopped?.Invoke(this, EventArgs.Empty);
    }

    public void ChangeSlotsCountBy(int amount)
    {
        ThrowIfDisposed();

        if (amount == 0)
        {
            return;
        }

        if (amount > 0)
        {
            if (Slots.Count + amount > _options.MaxSlotsCount)
            {
                throw new NotSupportedException(
                    $"You can not add more than {_options.MaxSlotsCount} emulation slots!");
            }

            for (var i = 0; i < amount; i++)
            {
                var slotNumber = FindFreeSlotNumber();
                var (keyboard, mouse) = SuggestInputDevices();
                var userIndex = CalculateUserIndex(slotNumber);
                var gamepad = _gamepadFactory(userIndex);
                Slots.Add(new EmulationSlot(slotNumber, gamepad, keyboard, mouse, Preset.Default));
            }

            return;
        }

        var removeCount = -amount;
        if (Slots.Count - removeCount < 1)
        {
            throw new NotSupportedException(
                "You can not remove all emulation slots! You should always keep at least one!");
        }

        for (var i = 0; i < removeCount; i++)
        {
            Slots.RemoveAt(Slots.Count - 1);
        }
    }

    public void Destroy()
    {
        if (_disposed)
        {
            return;
        }

        if (_isEmulationStarted)
        {
            Stop();
        }

        Slots.CollectionChanged -= OnSlotsCollectionChanged;
        foreach (var slot in Slots)
        {
            slot.ResetRequested -= OnSlotResetRequested;
        }

        Slots.Clear();
        _disposed = true;
    }

    public void Dispose()
    {
        Destroy();
        GC.SuppressFinalize(this);
    }

    private void EnsureStartStopInterval()
    {
        if (_lastStartOrStopTime is { } last
            && _timeProvider.GetUtcNow() - last < _options.MinimumStartStopInterval)
        {
            throw new EmulationException(
                $"You should wait at least {_options.MinimumStartStopInterval.TotalSeconds:0} seconds between each emulation start/stop!");
        }
    }

    private void CheckForInvalidatedSlots()
    {
        var invalidSlots = Slots.Where(x => x.IsInvalidated).ToList();
        if (invalidSlots.Count == 0)
        {
            return;
        }

        var builder = new StringBuilder();
        builder.AppendLine("Due to the following slots are invalidated, emulation can not start:");
        foreach (var slot in invalidSlots)
        {
            builder.AppendLine($"-Slot #{slot.SlotNumber} [{slot.InvalidateReason}]");
        }

        throw new SlotInvalidatedException(builder.ToString());
    }

    private void CheckXInputBus()
    {
        if (_xinputBus is null || Slots.Count <= _xinputBus.EmptySlotsCount)
        {
            return;
        }

        var total = _xinputBus.MaxControllers;
        var connected = Math.Max(0, total - _xinputBus.EmptySlotsCount);
        var controllerWord = connected == 1 ? "controller is" : "controllers are";
        throw new XinputSlotsFullException(
            $"Windows can not plug in more than {total} xinput controllers at a time!{Environment.NewLine}" +
            $"Currently, there {controllerWord} {connected} xinput controller(s) connected,{Environment.NewLine}" +
            $"and you are trying to add {Slots.Count} more controller(s)!");
    }

    private void RollbackStartup()
    {
        foreach (var slot in Slots)
        {
            slot.Gamepad.Disconnected -= OnGamepadDisconnected;
            if (!slot.IsLocked)
            {
                continue;
            }

            if (slot.Gamepad.LedNumber != 0)
            {
                _xinputBus?.ClearTagForLed(slot.Gamepad.LedNumber);
                slot.Gamepad.LedNumber = 0;
            }

            slot.Output.ResetAll();
            slot.Unlock();
            if (slot.Gamepad.IsOwned)
            {
                slot.Gamepad.Unplug(true);
            }
        }

        _xinputBus?.ClearAllTags();
    }

    private uint FindFreeSlotNumber()
    {
        for (uint slotNumber = 1; slotNumber <= _options.MaxSlotsCount; slotNumber++)
        {
            if (Slots.All(x => x.SlotNumber != slotNumber))
            {
                return slotNumber;
            }
        }

        throw new InvalidOperationException("No free emulation slot number is available.");
    }

    private uint CalculateUserIndex(uint slotNumber)
    {
        const int xinputControllerCount = 4;
        var offset = Math.Max(0, _options.StartingVirtualControllerUserIndex - 1);
        return (uint)(((slotNumber - 1) + offset) % xinputControllerCount) + 1;
    }

    private (Keyboard Keyboard, Mouse Mouse) SuggestInputDevices()
    {
        var keyboard = Keyboard.None;
        var mouse = Mouse.None;

        if (!_options.SuggestInputDevicesForNewSlots || _inputManager is null)
        {
            return (keyboard, mouse);
        }

        foreach (var candidate in _inputManager.Keyboards)
        {
            if (!IsDeviceSelected(candidate) || IsDeviceAssigned(candidate))
            {
                continue;
            }

            keyboard = candidate;
            break;
        }

        foreach (var candidate in _inputManager.Mice)
        {
            if (!IsDeviceSelected(candidate) || IsDeviceAssigned(candidate))
            {
                continue;
            }

            mouse = candidate;
            break;
        }

        return (keyboard, mouse);
    }

    private bool IsDeviceAssigned(InputDevice device) =>
        Slots.Any(slot => slot.Keyboard.Match(device) || slot.Mouse.Match(device));

    private static bool IsDeviceSelected(InputDevice? device) => device is not null && device.DeviceID != 0;

    private void OnGamepadDisconnected(object? sender, EventArgs e)
    {
        if (sender is not IVirtualGamepad gamepad)
        {
            return;
        }

        var slot = Slots.FirstOrDefault(x => ReferenceEquals(x.Gamepad, gamepad) || x.Gamepad == gamepad);
        if (slot is not null && slot.InvalidateReason == SlotInvalidationReason.None)
        {
            slot.InvalidateReason = SlotInvalidationReason.Controller_Unplugged;
        }
    }

    private void OnSlotResetRequested(object? sender, EventArgs e)
    {
        if (_disposed || _isEmulationStarted || sender is not IEmulationSlot slot)
        {
            return;
        }

        var index = Slots.IndexOf(slot);
        if (index == -1)
        {
            return;
        }

        if (slot.InvalidateReason is SlotInvalidationReason.Controller_Unplugged
            or SlotInvalidationReason.Controller_Already_Plugged_In
            or SlotInvalidationReason.Controller_In_Use
            or SlotInvalidationReason.Controller_Plug_In_Failed)
        {
            if (slot.Gamepad.Exists && !slot.Gamepad.Unplug(true))
            {
                return;
            }
        }

        slot.Output.ResetAll();

        var keyboard = slot.Keyboard;
        if (!IsDeviceSelected(keyboard)
            || slot.InvalidateReason == SlotInvalidationReason.Keyboard_Unplugged
            || slot.InvalidateReason == SlotInvalidationReason.No_Input_Device_Selected)
        {
            keyboard = Keyboard.None;
        }

        var mouse = slot.Mouse;
        if (!IsDeviceSelected(mouse)
            || slot.InvalidateReason == SlotInvalidationReason.Mouse_Unplugged
            || slot.InvalidateReason == SlotInvalidationReason.No_Input_Device_Selected)
        {
            mouse = Mouse.None;
        }

        Slots[index] = new EmulationSlot(slot.SlotNumber, slot.Gamepad, keyboard, mouse, slot.Preset);
    }

    private void OnSlotsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (IEmulationSlot slot in e.OldItems)
            {
                slot.ResetRequested -= OnSlotResetRequested;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (IEmulationSlot slot in e.NewItems)
            {
                slot.ResetRequested += OnSlotResetRequested;
            }
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}

namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;

public class InputManagerTests
{
    private static (FakeInputMonitor Monitor, InputManager Manager) CreateManager()
    {
        var monitor = new FakeInputMonitor();
        return (monitor, new InputManager(monitor));
    }

    [Fact]
    public void Constructor_BuildsDeviceListsWithNoneSentinelFirst_AndSkipsEmptyDevices()
    {
        var (monitor, manager) = CreateManager();
        monitor.KeyboardsList.Add(new Keyboard(0, "ignored", "Keyboard_00", "Ignored"));
        monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(2));
        monitor.MiceList.Add(new Mouse(0, "ignored", "Mouse_00", "Ignored"));
        monitor.MiceList.Add(TestDevices.CreateMouse(11));

        // Refresh through a device change event.
        monitor.RaiseDeviceChanged(TestDevices.CreateKeyboard(2), isRemoved: false);

        Assert.Equal(3, manager.Keyboards.Count);
        Assert.Same(Keyboard.None, manager.Keyboards[0]);
        Assert.Equal(1u, manager.Keyboards[1].DeviceID);
        Assert.Equal(2u, manager.Keyboards[2].DeviceID);

        Assert.Equal(2, manager.Mice.Count);
        Assert.Same(Mouse.None, manager.Mice[0]);
        Assert.Equal(11u, manager.Mice[1].DeviceID);
    }

    [Fact]
    public void Start_AndStop_ForwardToMonitorAndRaisePropertyChanged()
    {
        var (monitor, manager) = CreateManager();
        var changed = new List<string?>();
        manager.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.False(manager.IsRunning);

        manager.Start();
        Assert.True(manager.IsRunning);
        Assert.Equal(1, monitor.StartCount);
        Assert.Equal("IsRunning", Assert.Single(changed));

        manager.Stop();
        Assert.False(manager.IsRunning);
        Assert.Equal(1, monitor.StopCount);
        Assert.Equal(2, changed.Count);
    }

    [Fact]
    public void InputActivity_IsForwarded_AndHandledFlagIsSharedWithMonitorCaller()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var received = new List<InputEventArgs>();
        manager.InputActivity += (_, e) =>
        {
            received.Add(e);
            e.Handled = true;
        };

        var handled = monitor.RaiseInput(keyboard, InputKey.S, isDown: true);

        Assert.True(handled);
        var args = Assert.Single(received);
        Assert.Same(keyboard, args.InputDevice);
        Assert.Equal(InputKey.S, args.Key);
        Assert.True(args.IsDown);
    }

    [Fact]
    public void History_RecordsKeyEventsButSkipsMouseMovement_AndCanBeCleared()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var mouse = TestDevices.CreateMouse();
        var historyChanged = 0;
        manager.InputMonitorHistoryChanged += (_, _) => historyChanged++;

        monitor.RaiseInput(keyboard, InputKey.S, isDown: true);
        monitor.RaiseInput(mouse, InputKey.MouseMoveLeft, isDown: true);
        monitor.RaiseInput(mouse, InputKey.MouseMoveUp, isDown: false);
        monitor.RaiseInput(mouse, InputKey.MouseWheelUp, isDown: true);
        monitor.RaiseInput(keyboard, InputKey.S, isDown: false);

        Assert.Equal(3, historyChanged);
        var lines = manager.InputMonitorHistory.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
            new[]
            {
                "S on Keyboard_01 pressed",
                "MouseWheelUp on Mouse_01 pressed",
                "S on Keyboard_01 released"
            },
            lines);

        manager.ClearInputMonitorHistory();
        Assert.Equal(string.Empty, manager.InputMonitorHistory);
        Assert.Equal(4, historyChanged);
    }

    [Fact]
    public void DeviceChanged_RefreshesListsRaisesPropertyChangedAndForwardsEvent()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard(5);
        monitor.KeyboardsList.Add(keyboard);
        var changed = new List<string?>();
        manager.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        InputDeviceChangedEventArgs? forwarded = null;
        manager.InputDeviceChanged += (_, e) => forwarded = e;

        monitor.RaiseDeviceChanged(keyboard, isRemoved: false);

        Assert.Contains("Keyboards", changed);
        Assert.Contains("Mice", changed);
        Assert.Equal(2, manager.Keyboards.Count);
        Assert.Same(keyboard, manager.Keyboards[1]);
        Assert.NotNull(forwarded);
        Assert.Same(keyboard, forwarded.ChangedDevice);
        Assert.False(forwarded.IsRemoved);

        monitor.KeyboardsList.Remove(keyboard);
        monitor.RaiseDeviceChanged(keyboard, isRemoved: true);

        Assert.Single(manager.Keyboards);
        Assert.True(forwarded.IsRemoved);
    }

    [Fact]
    public void EmergencyStop_CtrlAltDelete_RaisesOnceAndResets()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var stopCount = 0;
        manager.EmergencyStop += (_, _) => stopCount++;

        monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
        monitor.RaiseInput(keyboard, InputKey.LeftAlt, true);
        Assert.Equal(0, stopCount);

        monitor.RaiseInput(keyboard, InputKey.Delete, true);
        Assert.Equal(1, stopCount);

        // Holding Ctrl+Alt and pressing Delete again triggers another emergency stop.
        monitor.RaiseInput(keyboard, InputKey.Delete, false);
        monitor.RaiseInput(keyboard, InputKey.Delete, true);
        Assert.Equal(2, stopCount);
    }

    [Fact]
    public void EmergencyStop_AcceptsRightControlAndRightAltAndNumpadDelete()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var stopCount = 0;
        manager.EmergencyStop += (_, _) => stopCount++;

        monitor.RaiseInput(keyboard, InputKey.RightControl, true);
        monitor.RaiseInput(keyboard, InputKey.RightAlt, true);
        monitor.RaiseInput(keyboard, InputKey.NumpadDelete, true);

        Assert.Equal(1, stopCount);
    }

    [Fact]
    public void EmergencyLeft_FiveLeftControlPresses_RaiseEventAndResetCounter()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var leftCount = 0;
        var rightCount = 0;
        manager.EmergencyLeft += (_, _) => leftCount++;
        manager.EmergencyRight += (_, _) => rightCount++;

        for (var i = 0; i < 4; i++)
        {
            monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
            monitor.RaiseInput(keyboard, InputKey.LeftControl, false);
        }

        Assert.Equal(0, leftCount);

        // Fifth complete press/release pair triggers the gesture.
        monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
        Assert.Equal(0, leftCount);
        monitor.RaiseInput(keyboard, InputKey.LeftControl, false);
        Assert.Equal(1, leftCount);
        Assert.Equal(0, rightCount);

        // Counter was reset: one more pair does not trigger again.
        monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
        monitor.RaiseInput(keyboard, InputKey.LeftControl, false);
        Assert.Equal(1, leftCount);
    }

    [Fact]
    public void EmergencyRight_FiveRightControlPresses_RaiseRightEventOnly()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var leftCount = 0;
        var rightCount = 0;
        manager.EmergencyLeft += (_, _) => leftCount++;
        manager.EmergencyRight += (_, _) => rightCount++;

        for (var i = 0; i < 5; i++)
        {
            monitor.RaiseInput(keyboard, InputKey.RightControl, true);
            monitor.RaiseInput(keyboard, InputKey.RightControl, false);
        }

        Assert.Equal(0, leftCount);
        Assert.Equal(1, rightCount);
    }

    [Fact]
    public void EmergencyGesture_AnyOtherKeyResetsPartialCounts()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var leftCount = 0;
        manager.EmergencyLeft += (_, _) => leftCount++;

        for (var i = 0; i < 4; i++)
        {
            monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
            monitor.RaiseInput(keyboard, InputKey.LeftControl, false);
        }

        monitor.RaiseInput(keyboard, InputKey.A, true);
        monitor.RaiseInput(keyboard, InputKey.A, false);

        for (var i = 0; i < 4; i++)
        {
            monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
            monitor.RaiseInput(keyboard, InputKey.LeftControl, false);
        }

        Assert.Equal(0, leftCount);

        monitor.RaiseInput(keyboard, InputKey.LeftControl, true);
        monitor.RaiseInput(keyboard, InputKey.LeftControl, false);
        Assert.Equal(1, leftCount);
    }

    [Fact]
    public void EmergencyCounters_AreNotSharedBetweenLeftAndRightControl()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var leftCount = 0;
        var rightCount = 0;
        manager.EmergencyLeft += (_, _) => leftCount++;
        manager.EmergencyRight += (_, _) => rightCount++;

        // Mixing left and right control within a single sequence must not complete either gesture.
        for (var i = 0; i < 5; i++)
        {
            var key = i % 2 == 0 ? InputKey.LeftControl : InputKey.RightControl;
            monitor.RaiseInput(keyboard, key, true);
            monitor.RaiseInput(keyboard, key, false);
        }

        Assert.Equal(0, leftCount);
        Assert.Equal(0, rightCount);
    }

    [Fact]
    public void IsKeyDown_DelegatesToMonitor_AndRejectsNullDevice()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        monitor.SetKeyState(keyboard, InputKey.S, true);

        Assert.True(manager.IsKeyDown(keyboard, InputKey.S));
        Assert.False(manager.IsKeyDown(keyboard, InputKey.D));
        Assert.Throws<ArgumentNullException>(() => manager.IsKeyDown(null!, InputKey.S));
    }

    [Fact]
    public void Dispose_UnsubscribesStopsAndDisposesMonitor()
    {
        var (monitor, manager) = CreateManager();
        var keyboard = TestDevices.CreateKeyboard();
        var activityCount = 0;
        manager.InputActivity += (_, _) => activityCount++;

        manager.Dispose();
        manager.Dispose();

        Assert.Equal(1, monitor.DisposeCount);
        Assert.False(monitor.IsRunning);

        // No event handlers remain attached to the underlying monitor.
        monitor.RaiseInput(keyboard, InputKey.S, true);
        Assert.Equal(0, activityCount);

        manager.Stop();

        Assert.Throws<ObjectDisposedException>(() => manager.Start());
    }
}

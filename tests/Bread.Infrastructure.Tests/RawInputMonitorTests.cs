namespace Bread.Infrastructure.Tests;

using System.Runtime.InteropServices;
using Bread.Core.Domain;
using Bread.Infrastructure.RawInput;

public class RawInputMonitorTests
{
    private static readonly Keyboard FakeKeyboard = new(99, @"HID\TEST", "Keyboard_99", "Fake keyboard");

    private static IntPtr AllocKeyboardPacket(
        IntPtr device,
        ushort makeCode,
        ushort flags,
        ushort virtualKey,
        out uint size)
    {
        var headerSize = Marshal.SizeOf<NativeMethods.RawInputHeader>();
        var payloadSize = Marshal.SizeOf<NativeMethods.RawKeyboard>();
        size = (uint)(headerSize + payloadSize);
        var buffer = Marshal.AllocHGlobal((int)size);
        var header = new NativeMethods.RawInputHeader
        {
            Type = NativeMethods.RimTypeKeyboard,
            Size = size,
            Device = device,
        };
        Marshal.StructureToPtr(header, buffer, false);
        var keyboard = new NativeMethods.RawKeyboard
        {
            MakeCode = makeCode,
            Flags = flags,
            VirtualKey = virtualKey,
        };
        Marshal.StructureToPtr(keyboard, IntPtr.Add(buffer, headerSize), false);
        return buffer;
    }

    private static IntPtr AllocMousePacket(
        IntPtr device,
        ushort flags,
        ushort buttonFlags,
        ushort buttonData,
        int lastX,
        int lastY,
        out uint size)
    {
        var headerSize = Marshal.SizeOf<NativeMethods.RawInputHeader>();
        var payloadSize = Marshal.SizeOf<NativeMethods.RawMouse>();
        size = (uint)(headerSize + payloadSize);
        var buffer = Marshal.AllocHGlobal((int)size);
        var header = new NativeMethods.RawInputHeader
        {
            Type = NativeMethods.RimTypeMouse,
            Size = size,
            Device = device,
        };
        Marshal.StructureToPtr(header, buffer, false);
        var mouse = new NativeMethods.RawMouse
        {
            Flags = flags,
            ButtonFlags = buttonFlags,
            ButtonData = buttonData,
            LastX = lastX,
            LastY = lastY,
        };
        Marshal.StructureToPtr(mouse, IntPtr.Add(buffer, headerSize), false);
        return buffer;
    }

    [Fact]
    public void MouseMoveDeadZone_ClampsToSupportedRange()
    {
        using var monitor = new RawInputMonitor();
        Assert.Equal(1, monitor.MouseMoveDeadZone);

        monitor.MouseMoveDeadZone = -5;
        Assert.Equal(RawInputMonitor.MouseMoveDeadZoneMin, monitor.MouseMoveDeadZone);

        monitor.MouseMoveDeadZone = 99;
        Assert.Equal(RawInputMonitor.MouseMoveDeadZoneMax, monitor.MouseMoveDeadZone);

        monitor.MouseMoveDeadZone = 7;
        Assert.Equal(7, monitor.MouseMoveDeadZone);
    }

    [Fact]
    public void BeforeStart_ReportsStoppedAndUnknownPhysicalState()
    {
        using var monitor = new RawInputMonitor();

        Assert.False(monitor.IsRunning);
        Assert.Null(monitor.IsPhysicallyDown(FakeKeyboard, InputKey.A));
        Assert.False(monitor.IsKeyDown(FakeKeyboard, InputKey.A));

        var diagnostics = monitor.Diagnostics;
        Assert.False(diagnostics.IsRunning);
        Assert.Equal(0, diagnostics.KeyboardCount);
        Assert.Equal(0, diagnostics.MouseCount);
        Assert.Equal(0, diagnostics.InputPackets);
        Assert.Equal(0, diagnostics.KeyboardEvents);
        Assert.Equal(0, diagnostics.MouseEvents);
        Assert.Equal(0, diagnostics.DeviceChangeEvents);

        Assert.Throws<ArgumentNullException>(() => monitor.IsKeyDown(null!, InputKey.A));
        Assert.Throws<ArgumentNullException>(() => monitor.IsPhysicallyDown(null!, InputKey.A));
    }

    [Fact]
    public void StartStop_RunsMessageLoopAndCanRestart()
    {
        using var monitor = new RawInputMonitor();

        monitor.Start();
        try
        {
            Assert.True(monitor.IsRunning);
            var diagnostics = monitor.Diagnostics;
            Assert.True(diagnostics.IsRunning);
            Assert.True(diagnostics.KeyboardCount >= 0);
            Assert.True(diagnostics.MouseCount >= 0);
            Assert.Equal(monitor.Keyboards.Count, diagnostics.KeyboardCount);
            Assert.Equal(monitor.Mice.Count, diagnostics.MouseCount);
            Assert.Null(monitor.IsPhysicallyDown(FakeKeyboard, InputKey.A));

            // Starting again while running is a no-op.
            monitor.Start();
            Assert.True(monitor.IsRunning);
        }
        finally
        {
            monitor.Stop();
        }

        Assert.False(monitor.IsRunning);
        Assert.Empty(monitor.Keyboards);
        Assert.Empty(monitor.Mice);
        monitor.Stop();

        // A stopped monitor can be started again.
        monitor.Start();
        Assert.True(monitor.IsRunning);
        monitor.Stop();
        Assert.False(monitor.IsRunning);
    }

    [Fact]
    public void Dispose_IsIdempotentAndRejectsFurtherStarts()
    {
        var monitor = new RawInputMonitor();
        monitor.Dispose();
        monitor.Dispose();

        Assert.False(monitor.IsRunning);
        Assert.Throws<ObjectDisposedException>(() => monitor.Start());
    }

    [Fact]
    public void ProcessRawInputBuffer_Keyboard_DedupsRepeatedNotificationsAndRejectsMalformedPackets()
    {
        using var monitor = new RawInputMonitor();
        var handle = new IntPtr(0x1001);
        var device = monitor.AddOrAttach(handle, @"HID\VID_0001&PID_0001", isKeyboard: true, out var isNew, out var stateChanged);
        Assert.True(isNew);
        Assert.True(stateChanged);
        Assert.Single(monitor.Keyboards);

        var events = new List<InputEventArgs>();
        monitor.InputActivity += (_, args) => events.Add(args);

        var down = AllocKeyboardPacket(handle, (ushort)InputKey.S, flags: 0, virtualKey: 0x53, out var downSize);
        var up = AllocKeyboardPacket(handle, (ushort)InputKey.S, RawInputParser.RiKeyBreak, 0x53, out var upSize);
        try
        {
            monitor.ProcessRawInputBuffer(down, downSize);
            monitor.ProcessRawInputBuffer(down, downSize);
            monitor.ProcessRawInputBuffer(down, downSize);
            monitor.ProcessRawInputBuffer(up, upSize);
            monitor.ProcessRawInputBuffer(up, upSize);

            Assert.Collection(
                events,
                e =>
                {
                    Assert.Equal(InputKey.S, e.Key);
                    Assert.True(e.IsDown);
                },
                e =>
                {
                    Assert.Equal(InputKey.S, e.Key);
                    Assert.False(e.IsDown);
                });

            var diagnostics = monitor.Diagnostics;
            Assert.Equal(1, diagnostics.KeyboardCount);
            Assert.Equal(0, diagnostics.MouseCount);
            Assert.Equal(5, diagnostics.KeyboardEvents);
            Assert.Equal(3, diagnostics.DuplicateEventsFiltered);
            Assert.Equal(0, diagnostics.MalformedPackets);
            Assert.False(monitor.IsKeyDown(device.Keyboard, InputKey.S));
        }
        finally
        {
            Marshal.FreeHGlobal(down);
            Marshal.FreeHGlobal(up);
        }

        var tiny = Marshal.AllocHGlobal(8);
        try
        {
            // Zero-length packets are ignored; every other truncated/oversized packet is malformed.
            monitor.ProcessRawInputBuffer(IntPtr.Zero, 0);
            monitor.ProcessRawInputBuffer(IntPtr.Zero, 64);
            monitor.ProcessRawInputBuffer(tiny, 4);
            monitor.ProcessRawInputBuffer(tiny, 8);
            monitor.ProcessRawInputBuffer(tiny, 4097);

            Assert.Equal(3, monitor.Diagnostics.MalformedPackets);
            Assert.Equal(1, monitor.Diagnostics.KeyboardCount);
        }
        finally
        {
            Marshal.FreeHGlobal(tiny);
        }

        Assert.Equal(0, monitor.Diagnostics.KeyboardEvents - 5);
    }

    [Fact]
    public void ProcessRawInputBuffer_Mouse_DedupsRepeatedButtonNotifications()
    {
        using var monitor = new RawInputMonitor();
        var handle = new IntPtr(0x2001);
        monitor.AddOrAttach(handle, @"HID\VID_0002&PID_0002", isKeyboard: false, out _, out _);
        var events = new List<InputEventArgs>();
        monitor.InputActivity += (_, args) => events.Add(args);

        var down = AllocMousePacket(handle, 0, RawInputParser.RiMouseLeftButtonDown, 0, 0, 0, out var downSize);
        var up = AllocMousePacket(handle, 0, RawInputParser.RiMouseLeftButtonUp, 0, 0, 0, out var upSize);
        var malformed = AllocMousePacket(handle, 0, RawInputParser.RiMouseLeftButtonDown, 0, 0, 0, out var malformedSize);
        try
        {
            monitor.ProcessRawInputBuffer(down, downSize);
            monitor.ProcessRawInputBuffer(down, downSize);
            monitor.ProcessRawInputBuffer(up, upSize);
            monitor.ProcessRawInputBuffer(up, upSize);
            // A mouse header followed by fewer bytes than RAWMOUSE needs is rejected.
            monitor.ProcessRawInputBuffer(malformed, malformedSize - 4);

            Assert.Collection(
                events,
                e =>
                {
                    Assert.Equal(InputKey.MouseLeftButton, e.Key);
                    Assert.True(e.IsDown);
                },
                e =>
                {
                    Assert.Equal(InputKey.MouseLeftButton, e.Key);
                    Assert.False(e.IsDown);
                });
            Assert.Equal(2, monitor.Diagnostics.DuplicateEventsFiltered);
            Assert.Equal(1, monitor.Diagnostics.MalformedPackets);
            Assert.Equal(1, monitor.Diagnostics.MouseCount);
        }
        finally
        {
            Marshal.FreeHGlobal(down);
            Marshal.FreeHGlobal(up);
            Marshal.FreeHGlobal(malformed);
        }
    }

    [Fact]
    public void ProcessRawInputBuffer_Mouse_RaisesMouseMovementAndCountsSamples()
    {
        using var monitor = new RawInputMonitor();
        var handle = new IntPtr(0x2101);
        monitor.AddOrAttach(handle, @"HID\VID_0004&PID_0004", isKeyboard: false, out var deviceAdded, out _);
        var mouseDevice = monitor.Mice.Single();
        var movements = new List<MouseMovementEventArgs>();
        monitor.MouseMovement += (_, args) => movements.Add(args);

        var moved = AllocMousePacket(handle, 0, 0, 0, 15, -9, out var movedSize);
        var zero = AllocMousePacket(handle, 0, 0, 0, 0, 0, out var zeroSize);
        var absolute = AllocMousePacket(handle, RawInputParser.MouseMoveAbsolute, 0, 0, 400, 300, out var absoluteSize);
        try
        {
            monitor.ProcessRawInputBuffer(moved, movedSize);
            monitor.ProcessRawInputBuffer(zero, zeroSize);
            monitor.ProcessRawInputBuffer(absolute, absoluteSize);

            // Relative movement is reported regardless of the monitor deadzone; zero and
            // absolute packets are not movement samples.
            var sample = Assert.Single(movements);
            Assert.Equal(mouseDevice, sample.InputDevice);
            Assert.Equal(15, sample.DeltaX);
            Assert.Equal(-9, sample.DeltaY);
            Assert.True(sample.TimestampTicks > 0);
            Assert.Equal(1, monitor.MouseMovementSamples);
            Assert.Equal(1, monitor.Diagnostics.MouseMovementSamples);
            Assert.True(deviceAdded);
        }
        finally
        {
            Marshal.FreeHGlobal(moved);
            Marshal.FreeHGlobal(zero);
            Marshal.FreeHGlobal(absolute);
        }

        // Absolute/zero packets do not raise movement samples.
        Assert.Single(movements);
    }

    [Fact]
    public void DeviceHandles_AreOwnedReassignedOnReconnectAndRemovedOnce()
    {
        using var monitor = new RawInputMonitor();
        var path = @"HID\VID_0003&PID_0003";
        var handle1 = new IntPtr(0x3001);
        var handle2 = new IntPtr(0x3002);
        var handle3 = new IntPtr(0x3003);

        monitor.AddOrAttach(handle1, path, isKeyboard: true, out var isNew, out var stateChanged);
        Assert.True(isNew);
        Assert.True(stateChanged);

        monitor.AddOrAttach(handle1, path, isKeyboard: true, out isNew, out stateChanged);
        Assert.False(isNew);
        Assert.False(stateChanged);

        monitor.AddOrAttach(handle2, path, isKeyboard: true, out isNew, out stateChanged);
        Assert.False(isNew);
        Assert.True(stateChanged);

        var changed = new List<InputDeviceChangedEventArgs>();
        monitor.InputDeviceChanged += (_, args) => changed.Add(args);

        // The old handle no longer belongs to the device, so removing it is a no-op.
        monitor.RemoveDevice(handle1);
        Assert.Empty(changed);
        Assert.Single(monitor.Keyboards);

        var events = new List<InputEventArgs>();
        monitor.InputActivity += (_, args) => events.Add(args);

        var down = AllocKeyboardPacket(handle2, (ushort)InputKey.A, 0, 0x41, out var downSize);
        try
        {
            monitor.ProcessRawInputBuffer(down, downSize);
            Assert.Single(events);
            Assert.True(monitor.IsKeyDown(monitor.Keyboards[0], InputKey.A));
        }
        finally
        {
            Marshal.FreeHGlobal(down);
        }

        monitor.RemoveDevice(handle2);
        var removed = Assert.Single(changed);
        Assert.True(removed.IsRemoved);
        Assert.Empty(monitor.Keyboards);
        Assert.False(monitor.IsKeyDown(removed.ChangedDevice, InputKey.A));

        monitor.RemoveDevice(handle2);
        Assert.Single(changed);

        // Reattaching the same path on a new handle is a state change and clears held keys.
        monitor.AddOrAttach(handle3, path, isKeyboard: true, out isNew, out stateChanged);
        Assert.False(isNew);
        Assert.True(stateChanged);
        Assert.Single(monitor.Keyboards);
        Assert.False(monitor.IsKeyDown(monitor.Keyboards[0], InputKey.A));

        events.Clear();
        var downAgain = AllocKeyboardPacket(handle3, (ushort)InputKey.A, 0, 0x41, out var againSize);
        try
        {
            monitor.ProcessRawInputBuffer(downAgain, againSize);
            Assert.Single(events);
            Assert.True(events[0].IsDown);
        }
        finally
        {
            Marshal.FreeHGlobal(downAgain);
        }
    }
}

namespace Bread.Infrastructure.Tests;

using Bread.Core.Domain;
using Bread.Infrastructure.RawInput;

public class RawInputMonitorTests
{
    private static readonly Keyboard FakeKeyboard = new(99, @"HID\TEST", "Keyboard_99", "Fake keyboard");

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
}

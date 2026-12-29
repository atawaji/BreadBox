namespace Bread.Infrastructure.Tests;

using Bread.Core.Domain;
using Bread.Infrastructure.RawInput;

public class RawInputStateTrackerTests
{
    private static RawInputKeyEvent Event(InputKey key, bool isDown, bool autoRelease = false) =>
        new(key, isDown, autoRelease, Timestamp: 1);

    [Fact]
    public void TryAccept_FiltersRepeatedMakeAndBreakTransitions()
    {
        var tracker = new RawInputStateTracker();

        Assert.True(tracker.TryAccept("kbd", Event(InputKey.S, isDown: true)));
        Assert.True(tracker.IsDown("kbd", InputKey.S));
        Assert.False(tracker.TryAccept("kbd", Event(InputKey.S, isDown: true)));

        Assert.True(tracker.TryAccept("kbd", Event(InputKey.S, isDown: false)));
        Assert.False(tracker.IsDown("kbd", InputKey.S));
        Assert.False(tracker.TryAccept("kbd", Event(InputKey.S, isDown: false)));
        Assert.True(tracker.TryAccept("kbd", Event(InputKey.S, isDown: true)));
    }

    [Fact]
    public void TryAccept_AlwaysForwardsAutoReleasePulses()
    {
        var tracker = new RawInputStateTracker();

        Assert.True(tracker.TryAccept("mouse", Event(InputKey.MouseWheelUp, isDown: true, autoRelease: true)));
        Assert.True(tracker.TryAccept("mouse", Event(InputKey.MouseWheelUp, isDown: true, autoRelease: true)));
        Assert.True(tracker.IsDown("mouse", InputKey.MouseWheelUp));

        Assert.True(tracker.TryAccept("mouse", Event(InputKey.MouseWheelUp, isDown: false)));
        Assert.False(tracker.IsDown("mouse", InputKey.MouseWheelUp));
        Assert.False(tracker.TryAccept("mouse", Event(InputKey.MouseWheelUp, isDown: false)));
    }

    [Fact]
    public void TryAccept_TracksDevicesIndependently()
    {
        var tracker = new RawInputStateTracker();

        Assert.True(tracker.TryAccept("kbd-1", Event(InputKey.S, isDown: true)));
        Assert.True(tracker.TryAccept("kbd-2", Event(InputKey.S, isDown: true)));
        Assert.True(tracker.IsDown("kbd-1", InputKey.S));
        Assert.True(tracker.IsDown("kbd-2", InputKey.S));

        tracker.RemoveDevice("kbd-1");
        Assert.False(tracker.IsDown("kbd-1", InputKey.S));
        Assert.True(tracker.IsDown("kbd-2", InputKey.S));
        Assert.True(tracker.TryAccept("kbd-1", Event(InputKey.S, isDown: true)));
    }

    [Fact]
    public void Clear_RemovesAllDeviceState()
    {
        var tracker = new RawInputStateTracker();
        tracker.TryAccept("kbd", Event(InputKey.A, isDown: true));
        tracker.TryAccept("mouse", Event(InputKey.MouseLeftButton, isDown: true));

        tracker.Clear();

        Assert.False(tracker.IsDown("kbd", InputKey.A));
        Assert.False(tracker.IsDown("mouse", InputKey.MouseLeftButton));
        Assert.True(tracker.TryAccept("kbd", Event(InputKey.A, isDown: true)));
    }
}

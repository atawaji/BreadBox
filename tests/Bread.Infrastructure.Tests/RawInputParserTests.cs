namespace Bread.Infrastructure.Tests;

using Bread.Core.Domain;
using Bread.Infrastructure.RawInput;

public class RawInputParserTests
{
    [Fact]
    public void ParseKeyboard_BasicMakeAndBreak_MapsToLogicalKey()
    {
        var down = RawInputParser.ParseKeyboard((ushort)InputKey.S, flags: 0, virtualKey: 0x53);
        Assert.NotNull(down);
        Assert.Equal(InputKey.S, down.Value.Key);
        Assert.True(down.Value.IsDown);
        Assert.False(down.Value.AutoRelease);

        var up = RawInputParser.ParseKeyboard((ushort)InputKey.S, RawInputParser.RiKeyBreak, virtualKey: 0x53);
        Assert.NotNull(up);
        Assert.Equal(InputKey.S, up.Value.Key);
        Assert.False(up.Value.IsDown);
    }

    [Fact]
    public void ParseKeyboard_E0PrefixedKeys_UseCorrectedKeyMap()
    {
        var media = RawInputParser.ParseKeyboard((ushort)InputKey.Q, RawInputParser.RiKeyE0, 0);
        Assert.NotNull(media);
        Assert.Equal(InputKey.MediaPreviousTrack, media.Value.Key);
        Assert.True(media.Value.IsDown);

        var nav = RawInputParser.ParseKeyboard((ushort)InputKey.Q, RawInputParser.RiKeyE0 | RawInputParser.RiKeyBreak, 0);
        Assert.NotNull(nav);
        Assert.Equal(InputKey.MediaPreviousTrack, nav.Value.Key);
        Assert.False(nav.Value.IsDown);

        var rightControl = RawInputParser.ParseKeyboard((ushort)InputKey.LeftControl, RawInputParser.RiKeyE0, 0);
        Assert.NotNull(rightControl);
        Assert.Equal(InputKey.RightControl, rightControl.Value.Key);

        var rightAlt = RawInputParser.ParseKeyboard((ushort)InputKey.LeftAlt, RawInputParser.RiKeyE0, 0);
        Assert.Equal(InputKey.RightAlt, rightAlt!.Value.Key);
    }

    [Fact]
    public void ParseKeyboard_E1PrefixedControl_MapsToPause()
    {
        var down = RawInputParser.ParseKeyboard(
            (ushort)InputKey.LeftControl,
            RawInputParser.RiKeyE1,
            0);
        Assert.NotNull(down);
        Assert.Equal(InputKey.Pause, down.Value.Key);
        Assert.True(down.Value.IsDown);

        var up = RawInputParser.ParseKeyboard(
            (ushort)InputKey.LeftControl,
            RawInputParser.RiKeyE1 | RawInputParser.RiKeyBreak,
            0);
        Assert.Equal(InputKey.Pause, up!.Value.Key);
        Assert.False(up.Value.IsDown);
    }

    [Fact]
    public void ParseKeyboard_IgnoresFakeUnknownAndEmptyPackets()
    {
        // Zero make code or the fake-key marker 0xFF must be dropped.
        Assert.Null(RawInputParser.ParseKeyboard(0, 0, 0x41));
        Assert.Null(RawInputParser.ParseKeyboard(0x1E, 0, 0xFF));

        // Extended-prefixed keys that the legacy key map does not know are ignored.
        Assert.Null(RawInputParser.ParseKeyboard((ushort)InputKey.A, RawInputParser.RiKeyE0, 0));
        Assert.Null(RawInputParser.ParseKeyboard((ushort)InputKey.S, RawInputParser.RiKeyE1, 0));
        Assert.Null(RawInputParser.ParseKeyboard(
            (ushort)InputKey.A,
            RawInputParser.RiKeyE0 | RawInputParser.RiKeyBreak,
            0));
    }

    [Fact]
    public void ParseMouse_Buttons_AreReportedWithTheirDirection()
    {
        var events = RawInputParser.ParseMouse(
            flags: 0,
            buttonFlags: RawInputParser.RiMouseLeftButtonDown
                | RawInputParser.RiMouseRightButtonDown
                | RawInputParser.RiMouseRightButtonUp
                | RawInputParser.RiMouseMiddleButtonDown
                | RawInputParser.RiMouseButton4Down
                | RawInputParser.RiMouseButton5Up,
            buttonData: 0,
            lastX: 0,
            lastY: 0,
            moveDeadZone: 1);

        Assert.Collection(
            events,
            e =>
            {
                Assert.Equal(InputKey.MouseLeftButton, e.Key);
                Assert.True(e.IsDown);
                Assert.False(e.AutoRelease);
            },
            e =>
            {
                Assert.Equal(InputKey.MouseRightButton, e.Key);
                Assert.True(e.IsDown);
            },
            e =>
            {
                Assert.Equal(InputKey.MouseRightButton, e.Key);
                Assert.False(e.IsDown);
            },
            e => Assert.Equal(InputKey.MouseMiddleButton, e.Key),
            e => Assert.Equal(InputKey.MouseExtraLeft, e.Key),
            e =>
            {
                Assert.Equal(InputKey.MouseExtraRight, e.Key);
                Assert.False(e.IsDown);
            });
    }

    [Fact]
    public void ParseMouse_WheelAndHorizontalWheel_AreAutoReleased()
    {
        var up = Assert.Single(RawInputParser.ParseMouse(0, RawInputParser.RiMouseWheel, 120, 0, 0, 1));
        Assert.Equal(InputKey.MouseWheelUp, up.Key);
        Assert.True(up.IsDown);
        Assert.True(up.AutoRelease);

        var down = Assert.Single(RawInputParser.ParseMouse(0, RawInputParser.RiMouseWheel, -120, 0, 0, 1));
        Assert.Equal(InputKey.MouseWheelDown, down.Key);

        var right = Assert.Single(RawInputParser.ParseMouse(0, RawInputParser.RiMouseHWheel, 120, 0, 0, 1));
        Assert.Equal(InputKey.MouseWheelRight, right.Key);

        var left = Assert.Single(RawInputParser.ParseMouse(0, RawInputParser.RiMouseHWheel, -120, 0, 0, 1));
        Assert.Equal(InputKey.MouseWheelLeft, left.Key);

        Assert.Empty(RawInputParser.ParseMouse(0, RawInputParser.RiMouseWheel, 0, 0, 0, 1));
    }

    [Fact]
    public void ParseMouse_Movement_RespectsDeadZoneAndAbsoluteFlag()
    {
        Assert.Empty(RawInputParser.ParseMouse(0, 0, 0, 1, -1, moveDeadZone: 1));
        Assert.Empty(RawInputParser.ParseMouse(0, 0, 0, 12, -12, moveDeadZone: 12));

        var events = RawInputParser.ParseMouse(0, 0, 0, -2, 3, moveDeadZone: 1);
        Assert.Collection(
            events,
            e =>
            {
                Assert.Equal(InputKey.MouseMoveLeft, e.Key);
                Assert.True(e.IsDown);
                Assert.True(e.AutoRelease);
            },
            e =>
            {
                Assert.Equal(InputKey.MouseMoveDown, e.Key);
                Assert.True(e.IsDown);
                Assert.True(e.AutoRelease);
            });

        var diagonal = RawInputParser.ParseMouse(0, 0, 0, 2, -2, moveDeadZone: 1);
        Assert.Equal(new[] { InputKey.MouseMoveRight, InputKey.MouseMoveUp }, diagonal.Select(e => e.Key));

        // Absolute coordinates (tablets, RDP) must not be treated as movement deltas.
        Assert.Empty(RawInputParser.ParseMouse(RawInputParser.MouseMoveAbsolute, 0, 0, 4000, -4000, moveDeadZone: 1));
    }
}

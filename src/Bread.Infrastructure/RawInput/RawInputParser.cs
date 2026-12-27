namespace Bread.Infrastructure.RawInput;

using System.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Input;

/// <summary>
/// A single logical key event decoded from a raw keyboard or mouse packet.
/// </summary>
public readonly record struct RawInputKeyEvent(InputKey Key, bool IsDown, bool AutoRelease, long Timestamp);

/// <summary>
/// Pure, platform-independent translation of Raw Input packets into logical key events.
/// </summary>
public static class RawInputParser
{
    public const ushort RiKeyBreak = 0x01;
    public const ushort RiKeyE0 = 0x02;
    public const ushort RiKeyE1 = 0x04;

    public const ushort MouseMoveAbsolute = 0x01;

    public const ushort RiMouseLeftButtonDown = 0x0001;
    public const ushort RiMouseLeftButtonUp = 0x0002;
    public const ushort RiMouseRightButtonDown = 0x0004;
    public const ushort RiMouseRightButtonUp = 0x0008;
    public const ushort RiMouseMiddleButtonDown = 0x0010;
    public const ushort RiMouseMiddleButtonUp = 0x0020;
    public const ushort RiMouseButton4Down = 0x0040;
    public const ushort RiMouseButton4Up = 0x0080;
    public const ushort RiMouseButton5Down = 0x0100;
    public const ushort RiMouseButton5Up = 0x0200;
    public const ushort RiMouseWheel = 0x0400;
    public const ushort RiMouseHWheel = 0x0800;

    /// <summary>
    /// Decodes a raw keyboard packet. Returns <see langword="null"/> for fake keys
    /// (<c>VKey == 0xFF</c>) and corrected keys that map to <see cref="InputKey.Unknown"/>.
    /// </summary>
    public static RawInputKeyEvent? ParseKeyboard(ushort makeCode, ushort flags, ushort virtualKey)
    {
        if (makeCode == 0 || virtualKey == 0xFF)
        {
            return null;
        }

        var state = (KeyState)(flags & (RiKeyBreak | RiKeyE0 | RiKeyE1));
        var corrected = KeysHelper.GetCorrectedKey((InputKey)makeCode, state);
        if (corrected == InputKey.Unknown)
        {
            return null;
        }

        var isDown = (state & KeyState.Up) == 0;
        var timestamp = Stopwatch.GetTimestamp();
        return new RawInputKeyEvent(corrected, isDown, AutoRelease: false, Timestamp: timestamp);
    }

    /// <summary>
    /// Decodes a raw mouse packet into logical key events, preserving the legacy
    /// button, wheel and movement dead-zone behavior.
    /// </summary>
    public static IReadOnlyList<RawInputKeyEvent> ParseMouse(
        ushort flags,
        ushort buttonFlags,
        short buttonData,
        int lastX,
        int lastY,
        int moveDeadZone)
    {
        var events = new List<RawInputKeyEvent>(8);
        var timestamp = Stopwatch.GetTimestamp();

        AddButton(events, buttonFlags, RiMouseLeftButtonDown, RiMouseLeftButtonUp, InputKey.MouseLeftButton, timestamp);
        AddButton(events, buttonFlags, RiMouseRightButtonDown, RiMouseRightButtonUp, InputKey.MouseRightButton, timestamp);
        AddButton(events, buttonFlags, RiMouseMiddleButtonDown, RiMouseMiddleButtonUp, InputKey.MouseMiddleButton, timestamp);
        AddButton(events, buttonFlags, RiMouseButton4Down, RiMouseButton4Up, InputKey.MouseExtraLeft, timestamp);
        AddButton(events, buttonFlags, RiMouseButton5Down, RiMouseButton5Up, InputKey.MouseExtraRight, timestamp);

        if ((buttonFlags & RiMouseWheel) != 0)
        {
            if (buttonData > 0)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseWheelUp, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
            else if (buttonData < 0)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseWheelDown, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
        }

        if ((buttonFlags & RiMouseHWheel) != 0)
        {
            if (buttonData > 0)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseWheelRight, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
            else if (buttonData < 0)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseWheelLeft, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
        }

        // Absolute pointing devices (tablets, RDP) report coordinates, not deltas.
        if ((flags & MouseMoveAbsolute) == 0)
        {
            if (lastX < -moveDeadZone)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseMoveLeft, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
            else if (lastX > moveDeadZone)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseMoveRight, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }

            if (lastY < -moveDeadZone)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseMoveUp, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
            else if (lastY > moveDeadZone)
            {
                events.Add(new RawInputKeyEvent(InputKey.MouseMoveDown, IsDown: true, AutoRelease: true, Timestamp: timestamp));
            }
        }

        return events;
    }

    private static void AddButton(
        List<RawInputKeyEvent> events,
        ushort buttonFlags,
        ushort downFlag,
        ushort upFlag,
        InputKey key,
        long timestamp)
    {
        if ((buttonFlags & downFlag) != 0)
        {
            events.Add(new RawInputKeyEvent(key, IsDown: true, AutoRelease: false, Timestamp: timestamp));
        }

        if ((buttonFlags & upFlag) != 0)
        {
            events.Add(new RawInputKeyEvent(key, IsDown: false, AutoRelease: false, Timestamp: timestamp));
        }
    }
}

namespace Bread.Infrastructure.Tests;

using Bread.Core.Domain;
using Bread.Infrastructure.RawInput;

public class RawInputDeviceTests
{
    [Theory]
    [InlineData(
        @"\\?\HID#VID_046D&PID_C31C#7&0&0#{4d36e96b-e325-11ce-bfc1-08002be10318}",
        @"HID\VID_046D&PID_C31C\7&0&0")]
    [InlineData(
        @"\??\ACPI#PNP0303#4&1234&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}",
        @"ACPI\PNP0303\4&1234&0")]
    [InlineData(
        @"HID#VID_1234&PID_5678#9&1&2#",
        @"HID\VID_1234&PID_5678\9&1&2")]
    [InlineData(
        @"USB#ROOT_HUB30#5&abc&0#{guid}",
        @"USB\ROOT_HUB30\5&abc&0")]
    public void ToRegistryPath_ConvertsInterfacePaths(string interfacePath, string expected)
    {
        Assert.Equal(expected, RawInputDevicePath.ToRegistryPath(interfacePath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"\\?\HID")]
    [InlineData("HID#VID_1")]
    public void ToRegistryPath_ReturnsNullForIncompletePaths(string? interfacePath)
    {
        Assert.Null(RawInputDevicePath.ToRegistryPath(interfacePath));
    }

    [Fact]
    public void ResolveFriendlyName_FallsBackForMissingOrInvalidPaths()
    {
        Assert.Equal("n/a", RawInputDevicePath.ResolveFriendlyName(null, isKeyboard: true));
        Assert.Equal("n/a", RawInputDevicePath.ResolveFriendlyName(string.Empty, isKeyboard: false));
        Assert.Equal("n/a", RawInputDevicePath.ResolveFriendlyName("not a device path", isKeyboard: true));
        Assert.Equal(
            "n/a",
            RawInputDevicePath.ResolveFriendlyName(
                @"\\?\HID#VID_FFFF&PID_FFFF#KS-TEST-NOT-PRESENT#{00000000-0000-0000-0000-000000000000}",
                isKeyboard: true));
    }

    [Fact]
    public void BuildStrongName_NumbersKeyboardsAndMicePerType()
    {
        Assert.Equal("Keyboard_01", RawInputDeviceInfo.BuildStrongName(1, isKeyboard: true));
        Assert.Equal("Keyboard_04", RawInputDeviceInfo.BuildStrongName(4, isKeyboard: true));
        Assert.Equal("Keyboard_10", RawInputDeviceInfo.BuildStrongName(10, isKeyboard: true));
        Assert.Equal("Mouse_01", RawInputDeviceInfo.BuildStrongName(11, isKeyboard: false));
        Assert.Equal("Mouse_04", RawInputDeviceInfo.BuildStrongName(14, isKeyboard: false));
    }

    [Fact]
    public void KeyboardInfo_ExposesKeyboardDeviceAndCachesIt()
    {
        const string path = @"\\?\HID#VID_FFFF&PID_FFFF#KS-TEST-KBD#{00000000-0000-0000-0000-000000000000}";
        var info = new RawInputDeviceInfo(3, path, isKeyboard: true);

        Assert.Equal(3u, info.DeviceId);
        Assert.Equal(path, info.DevicePath);
        Assert.Equal(path, info.HardwareId);
        Assert.True(info.IsKeyboard);
        Assert.True(info.IsAttached);
        Assert.Equal("Keyboard_03", info.StrongName);
        Assert.Equal("n/a", info.FriendlyName);

        var keyboard = info.Keyboard;
        Assert.Same(keyboard, info.Keyboard);
        Assert.Same(keyboard, info.InputDevice);
        Assert.True(info.InputDevice.IsKeyboard);
        Assert.Equal(3u, keyboard.DeviceID);
        Assert.Equal(path, keyboard.HardwareID);
        Assert.Equal("Keyboard_03", keyboard.StrongName);
        Assert.Equal("n/a", keyboard.FriendlyName);
    }

    [Fact]
    public void MouseInfo_ExposesMouseDeviceAndRejectsBlankPath()
    {
        const string path = @"\\?\HID#VID_FFFF&PID_FFFE#KS-TEST-MOUSE#{00000000-0000-0000-0000-000000000000}";
        var info = new RawInputDeviceInfo(11, path, isKeyboard: false);

        Assert.False(info.IsKeyboard);
        Assert.Equal("Mouse_01", info.StrongName);
        var mouse = info.Mouse;
        Assert.Same(mouse, info.Mouse);
        Assert.Same(mouse, info.InputDevice);
        Assert.IsType<Mouse>(info.InputDevice);
        Assert.False(mouse.IsKeyboard);
        Assert.Equal(11u, mouse.DeviceID);

        Assert.Throws<ArgumentException>(() => new RawInputDeviceInfo(1, "  ", isKeyboard: true));
    }
}

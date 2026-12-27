namespace Bread.Desktop.Tests;

using Bread.Desktop.Services;

public class DriverInstallationTests
{
    [Theory]
    [InlineData(new[] { "--install-driver" }, true)]
    [InlineData(new[] { "--INSTALL-DRIVER" }, true)]
    [InlineData(new[] { "--other", "--install-driver" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--install" }, false)]
    public void IsInstallDriverRequest_DetectsHelperSwitch(string[] args, bool expected) =>
        Assert.Equal(expected, DriverInstallation.IsInstallDriverRequest(args));
}

namespace Bread.Desktop.Tests;

using System.Reflection;
using Bread.Desktop.ViewModels;

public class AboutViewModelTests
{
    [Fact]
    public void Constructor_ExposesNameReleaseLabelAndBuildVersion()
    {
        var vm = new AboutViewModel();

        var informational = typeof(AboutViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var expectedVersion = informational?.Split('+')[0].Trim();

        Assert.Equal("Bread", vm.AppName);
        Assert.Equal("pre-release", vm.ReleaseLabel);
        Assert.False(string.IsNullOrWhiteSpace(vm.BuildVersion));
        if (!string.IsNullOrWhiteSpace(expectedVersion))
        {
            Assert.Equal(expectedVersion, vm.BuildVersion);
        }

        Assert.Contains(vm.BuildVersion, vm.VersionLine, StringComparison.Ordinal);
        Assert.Contains("pre-release", vm.VersionLine, StringComparison.Ordinal);
        Assert.Equal(AboutViewModel.AuthorUrlValue, vm.AuthorUrl);
        Assert.Equal(AboutViewModel.RepositoryUrlValue, vm.RepositoryUrl);
        Assert.Equal("https://github.com/atawaji", vm.AuthorUrl);
        Assert.Equal("https://github.com/atawaji/KeyboardSplitterXbox-master", vm.RepositoryUrl);
    }

    [Fact]
    public void OpenCommands_UseInjectedOpenerAndRejectBlankUrl()
    {
        var opened = new List<string>();
        var vm = new AboutViewModel(url => opened.Add(url));

        Assert.True(vm.OpenAuthorCommand.CanExecute(null));
        Assert.True(vm.OpenRepositoryCommand.CanExecute(null));
        vm.OpenAuthorCommand.Execute(null);
        vm.OpenRepositoryCommand.Execute(null);
        Assert.Equal(new[] { vm.AuthorUrl, vm.RepositoryUrl }, opened);

        var mouseCredit = vm.ModelCredits.Single(credit =>
            credit.Name.Contains("Mouse", StringComparison.OrdinalIgnoreCase));
        Assert.True(vm.OpenCreditCommand.CanExecute(mouseCredit));
        vm.OpenCreditCommand.Execute(mouseCredit);
        Assert.Equal(mouseCredit.Url, opened[^1]);
        Assert.Equal("https://www.cgtrader.com/items/6950150/download-page", opened[^1]);

        var keyless = vm.ReferenceCredits.Single(credit => string.IsNullOrWhiteSpace(credit.Url));
        Assert.False(vm.OpenCreditCommand.CanExecute(keyless));
        var count = opened.Count;
        vm.OpenCreditCommand.Execute(keyless);
        Assert.Equal(count, opened.Count);

        var blank = new AboutCredit("Blank", "Nobody", "None", "No source URL");
        Assert.False(vm.OpenCreditCommand.CanExecute(blank));
        vm.OpenCreditCommand.Execute(blank);
        Assert.Equal(count, opened.Count);

        Assert.False(vm.OpenCreditCommand.CanExecute(null));
        Assert.False(vm.OpenCreditCommand.CanExecute("not a credit"));
        vm.OpenCreditCommand.Execute(null);
        vm.OpenCreditCommand.Execute("not a credit");
        Assert.Equal(count, opened.Count);
    }

    [Fact]
    public void Credits_CoverModelsReferenceProjectsAndRuntimeDependencies()
    {
        var vm = new AboutViewModel(_ => { });

        Assert.Equal(4, vm.ModelCredits.Count);
        Assert.Equal(7, vm.ReferenceCredits.Count);
        Assert.Equal(5, vm.RuntimeCredits.Count);

        Assert.Contains(vm.ModelCredits, credit =>
            credit.Name == "Mouse model"
            && credit.Credit == "CaptGalaxyStar"
            && credit.Url == "https://www.cgtrader.com/items/6950150/download-page"
            && credit.License.Contains("Credit-only", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(vm.ModelCredits, credit => credit.Name.Contains("Keyboard model", StringComparison.Ordinal));
        Assert.Contains(vm.ModelCredits, credit => credit.Name == "Xbox One controller model" && credit.Credit == "Larf");
        Assert.Contains(vm.ModelCredits, credit => credit.Name == "DualSense controller model" && credit.Credit == "Larf");

        foreach (var name in new[]
        {
            "3D Controller Overlay +", "Gamepad Mapping", "Karabiner GUI", "Xbox 360 SVG Controller",
            "PadForge", "Controller2Key", "keyboard-main",
        })
        {
            Assert.Contains(vm.ReferenceCredits, credit => credit.Name == name);
        }

        foreach (var name in new[]
        {
            "HIDMaestro", "WPF-UI", "Microsoft.Extensions.Logging / DependencyInjection",
            "xUnit and Microsoft.NET.Test.Sdk", "hidshim",
        })
        {
            Assert.Contains(vm.RuntimeCredits, credit => credit.Name == name);
        }

        foreach (var credit in vm.ModelCredits.Concat(vm.ReferenceCredits).Concat(vm.RuntimeCredits))
        {
            Assert.False(string.IsNullOrWhiteSpace(credit.Name));
            Assert.False(string.IsNullOrWhiteSpace(credit.Credit));
            Assert.False(string.IsNullOrWhiteSpace(credit.License));
            Assert.False(string.IsNullOrWhiteSpace(credit.Summary));
        }
    }

    [Fact]
    public void OfflineNotices_AreAvailableWithoutNetwork()
    {
        var vm = new AboutViewModel(_ => { });

        Assert.Contains("MIT License", vm.HidMaestroLicense, StringComparison.Ordinal);
        Assert.Contains("Permission is hereby granted", vm.HidMaestroLicense, StringComparison.Ordinal);
        Assert.Contains("HIDMaestro Contributors", vm.HidMaestroLicense, StringComparison.Ordinal);
        Assert.Contains("usbip-win2", vm.ThirdPartyNotices, StringComparison.Ordinal);
        Assert.Contains("DsHidMini", vm.ThirdPartyNotices, StringComparison.Ordinal);
        Assert.Contains("BSD 3-Clause", vm.ThirdPartyNotices, StringComparison.Ordinal);
        Assert.True(vm.ThirdPartyNotices.Length > 500);
    }
}

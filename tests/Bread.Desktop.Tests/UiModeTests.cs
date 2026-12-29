namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Application.Tests;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

public sealed class UiModeTests
{
    private sealed class FakeStartupRegistration : IStartupRegistration
    {
        public bool IsEnabled() => false;

        public bool SetEnabled(bool enabled, out string? error)
        {
            error = null;
            return true;
        }
    }

    private static (MainViewModel Vm, SettingsService Service, BreadHost Host, HostFixture Fixture) Create(
        Action<string>? seedSettingsFile = null)
    {
        var fixture = new HostFixture();
        var host = fixture.CreateHost();
        var settingsPath = fixture.Temp.File(SettingsStore.FileName);
        seedSettingsFile?.Invoke(settingsPath);
        var service = new SettingsService(settingsPath);
        service.Load();
        var vm = new MainViewModel(
            host,
            new LogHub(capacity: 50),
            dispatch: action => action(),
            settingsService: service,
            startupRegistration: new FakeStartupRegistration());
        return (vm, service, host, fixture);
    }

    [Fact]
    public void FreshProfileStartsSimpleAndTogglesPersistWithLandingNavigation()
    {
        var (vm, service, host, fixture) = Create();
        using var _ = fixture;
        using var __ = host;
        using var vmScope = vm;
        var navigation = new List<string>();
        vm.NavigationRequested += (_, key) => navigation.Add(key);

        Assert.True(vm.IsSimpleMode);
        Assert.False(vm.IsExpertMode);
        Assert.True(vm.CurrentSettings.Input.StartCaptureOnStartup);

        vm.SetUiModeCommand.Execute("Expert");

        Assert.True(vm.IsExpertMode);
        Assert.Equal(AppSettings.UiModeExpert, service.Current.General.UiMode);
        Assert.Equal(new[] { "Controllers" }, navigation);
        Assert.False(vm.IsStatusError);
        Assert.Contains("Expert mode", vm.StatusMessage);

        // Persisted: a fresh service reading the same file sees Expert.
        var reloaded = new SettingsService(service.FilePath);
        Assert.Equal(AppSettings.UiModeExpert, reloaded.Load().General.UiMode);

        vm.SetUiModeCommand.Execute("Simple");

        Assert.True(vm.IsSimpleMode);
        Assert.Equal(new[] { "Controllers", "Home" }, navigation);
        Assert.Contains("Simple mode", vm.StatusMessage);
        Assert.Equal(AppSettings.UiModeSimple, new SettingsService(service.FilePath).Load().General.UiMode);

        // Re-selecting the active mode is a no-op and does not navigate.
        vm.SetUiModeCommand.Execute("Simple");
        Assert.Equal(2, navigation.Count);
    }

    [Fact]
    public void ExistingProfileWithoutUiModeStartsExpertAndCanSwitchToSimple()
    {
        var (vm, service, host, fixture) = Create(path =>
            File.WriteAllText(path, "{ \"schemaVersion\": 1, \"general\": { \"theme\": \"Dark\" } }"));
        using var _ = fixture;
        using var __ = host;
        using var vmScope = vm;
        var navigation = new List<string>();
        vm.NavigationRequested += (_, key) => navigation.Add(key);

        Assert.True(vm.IsExpertMode);
        Assert.False(vm.IsSimpleMode);
        Assert.Equal("Dark", service.Current.General.Theme);

        vm.SetUiModeCommand.Execute("Simple");

        Assert.True(vm.IsSimpleMode);
        Assert.Equal(new[] { "Home" }, navigation);
        Assert.Equal("Dark", service.Current.General.Theme);
        Assert.Equal(AppSettings.UiModeSimple, new SettingsService(service.FilePath).Load().General.UiMode);
    }

    [Fact]
    public void SettingsPageSaveKeepsShellOwnedUiMode()
    {
        var (vm, service, host, fixture) = Create();
        using var _ = fixture;
        using var __ = host;
        using var vmScope = vm;

        vm.SetUiModeCommand.Execute("Expert");
        Assert.True(vm.IsExpertMode);

        // SettingsViewModel was built when the profile was Simple; saving another field must
        // not silently revert the shell to Simple.
        vm.Settings.StartMinimized = true;
        vm.Settings.Save();

        Assert.False(vm.Settings.IsStatusError);
        Assert.Equal(AppSettings.UiModeExpert, service.Current.General.UiMode);
        Assert.True(vm.IsExpertMode);
        Assert.Equal(AppSettings.UiModeExpert, new SettingsService(service.FilePath).Load().General.UiMode);
    }

    [Fact]
    public void SetUiModeReportsSaveFailureAndKeepsCurrentMode()
    {
        var (vm, service, host, fixture) = Create();
        using var _ = fixture;
        using var __ = host;
        using var vmScope = vm;

        // A directory at the settings path makes the atomic write fail deterministically.
        Directory.CreateDirectory(service.FilePath);
        try
        {
            var navigation = new List<string>();
            vm.NavigationRequested += (_, key) => navigation.Add(key);

            var result = vm.SetUiMode("Expert");

            Assert.False(result);
            Assert.True(vm.IsSimpleMode);
            Assert.Empty(navigation);
            Assert.True(vm.IsStatusError);
            Assert.Contains("could not be saved", vm.StatusMessage);
        }
        finally
        {
            Directory.Delete(service.FilePath, recursive: true);
        }
    }

    [Fact]
    public void NavigateCommandRaisesRequestedKey()
    {
        var (vm, _, host, fixture) = Create();
        using var _ = fixture;
        using var __ = host;
        using var vmScope = vm;
        var navigation = new List<string>();
        vm.NavigationRequested += (_, key) => navigation.Add(key);

        vm.NavigateCommand.Execute("Devices");
        vm.NavigateCommand.Execute("ControllerTesting");
        vm.NavigateCommand.Execute(" ");

        Assert.Equal(new[] { "Devices", "ControllerTesting" }, navigation);
    }
}

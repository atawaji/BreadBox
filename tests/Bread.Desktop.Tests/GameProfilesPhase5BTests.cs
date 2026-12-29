namespace Bread.Desktop.Tests;

using Bread.Application.Tests;
using Bread.Core.Profiles;
using Bread.Desktop.ViewModels;

public class GameProfilesPhase5BTests
{
    [Fact]
    public void ExtendedFields_UpdateModelSummariesAndDiagnostics()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var profile = vm.SelectedProfile!;

        profile.Name = "Shooter";
        profile.Priority = 7;
        profile.SlotsText = "1, 2;1";
        profile.ExecutablesText = @"C:\Games\Shooter\shooter.exe" + "\r\n" + @"c:\games\shooter\shooter.exe";
        profile.LaunchersText = "steam\nyoutube";

        Assert.Equal(7, profile.Model.Priority);
        Assert.Equal("Priority 7", profile.PrioritySummary);
        Assert.Equal(new[] { 1u, 2u }, profile.Model.SlotNumbers);
        Assert.Equal("Slots: 1, 2", profile.SlotsSummary);
        Assert.Equal(new[] { @"C:\Games\Shooter\shooter.exe" }, profile.Model.Executables);
        Assert.Equal(new[] { "steam", "youtube" }, profile.Model.Launchers);
        Assert.True(vm.HasValidationWarnings);
        Assert.False(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationWarnings, warning => warning.Contains("no preset assigned", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("0 error(s)", vm.ValidationSummary, StringComparison.Ordinal);

        profile.ProcessesText = "shooter.exe";
        profile.SelectedPresetName = "default";
        Assert.DoesNotContain(vm.ValidationWarnings, warning => warning.Contains("no preset assigned", StringComparison.OrdinalIgnoreCase));

        profile.SlotsText = string.Empty;
        Assert.Empty(profile.Model.SlotNumbers);
        Assert.Equal("All slots", profile.SlotsSummary);
    }

    [Fact]
    public void SaveProfiles_BlocksOnValidationErrorsAndAllowsWarnings()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var first = vm.SelectedProfile!;
        first.Name = " ";
        first.ProcessesText = "game";

        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("name is required", StringComparison.OrdinalIgnoreCase));

        vm.SaveProfilesCommand.Execute(null);
        Assert.True(status.Last.IsError);
        Assert.Contains("Saving game profiles failed", status.Last.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(vm.ProfilesFilePath));

        first.Name = "Game";
        vm.AddProfileCommand.Execute(null);
        var second = vm.SelectedProfile!;
        second.Name = "game";
        second.ProcessesText = "game-2";

        Assert.True(vm.HasValidationErrors);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("duplicate profile name", StringComparison.OrdinalIgnoreCase));

        second.Name = "Game Two";
        Assert.False(vm.HasValidationErrors);
        Assert.True(vm.HasValidationWarnings);

        vm.SaveProfilesCommand.Execute(null);
        Assert.False(status.Last.IsError);
        Assert.Equal($"Game profiles saved to {vm.ProfilesFilePath}.", status.Last.Message);
        Assert.True(File.Exists(vm.ProfilesFilePath));
    }

    [Fact]
    public void SaveAndReload_PersistsExtendedFields()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var profile = vm.SelectedProfile!;
        profile.Name = "Extended";
        profile.Priority = 4;
        profile.SlotsText = "2";
        profile.ProcessesText = "extended";
        profile.ExecutablesText = "extended.exe";
        profile.LaunchersText = "launcher";
        profile.SelectedPresetName = "default";

        vm.SaveProfilesCommand.Execute(null);
        Assert.False(status.Last.IsError);

        host.GameProfiles.Profiles.Clear();
        vm.RefreshFromHost();
        vm.ReloadProfilesCommand.Execute(null);

        var reloaded = Assert.Single(vm.Profiles);
        Assert.Equal("Extended", reloaded.Name);
        Assert.Equal(4, reloaded.Model.Priority);
        Assert.Equal(new[] { 2u }, reloaded.Model.SlotNumbers);
        Assert.Equal(new[] { "extended" }, reloaded.Model.Processes);
        Assert.Equal(new[] { "extended.exe" }, reloaded.Model.Executables);
        Assert.Equal(new[] { "launcher" }, reloaded.Model.Launchers);
        Assert.Equal("default", reloaded.Model.PresetName);
    }
}

namespace Bread.Desktop.Tests;

using System.Text;
using Bread.Application;
using Bread.Application.Tests;
using Bread.Desktop.ViewModels;

public class GameProfilesViewModelTests
{
    [Fact]
    public void Constructor_StartsEmptyAndBuildsPresetOptions()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        host.PresetManager.AddPreset(ViewModelTestHelpers.CreatePreset("alt"));
        var status = new StatusRecorder();

        var vm = new GameProfilesViewModel(host, status.Report);

        Assert.Empty(vm.Profiles);
        Assert.Null(vm.SelectedProfile);
        Assert.False(vm.HasSelectedProfile);
        Assert.Equal("None", vm.ActiveProfileText);
        Assert.False(vm.HasActiveProfile);
        Assert.False(vm.HasProfileError);
        Assert.Equal(string.Empty, vm.ProfileErrorText);
        Assert.Equal(host.Options.GameProfilesFilePath, vm.ProfilesFilePath);
        Assert.Equal(
            new[] { GameProfilesViewModel.NoPresetOption, "default", "alt" },
            vm.PresetNameOptions.ToArray());
        Assert.False(vm.RemoveProfileCommand.CanExecute(null));
        Assert.False(vm.ApplyProfileCommand.CanExecute(null));
        Assert.False(vm.DeactivateProfileCommand.CanExecute(null));
        Assert.True(vm.AddProfileCommand.CanExecute(null));
        Assert.True(vm.ReloadProfilesCommand.CanExecute(null));
        Assert.True(vm.SaveProfilesCommand.CanExecute(null));
        Assert.Empty(status.Entries);
    }

    [Fact]
    public void AddProfile_CreatesUniqueNamesAndSelectsNewProfile()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);

        vm.AddProfileCommand.Execute(null);

        var first = Assert.Single(vm.Profiles);
        Assert.Same(first, vm.SelectedProfile);
        Assert.True(vm.HasSelectedProfile);
        Assert.Equal("New profile", first.Name);
        Assert.Equal("New profile", first.DisplayName);
        Assert.True(first.Enabled);
        Assert.Equal("Uses the current slot preset", first.PresetSummary);
        Assert.Equal(GameProfilesViewModel.NoPresetOption, first.SelectedPresetName);
        Assert.Equal("No processes configured", first.ProcessesSummary);
        Assert.Empty(first.Model.Processes);
        Assert.False(first.IsActive);
        Assert.Equal("Profile 'New profile' added. Configure its processes and save the profiles file.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.True(vm.RemoveProfileCommand.CanExecute(null));
        Assert.True(vm.ApplyProfileCommand.CanExecute(null));
        Assert.False(vm.DeactivateProfileCommand.CanExecute(null));

        vm.AddProfileCommand.Execute(null);

        Assert.Equal(2, vm.Profiles.Count);
        Assert.Equal("New profile 2", vm.SelectedProfile?.Name);
        Assert.Same(host.GameProfiles.Profiles[1], vm.SelectedProfile?.Model);
    }

    [Fact]
    public void ProfileEdits_UpdateModelAndSummaries()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var profile = vm.SelectedProfile!;
        var properties = ViewModelTestHelpers.RecordPropertyChanged(profile);

        profile.Name = " Shooter ";

        Assert.Equal(" Shooter ", profile.Model.Name);
        Assert.Equal("Shooter", profile.DisplayName);
        Assert.Contains(nameof(GameProfileViewModel.DisplayName), properties);

        properties.Clear();
        profile.ProcessesText = "shooter.exe\r\nSHOOTER, launcher;";

        Assert.Equal(new[] { "shooter.exe", "launcher" }, profile.Model.Processes);
        Assert.Equal("shooter.exe, launcher", profile.ProcessesSummary);
        Assert.Contains(nameof(GameProfileViewModel.ProcessesSummary), properties);

        properties.Clear();
        profile.SelectedPresetName = " alt ";

        Assert.Equal("alt", profile.Model.PresetName);
        Assert.Equal("alt", profile.SelectedPresetName);
        Assert.Equal("Preset: alt", profile.PresetSummary);
        Assert.Contains(nameof(GameProfileViewModel.SelectedPresetName), properties);
        Assert.Contains(nameof(GameProfileViewModel.PresetSummary), properties);

        profile.SelectedPresetName = null!;
        Assert.Equal("alt", profile.SelectedPresetName);

        properties.Clear();
        profile.PresetFile = " custom.json ";

        Assert.Equal("custom.json", profile.Model.PresetFile);
        Assert.Equal("custom.json", profile.PresetFile);
        Assert.Equal("Preset file: custom.json", profile.PresetSummary);
        Assert.Contains(nameof(GameProfileViewModel.PresetFile), properties);
        Assert.Contains(nameof(GameProfileViewModel.PresetSummary), properties);

        profile.PresetFile = "   ";

        Assert.Null(profile.Model.PresetFile);
        Assert.Equal("Preset: alt", profile.PresetSummary);

        profile.SelectedPresetName = GameProfilesViewModel.NoPresetOption;

        Assert.Null(profile.Model.PresetName);
        Assert.Equal(GameProfilesViewModel.NoPresetOption, profile.SelectedPresetName);
        Assert.Equal("Uses the current slot preset", profile.PresetSummary);

        properties.Clear();
        profile.Enabled = false;

        Assert.False(profile.Model.Enabled);
        Assert.Contains(nameof(GameProfileViewModel.Enabled), properties);
        Assert.Contains(nameof(GameProfileViewModel.PresetSummary), properties);

        properties.Clear();
        profile.RefreshSummary();
        Assert.Contains(nameof(GameProfileViewModel.DisplayName), properties);
        Assert.Contains(nameof(GameProfileViewModel.ProcessesSummary), properties);
        Assert.Contains(nameof(GameProfileViewModel.PresetSummary), properties);

        properties.Clear();
        profile.RefreshActiveState();
        Assert.Contains(nameof(GameProfileViewModel.IsActive), properties);

        properties.Clear();
        profile.RefreshPresetOptions();
        Assert.Contains(nameof(GameProfileViewModel.SelectedPresetName), properties);
        Assert.Contains(nameof(GameProfileViewModel.PresetSummary), properties);
    }

    [Fact]
    public void ApplyProfile_AppliesPresetTracksActiveStateAndDeactivateRestoresBase()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        host.PresetManager.AddPreset(ViewModelTestHelpers.CreatePreset("alt", Bread.Core.Domain.InputKey.J, Bread.Core.Domain.XboxButton.X));
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var profile = vm.SelectedProfile!;
        profile.Name = "Shooter";
        profile.ProcessesText = "shooter.exe";
        profile.SelectedPresetName = "alt";

        vm.ApplyProfileCommand.Execute(null);

        Assert.Same(profile.Model, host.ActiveGameProfile);
        Assert.Equal("Shooter", vm.ActiveProfileText);
        Assert.True(vm.HasActiveProfile);
        Assert.True(profile.IsActive);
        Assert.Equal("This profile is currently active.", vm.SelectedProfileActiveHint);
        Assert.Equal("Profile 'Shooter' applied.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.False(vm.HasProfileError);
        Assert.Equal(string.Empty, vm.ProfileErrorText);
        Assert.Equal("alt", host.EmulationManager.Slots[0].Preset.Name);
        Assert.True(vm.DeactivateProfileCommand.CanExecute(null));

        vm.DeactivateProfileCommand.Execute(null);

        Assert.Null(host.ActiveGameProfile);
        Assert.Equal("None", vm.ActiveProfileText);
        Assert.False(vm.HasActiveProfile);
        Assert.False(profile.IsActive);
        Assert.Equal(string.Empty, vm.SelectedProfileActiveHint);
        Assert.Equal("Active game profile cleared; slots use their own presets.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.False(vm.DeactivateProfileCommand.CanExecute(null));
        Assert.Equal("default", host.EmulationManager.Slots[0].Preset.Name);
    }

    [Fact]
    public void ApplyProfile_WithMissingPreset_ReportsErrorAndKeepsPreviousProfile()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var valid = vm.SelectedProfile!;
        valid.Name = "Valid";
        valid.SelectedPresetName = "default";
        vm.ApplyProfileCommand.Execute(null);
        vm.AddProfileCommand.Execute(null);
        var broken = vm.SelectedProfile!;
        broken.Name = "Broken";
        broken.SelectedPresetName = "missing-preset";

        vm.ApplyProfileCommand.Execute(null);

        Assert.Same(valid.Model, host.ActiveGameProfile);
        Assert.True(valid.IsActive);
        Assert.False(broken.IsActive);
        Assert.Equal("Valid", vm.ActiveProfileText);
        Assert.NotNull(host.LastProfileError);
        Assert.Contains("missing-preset", host.LastProfileError);
        Assert.Equal(host.LastProfileError, status.Last.Message);
        Assert.True(status.Last.IsError);
        Assert.True(vm.HasProfileError);
        Assert.Equal(host.LastProfileError, vm.ProfileErrorText);
        Assert.Equal("default", host.EmulationManager.Slots[0].Preset.Name);
    }

    [Fact]
    public void PresetOptions_IncludeCustomPresetsAndUnlistedProfilePresetNames()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        Assert.Equal(GameProfilesViewModel.NoPresetOption, vm.PresetNameOptions[0]);
        vm.AddProfileCommand.Execute(null);
        var profile = vm.SelectedProfile!;

        profile.SelectedPresetName = "external-only";
        vm.RefreshPresetOptions();

        Assert.Contains("external-only", vm.PresetNameOptions);
        Assert.Equal(GameProfilesViewModel.NoPresetOption, vm.PresetNameOptions[0]);

        profile.SelectedPresetName = "default";
        Assert.Equal("Preset: default", profile.PresetSummary);
        host.PresetManager.AddPreset(ViewModelTestHelpers.CreatePreset("alt"));
        vm.RefreshPresetOptions();

        Assert.Contains("alt", vm.PresetNameOptions);

        profile.SelectedPresetName = GameProfilesViewModel.NoPresetOption;
        vm.RefreshPresetOptions();

        Assert.DoesNotContain("external-only", vm.PresetNameOptions);
        Assert.Contains("alt", vm.PresetNameOptions);
    }

    [Fact]
    public void RemoveProfile_RemovesModelClearsActiveProfileAndDisablesCommands()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        vm.ApplyProfileCommand.Execute(null);
        Assert.NotNull(host.ActiveGameProfile);

        vm.RemoveProfileCommand.Execute(null);

        Assert.Empty(vm.Profiles);
        Assert.Null(vm.SelectedProfile);
        Assert.False(vm.HasSelectedProfile);
        Assert.Empty(host.GameProfiles.Profiles);
        Assert.Null(host.ActiveGameProfile);
        Assert.Equal("None", vm.ActiveProfileText);
        Assert.False(vm.HasActiveProfile);
        Assert.Equal("Profile 'New profile' removed. Save the profiles file to persist the change.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.False(vm.RemoveProfileCommand.CanExecute(null));
        Assert.False(vm.ApplyProfileCommand.CanExecute(null));
        Assert.False(vm.DeactivateProfileCommand.CanExecute(null));
    }

    [Fact]
    public void SaveAndReloadProfiles_RoundTripsThroughYamlAndReportsParseErrors()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = new GameProfilesViewModel(host, status.Report);
        vm.AddProfileCommand.Execute(null);
        var profile = vm.SelectedProfile!;
        profile.Name = "Game One";
        profile.ProcessesText = "game-one.exe\ngame-one";
        profile.SelectedPresetName = "default";

        vm.SaveProfilesCommand.Execute(null);

        Assert.True(File.Exists(vm.ProfilesFilePath));
        Assert.Equal($"Game profiles saved to {vm.ProfilesFilePath}.", status.Last.Message);
        Assert.False(status.Last.IsError);
        var yaml = File.ReadAllText(vm.ProfilesFilePath);
        Assert.Contains("Game One", yaml);
        Assert.Contains("game-one.exe", yaml);

        host.GameProfiles.Profiles.Clear();
        vm.RefreshFromHost();
        Assert.Empty(vm.Profiles);

        vm.ReloadProfilesCommand.Execute(null);

        var reloaded = Assert.Single(vm.Profiles);
        Assert.Equal("Game One", reloaded.Name);
        Assert.Equal(new[] { "game-one.exe" }, reloaded.Model.Processes);
        Assert.Equal("default", reloaded.Model.PresetName);
        Assert.Same(reloaded, vm.SelectedProfile);
        Assert.False(vm.HasProfileError);
        Assert.Equal($"Game profiles reloaded from {vm.ProfilesFilePath}.", status.Last.Message);
        Assert.False(status.Last.IsError);

        File.WriteAllText(vm.ProfilesFilePath, "not: [valid yaml", Encoding.UTF8);

        vm.ReloadProfilesCommand.Execute(null);

        Assert.True(status.Last.IsError);
        Assert.StartsWith("Reloading profiles failed: ", status.Last.Message);
        Assert.Contains("could not be read", status.Last.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(host.LastProfileError);
        Assert.True(vm.HasProfileError);
        Assert.Equal(host.LastProfileError, vm.ProfileErrorText);
        var kept = Assert.Single(vm.Profiles);
        Assert.Equal("Game One", kept.Name);
        Assert.Same(kept, vm.SelectedProfile);
    }
}

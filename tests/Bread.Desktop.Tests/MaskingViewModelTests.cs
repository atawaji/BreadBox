namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Masking;
using Bread.Desktop.ViewModels;

public class MaskingViewModelTests
{
    private sealed class StubMaskingService : IHidMaskingService
    {
        private readonly List<HidMaskingRule> _rules = new();

        public event EventHandler? RulesChanged;

        public bool IsAvailable { get; set; } = true;

        public string? ProxyPath { get; set; } = @"C:\fake\hidshim.exe";

        public IReadOnlyList<HidMaskingRule> Rules => _rules;

        public int ApplyCount { get; private set; }

        public int ClearCount { get; private set; }

        public bool ThrowOnApply { get; set; }

        public bool ThrowOnClear { get; set; }

        public HidMaskingResult ApplyResult { get; set; } = new(true, @"C:\fake\rules.json", new[] { 7 }, "applied");

        public void SetRules(IEnumerable<HidMaskingRule> rules)
        {
            _rules.Clear();
            _rules.AddRange(rules.Select(rule => rule.Normalize()));
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        public HidMaskingResult Apply()
        {
            ApplyCount++;
            if (ThrowOnApply)
            {
                throw new InvalidOperationException("proxy crashed");
            }

            return ApplyResult;
        }

        public IReadOnlyList<int> FindTargetProcessIds() => Array.Empty<int>();

        public void Clear()
        {
            ClearCount++;
            if (ThrowOnClear)
            {
                throw new InvalidOperationException("clear failed");
            }

            _rules.Clear();
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
        }
    }

    private static MaskingViewModel CreateViewModel(
        BreadHost host,
        StatusRecorder status) => new(host, status.Report);

    private static BreadHost CreateHostWithMasking(
        HostFixture fixture,
        StubMaskingService masking) =>
        new(
            fixture.Options,
            fixture.Monitor,
            fixture.Bus,
            fixture.CreateGamepad,
            masking,
            fixture.Processes,
            fixture.Time);

    [Fact]
    public void Constructor_WithAvailableService_LoadsRulesAndAvailability()
    {
        using var fixture = new HostFixture();
        fixture.Masking.SetRules(new[]
        {
            new HidMaskingRule("Game.exe", @"HID\VID_1", HideKeyboards: true, HideMice: false)
        });
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();

        var vm = CreateViewModel(host, status);

        Assert.True(vm.HasService);
        Assert.True(vm.IsAvailable);
        Assert.True(vm.CanApplyRules);
        Assert.Equal(@"C:\fake\hidshim.exe", vm.ProxyPath);
        Assert.Equal(@"C:\fake\hidshim.exe", vm.ProxyPathText);
        var rule = Assert.Single(vm.Rules);
        Assert.Equal("Game", rule.ProcessName);
        Assert.Equal(@"HID\VID_1", rule.DeviceInstanceId);
        Assert.True(rule.HasDeviceFilter);
        Assert.True(rule.HideKeyboards);
        Assert.False(rule.HideMice);
        Assert.True(vm.HasRules);
        Assert.Equal("1 masking rule.", vm.RulesSummary);
        Assert.Equal(
            "A hidshim-compatible CLI helper is ready. Physical devices in the rules below are hidden from the listed processes only; Raw Input capture keeps working.",
            vm.AvailabilityText);
        Assert.True(vm.AddRuleCommand.CanExecute(null));
        Assert.True(vm.ApplyRulesCommand.CanExecute(null));
        Assert.True(vm.ClearRulesCommand.CanExecute(null));
        Assert.Empty(status.Entries);
    }

    [Fact]
    public void Constructor_WithoutMaskingService_DisablesEverything()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost(includeMasking: false);
        var status = new StatusRecorder();

        var vm = CreateViewModel(host, status);

        Assert.Null(host.Masking);
        Assert.False(vm.HasService);
        Assert.False(vm.IsAvailable);
        Assert.Null(vm.ProxyPath);
        Assert.Equal("Not found", vm.ProxyPathText);
        Assert.False(vm.CanApplyRules);
        Assert.False(vm.HasRules);
        Assert.Equal("No masking rules defined.", vm.RulesSummary);
        Assert.Equal("HID masking is disabled in this configuration.", vm.AvailabilityText);
        Assert.False(vm.AddRuleCommand.CanExecute(null));
        Assert.False(vm.ApplyRulesCommand.CanExecute(null));
        Assert.False(vm.ClearRulesCommand.CanExecute(null));

        vm.RefreshFromHost();
        vm.RefreshStatus();
        vm.AddRuleCommand.Execute(null);
        vm.ApplyRulesCommand.Execute(null);
        vm.ClearRulesCommand.Execute(null);

        Assert.Empty(vm.Rules);
        Assert.Empty(status.Entries);
    }

    [Fact]
    public void UnavailableProxy_AllowsEditingButNotApplyingAndRefreshesWhenAvailable()
    {
        using var fixture = new HostFixture();
        fixture.Masking.IsAvailable = false;
        fixture.Masking.ProxyPath = null;
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();

        var vm = CreateViewModel(host, status);

        Assert.True(vm.HasService);
        Assert.False(vm.IsAvailable);
        Assert.False(vm.CanApplyRules);
        Assert.Null(vm.ProxyPath);
        Assert.Equal("Not found", vm.ProxyPathText);
        Assert.StartsWith("No hidshim-compatible CLI helper was found.", vm.AvailabilityText);
        Assert.True(vm.AddRuleCommand.CanExecute(null));
        Assert.False(vm.ApplyRulesCommand.CanExecute(null));
        Assert.False(vm.ClearRulesCommand.CanExecute(null));

        vm.AddRuleCommand.Execute(null);

        Assert.Single(vm.Rules);
        Assert.True(vm.HasRules);
        Assert.False(vm.ApplyRulesCommand.CanExecute(null));
        Assert.True(vm.ClearRulesCommand.CanExecute(null));

        vm.RemoveRuleCommand.Execute(vm.Rules[0]);

        Assert.Empty(vm.Rules);
        Assert.False(vm.HasRules);
        Assert.Equal("No masking rules defined.", vm.RulesSummary);

        vm.AddRuleCommand.Execute(null);
        vm.Rules[0].ProcessName = "dirty-edit";
        fixture.Masking.IsAvailable = true;
        fixture.Masking.ProxyPath = @"C:\tools\hidshim.exe";
        var properties = ViewModelTestHelpers.RecordPropertyChanged(vm);

        vm.RefreshStatus();

        Assert.True(vm.IsAvailable);
        Assert.True(vm.CanApplyRules);
        Assert.Equal(@"C:\tools\hidshim.exe", vm.ProxyPath);
        Assert.Equal(@"C:\tools\hidshim.exe", vm.ProxyPathText);
        Assert.StartsWith("A hidshim-compatible CLI helper is ready.", vm.AvailabilityText);
        Assert.Equal("dirty-edit", Assert.Single(vm.Rules).ProcessName);
        Assert.Contains(nameof(MaskingViewModel.IsAvailable), properties);
        Assert.Contains(nameof(MaskingViewModel.ProxyPath), properties);
        Assert.Contains(nameof(MaskingViewModel.ProxyPathText), properties);
        Assert.Contains(nameof(MaskingViewModel.CanApplyRules), properties);
        Assert.Contains(nameof(MaskingViewModel.AvailabilityText), properties);
        Assert.True(vm.ApplyRulesCommand.CanExecute(null));
    }

    [Fact]
    public void RuleForm_ValidatesAndNormalizesInputAndRaisesHasDeviceFilter()
    {
        Assert.Throws<ArgumentNullException>(() => new MaskingRuleViewModel(null!));
        var rule = new MaskingRuleViewModel(new HidMaskingRule(" game.exe ", "  HID\\VID_1  ", true, false));
        var properties = ViewModelTestHelpers.RecordPropertyChanged(rule);

        Assert.True(rule.HasDeviceFilter);
        var built = rule.TryBuild(out var error);

        Assert.NotNull(built);
        Assert.Null(error);
        Assert.Equal("game", built.ProcessName);
        Assert.Equal(@"HID\VID_1", built.DeviceInstanceId);
        Assert.True(built.HideKeyboards);
        Assert.False(built.HideMice);

        rule.ProcessName = "   ";
        Assert.Null(rule.TryBuild(out error));
        Assert.Equal("enter a target process name.", error);

        rule.ProcessName = "game";
        rule.HideKeyboards = false;
        rule.HideMice = false;
        Assert.Null(rule.TryBuild(out error));
        Assert.Equal("choose keyboards, mice or both.", error);

        rule.HideMice = true;
        rule.DeviceInstanceId = "   ";
        built = rule.TryBuild(out error);
        Assert.NotNull(built);
        Assert.Null(error);
        Assert.False(built.HideKeyboards);
        Assert.True(built.HideMice);
        Assert.Null(built.DeviceInstanceId);
        Assert.False(rule.HasDeviceFilter);
        Assert.Contains(nameof(MaskingRuleViewModel.HasDeviceFilter), properties);
        Assert.Contains(nameof(MaskingRuleViewModel.ProcessName), properties);
        Assert.Contains(nameof(MaskingRuleViewModel.HideKeyboards), properties);
        Assert.Contains(nameof(MaskingRuleViewModel.HideMice), properties);
        Assert.Contains(nameof(MaskingRuleViewModel.DeviceInstanceId), properties);

        rule.HideKeyboards = true;
        rule.DeviceInstanceId = " device ";
        Assert.True(rule.HasDeviceFilter);
        Assert.Equal("device", rule.TryBuild(out _)?.DeviceInstanceId);
    }

    [Fact]
    public void AddAndRemoveRules_UpdateSummaryCommandsAndStatus()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, status);

        Assert.Empty(vm.Rules);
        Assert.False(vm.HasRules);
        Assert.Equal("No masking rules defined.", vm.RulesSummary);
        Assert.False(vm.ClearRulesCommand.CanExecute(null));

        vm.AddRuleCommand.Execute(null);

        var rule = Assert.Single(vm.Rules);
        Assert.Equal("game", rule.ProcessName);
        Assert.Equal(string.Empty, rule.DeviceInstanceId);
        Assert.False(rule.HasDeviceFilter);
        Assert.True(rule.HideKeyboards);
        Assert.True(rule.HideMice);
        Assert.True(vm.HasRules);
        Assert.Equal("1 masking rule.", vm.RulesSummary);
        Assert.True(vm.ClearRulesCommand.CanExecute(null));
        Assert.Equal("Masking rule added. Enter the target process and apply the rules.", status.Last.Message);
        Assert.False(status.Last.IsError);

        vm.AddRuleCommand.Execute(null);

        Assert.Equal(2, vm.Rules.Count);
        Assert.Equal("2 masking rules.", vm.RulesSummary);

        vm.RemoveRuleCommand.Execute(vm.Rules[1]);

        Assert.Single(vm.Rules);
        Assert.Equal("1 masking rule.", vm.RulesSummary);
        Assert.Equal("Masking rule removed. Apply the rules to save and activate the change.", status.Last.Message);
        Assert.False(status.Last.IsError);

        vm.RemoveRuleCommand.Execute(vm.Rules[0]);

        Assert.Empty(vm.Rules);
        Assert.False(vm.HasRules);
        Assert.Equal("No masking rules defined.", vm.RulesSummary);
        Assert.False(vm.ClearRulesCommand.CanExecute(null));

        var count = status.Entries.Count;
        vm.RemoveRuleCommand.Execute(null);
        Assert.Equal(count, status.Entries.Count);
    }

    [Fact]
    public void ApplyRules_ValidatesNormalizesCallsServiceAndReports()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, status);
        vm.AddRuleCommand.Execute(null);
        var rule = vm.Rules[0];
        rule.ProcessName = "  C:\\Games\\Game.exe  ";
        rule.DeviceInstanceId = "  HID\\VID_123  ";
        rule.HideKeyboards = true;
        rule.HideMice = false;

        vm.ApplyRulesCommand.Execute(null);

        Assert.Equal(1, fixture.Masking.ApplyCount);
        var stored = Assert.Single(fixture.Masking.Rules);
        Assert.Equal("Game", stored.ProcessName);
        Assert.Equal(@"HID\VID_123", stored.DeviceInstanceId);
        Assert.True(stored.HideKeyboards);
        Assert.False(stored.HideMice);
        Assert.Equal("HID masking applied for 1 rule(s); 1 matching process(es) are running now.", status.Last.Message);
        Assert.False(status.Last.IsError);
        var refreshed = Assert.Single(vm.Rules);
        Assert.Equal("Game", refreshed.ProcessName);
        Assert.Equal(@"HID\VID_123", refreshed.DeviceInstanceId);
        Assert.True(refreshed.HideKeyboards);
        Assert.False(refreshed.HideMice);

        vm.AddRuleCommand.Execute(null);
        vm.Rules[1].ProcessName = "   ";

        vm.ApplyRulesCommand.Execute(null);

        Assert.Equal(1, fixture.Masking.ApplyCount);
        Assert.Equal("Masking rule #2: enter a target process name.", status.Last.Message);
        Assert.True(status.Last.IsError);
        Assert.Single(fixture.Masking.Rules);
        Assert.Equal(2, vm.Rules.Count);

        vm.Rules[1].ProcessName = "other";
        vm.Rules[1].HideKeyboards = false;
        vm.Rules[1].HideMice = false;

        vm.ApplyRulesCommand.Execute(null);

        Assert.Equal(1, fixture.Masking.ApplyCount);
        Assert.Equal("Masking rule #2: choose keyboards, mice or both.", status.Last.Message);
        Assert.True(status.Last.IsError);
        Assert.Single(fixture.Masking.Rules);

        vm.Rules[1].HideMice = true;

        vm.ApplyRulesCommand.Execute(null);

        Assert.Equal(2, fixture.Masking.ApplyCount);
        Assert.Equal(2, fixture.Masking.Rules.Count);
        Assert.Equal("HID masking applied for 2 rule(s); 1 matching process(es) are running now.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.Equal(2, vm.Rules.Count);
        Assert.Equal("other", vm.Rules[1].ProcessName);
    }

    [Fact]
    public void ApplyRules_WhenServiceReturnsFailure_ReportsMessageAndReloadsRules()
    {
        using var fixture = new HostFixture();
        var masking = new StubMaskingService
        {
            ApplyResult = new HidMaskingResult(false, null, Array.Empty<int>(), "hidshim rejected the configuration")
        };
        using var host = CreateHostWithMasking(fixture, masking);
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, status);
        vm.AddRuleCommand.Execute(null);
        vm.Rules[0].ProcessName = "Game";

        vm.ApplyRulesCommand.Execute(null);

        Assert.Equal(1, masking.ApplyCount);
        var stored = Assert.Single(masking.Rules);
        Assert.Equal("Game", stored.ProcessName);
        Assert.Equal("hidshim rejected the configuration", status.Last.Message);
        Assert.True(status.Last.IsError);
        var refreshed = Assert.Single(vm.Rules);
        Assert.Equal("Game", refreshed.ProcessName);
    }

    [Fact]
    public void ApplyRules_WhenServiceThrows_ReportsErrorAndReloadsRules()
    {
        using var fixture = new HostFixture();
        var masking = new StubMaskingService { ThrowOnApply = true };
        using var host = CreateHostWithMasking(fixture, masking);
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, status);
        vm.AddRuleCommand.Execute(null);
        vm.Rules[0].ProcessName = "Game";

        vm.ApplyRulesCommand.Execute(null);

        Assert.Equal(1, masking.ApplyCount);
        Assert.Equal("Applying HID masking failed: proxy crashed", status.Last.Message);
        Assert.True(status.Last.IsError);
        var refreshed = Assert.Single(vm.Rules);
        Assert.Equal("Game", refreshed.ProcessName);
    }

    [Fact]
    public void ClearRules_ClearsServiceRulesAndReportsCount()
    {
        using var fixture = new HostFixture();
        fixture.Masking.SetRules(new[]
        {
            new HidMaskingRule("first"),
            new HidMaskingRule("second", HideKeyboards: true, HideMice: false)
        });
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, status);
        Assert.Equal(2, vm.Rules.Count);
        vm.Rules[0].ProcessName = "unsaved-edit";
        vm.RefreshFromHost();
        Assert.Equal("first", vm.Rules[0].ProcessName);
        var properties = ViewModelTestHelpers.RecordPropertyChanged(vm);

        vm.ClearRulesCommand.Execute(null);

        Assert.Empty(fixture.Masking.Rules);
        Assert.Empty(vm.Rules);
        Assert.False(vm.HasRules);
        Assert.Equal("No masking rules defined.", vm.RulesSummary);
        Assert.False(vm.ClearRulesCommand.CanExecute(null));
        Assert.Equal("Cleared 2 masking rule(s) and stopped hiding devices.", status.Last.Message);
        Assert.False(status.Last.IsError);
        Assert.Contains(nameof(MaskingViewModel.HasRules), properties);
        Assert.Contains(nameof(MaskingViewModel.RulesSummary), properties);

        var clearCount = fixture.Masking.ApplyCount;
        var statusCount = status.Entries.Count;
        vm.ClearRulesCommand.Execute(null);

        Assert.Equal(clearCount, fixture.Masking.ApplyCount);
        Assert.Equal(statusCount, status.Entries.Count);
    }

    [Fact]
    public void ClearRules_WhenServiceThrows_ReportsErrorAndKeepsRules()
    {
        using var fixture = new HostFixture();
        var masking = new StubMaskingService { ThrowOnClear = true };
        masking.SetRules(new[] { new HidMaskingRule("Game", HideKeyboards: true, HideMice: true) });
        using var host = CreateHostWithMasking(fixture, masking);
        var status = new StatusRecorder();
        var vm = CreateViewModel(host, status);

        vm.ClearRulesCommand.Execute(null);

        Assert.Equal(1, masking.ClearCount);
        Assert.Equal("Clearing HID masking rules failed: clear failed", status.Last.Message);
        Assert.True(status.Last.IsError);
        var rule = Assert.Single(vm.Rules);
        Assert.Equal("Game", rule.ProcessName);
    }
}

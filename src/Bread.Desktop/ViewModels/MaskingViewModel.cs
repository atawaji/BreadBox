namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Masking;
using Bread.Desktop.Commands;

/// <summary>
/// Editable form of one <see cref="HidMaskingRule"/>. Edits stay local until the user
/// applies them through the masking service.
/// </summary>
public sealed class MaskingRuleViewModel : ObservableObject
{
    private string _processName;
    private string _deviceInstanceId;
    private bool _hideKeyboards;
    private bool _hideMice;

    public MaskingRuleViewModel(HidMaskingRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _processName = rule.ProcessName;
        _deviceInstanceId = rule.DeviceInstanceId ?? string.Empty;
        _hideKeyboards = rule.HideKeyboards;
        _hideMice = rule.HideMice;
    }

    public string ProcessName
    {
        get => _processName;
        set => SetProperty(ref _processName, value ?? string.Empty);
    }

    public string DeviceInstanceId
    {
        get => _deviceInstanceId;
        set
        {
            if (SetProperty(ref _deviceInstanceId, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasDeviceFilter));
            }
        }
    }

    public bool HasDeviceFilter => !string.IsNullOrWhiteSpace(_deviceInstanceId);

    public bool HideKeyboards
    {
        get => _hideKeyboards;
        set => SetProperty(ref _hideKeyboards, value);
    }

    public bool HideMice
    {
        get => _hideMice;
        set => SetProperty(ref _hideMice, value);
    }

    /// <summary>Validates and normalizes the form; returns <see langword="null"/> when invalid.</summary>
    public HidMaskingRule? TryBuild(out string? error)
    {
        if (string.IsNullOrWhiteSpace(_processName))
        {
            error = "enter a target process name.";
            return null;
        }

        if (!_hideKeyboards && !_hideMice)
        {
            error = "choose keyboards, mice or both.";
            return null;
        }

        try
        {
            var rule = new HidMaskingRule(
                _processName.Trim(),
                string.IsNullOrWhiteSpace(_deviceInstanceId) ? null : _deviceInstanceId.Trim(),
                _hideKeyboards,
                _hideMice).Normalize();

            if (!rule.HideKeyboards && !rule.HideMice)
            {
                error = "choose keyboards, mice or both.";
                return null;
            }

            error = null;
            return rule;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return null;
        }
    }
}

/// <summary>
/// View model for the HID Masking tab. The hidshim-style proxy hides physical devices from
/// selected game processes only; the Raw Input capture path is never affected.
/// </summary>
public sealed class MaskingViewModel : ObservableObject
{
    private readonly BreadHost _host;
    private readonly IHidMaskingService? _masking;
    private readonly StatusReporter _setStatus;
    private bool _isAvailable;
    private string? _proxyPath;

    public MaskingViewModel(BreadHost host, StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _masking = host.Masking;
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

        AddRuleCommand = new RelayCommand(AddRule, () => HasService);
        RemoveRuleCommand = new RelayCommand<MaskingRuleViewModel>(RemoveRule);
        ApplyRulesCommand = new RelayCommand(ApplyRules, () => CanApplyRules);
        ClearRulesCommand = new RelayCommand(ClearRules, () => HasService && HasRules);
        RefreshFromHost();
    }

    public ObservableCollection<MaskingRuleViewModel> Rules { get; } = new();

    public RelayCommand AddRuleCommand { get; }

    public RelayCommand<MaskingRuleViewModel> RemoveRuleCommand { get; }

    public RelayCommand ApplyRulesCommand { get; }

    public RelayCommand ClearRulesCommand { get; }

    public bool HasService => _masking is not null;

    public bool IsAvailable => _isAvailable;

    public string? ProxyPath => _proxyPath;

    public bool HasRules => Rules.Count > 0;

    public bool CanApplyRules => HasService && IsAvailable;

    public string AvailabilityText
    {
        get
        {
            if (_masking is null)
            {
                return "HID masking is disabled in this configuration.";
            }

            if (!_isAvailable)
            {
                return "No hidshim-compatible CLI helper was found. Bread expects hidshim.exe implementing apply/clear --config (set HIDSHIM_PATH, place it beside Bread.exe or on PATH). The public mattruggio/hidshim proxy DLL is a different tool and is not compatible. Rules can still be edited and saved.";
            }

            return "A hidshim-compatible CLI helper is ready. Physical devices in the rules below are hidden from the listed processes only; Raw Input capture keeps working.";
        }
    }

    public string ProxyPathText => string.IsNullOrWhiteSpace(_proxyPath) ? "Not found" : _proxyPath!;

    public string RulesSummary => Rules.Count switch
    {
        0 => "No masking rules defined.",
        1 => "1 masking rule.",
        _ => $"{Rules.Count} masking rules."
    };

    /// <summary>Refreshes availability information without discarding unsaved rule edits.</summary>
    public void RefreshStatus()
    {
        var available = _masking?.IsAvailable ?? false;
        var proxyPath = _masking?.ProxyPath;
        if (available != _isAvailable || !string.Equals(proxyPath, _proxyPath, StringComparison.Ordinal))
        {
            _isAvailable = available;
            _proxyPath = proxyPath;
            OnPropertyChanged(nameof(IsAvailable));
            OnPropertyChanged(nameof(ProxyPath));
            OnPropertyChanged(nameof(ProxyPathText));
            OnPropertyChanged(nameof(CanApplyRules));
            OnPropertyChanged(nameof(AvailabilityText));
            RaiseCommandStates();
        }
    }

    /// <summary>Reloads the editable rules from the masking service.</summary>
    public void RefreshFromHost()
    {
        Rules.Clear();
        if (_masking is not null)
        {
            foreach (var rule in _masking.Rules)
            {
                Rules.Add(new MaskingRuleViewModel(rule));
            }
        }

        RefreshStatus();
        OnPropertyChanged(nameof(HasRules));
        OnPropertyChanged(nameof(RulesSummary));
        RaiseCommandStates();
    }

    private void AddRule()
    {
        if (!HasService)
        {
            return;
        }

        Rules.Add(new MaskingRuleViewModel(new HidMaskingRule("game", HideKeyboards: true, HideMice: true)));
        NotifyRuleCountChanged();
        _setStatus("Masking rule added. Enter the target process and apply the rules.");
    }

    private void RemoveRule(MaskingRuleViewModel? rule)
    {
        if (rule is null)
        {
            return;
        }

        if (Rules.Remove(rule))
        {
            NotifyRuleCountChanged();
            _setStatus("Masking rule removed. Apply the rules to save and activate the change.");
        }
    }

    private void ApplyRules()
    {
        if (_masking is null)
        {
            _setStatus("HID masking is not available in this configuration.", true);
            return;
        }

        var rules = new List<HidMaskingRule>(Rules.Count);
        for (var index = 0; index < Rules.Count; index++)
        {
            var built = Rules[index].TryBuild(out var error);
            if (built is null)
            {
                _setStatus($"Masking rule #{index + 1}: {error}", true);
                return;
            }

            rules.Add(built);
        }

        try
        {
            _masking.SetRules(rules);
            var result = _masking.Apply();
            RefreshFromHost();
            if (result.Applied)
            {
                var targets = result.TargetProcessIds.Count;
                _setStatus(
                    $"HID masking applied for {Rules.Count} rule(s); {targets} matching process(es) are running now.");
            }
            else
            {
                _setStatus(result.Message ?? "HID masking rules were not applied.", true);
            }
        }
        catch (Exception exception)
        {
            RefreshFromHost();
            _setStatus($"Applying HID masking failed: {exception.Message}", true);
        }
    }

    private void ClearRules()
    {
        if (_masking is null)
        {
            return;
        }

        try
        {
            var count = Rules.Count;
            _masking.Clear();
            RefreshFromHost();
            _setStatus(count == 0 ? "Masking rules cleared." : $"Cleared {count} masking rule(s) and stopped hiding devices.");
        }
        catch (Exception exception)
        {
            RefreshStatus();
            _setStatus($"Clearing HID masking rules failed: {exception.Message}", true);
        }
    }

    private void NotifyRuleCountChanged()
    {
        OnPropertyChanged(nameof(HasRules));
        OnPropertyChanged(nameof(RulesSummary));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        AddRuleCommand.RaiseCanExecuteChanged();
        ApplyRulesCommand.RaiseCanExecuteChanged();
        ClearRulesCommand.RaiseCanExecuteChanged();
    }
}

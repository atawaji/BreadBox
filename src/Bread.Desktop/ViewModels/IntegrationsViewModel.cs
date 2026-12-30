namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using Bread.Application;
using Bread.Application.Integrations;
using Bread.Application.Settings;
using Bread.Core.Common;
using Bread.Core.Settings;
using Bread.Desktop.Commands;

/// <summary>One approval request waiting for the user on the Integrations page.</summary>
public sealed class IntegrationPendingItemViewModel
{
    public IntegrationPendingItemViewModel(IntegrationPendingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequestId = request.RequestId;
        ClientId = request.ClientId;
        ClientName = request.ClientName;
        RequestedCapabilitiesText = JoinCapabilities(request.RequestedCapabilities);
        AlreadyGrantedText = request.AlreadyGranted.Count == 0
            ? "No capabilities granted yet."
            : "Already granted: " + JoinCapabilities(request.AlreadyGranted);
        RequestedAtText = "Requested " + request.RequestedAtUtc.ToLocalTime()
            .ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public string RequestId { get; }

    public string ClientId { get; }

    public string ClientName { get; }

    public string ClientLabel => $"{ClientName} ({ClientId})";

    public string RequestedCapabilitiesText { get; }

    public string AlreadyGrantedText { get; }

    public string RequestedAtText { get; }

    private static string JoinCapabilities(IReadOnlyList<string> capabilities) =>
        capabilities.Count == 0 ? "None" : string.Join(", ", capabilities);
}

/// <summary>
/// One persisted client grant shown on the Integrations page. The bridge touches
/// <c>LastSeenUtc</c> on every accepted client frame, so the item is updated in place by
/// <see cref="UpdateFrom"/> rather than rebuilt; the collection row (and its Revoke button
/// focus/capture) stays stable while only the changed text properties raise PropertyChanged.
/// </summary>
public sealed class IntegrationGrantItemViewModel : ObservableObject
{
    private string _clientName;
    private string _capabilitiesText;
    private DateTimeOffset _approvedAtUtc;
    private DateTimeOffset _lastSeenUtc;
    private string _approvedAtText;
    private string _lastSeenText;

    public IntegrationGrantItemViewModel(IntegrationGrantView grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        ClientId = grant.ClientId;
        _clientName = grant.ClientName;
        _capabilitiesText = FormatCapabilities(grant.Capabilities);
        _approvedAtUtc = grant.ApprovedAtUtc;
        _lastSeenUtc = grant.LastSeenUtc;
        _approvedAtText = FormatApproved(grant.ApprovedAtUtc);
        // Seconds precision: LastSeen is touched on every accepted frame and the item is
        // updated in place whenever the formatted value changes.
        _lastSeenText = FormatLastSeen(grant.LastSeenUtc);
    }

    public string ClientId { get; }

    public string ClientName => _clientName;

    public DateTimeOffset ApprovedAtUtc => _approvedAtUtc;

    public DateTimeOffset LastSeenUtc => _lastSeenUtc;

    public string ClientLabel => $"{ClientName} ({ClientId})";

    public string CapabilitiesText => _capabilitiesText;

    public string ApprovedAtText => _approvedAtText;

    public string LastSeenText => _lastSeenText;

    /// <summary>
    /// Refreshes every displayed field from the latest bridge view of the same client,
    /// raising <c>PropertyChanged</c> only for values that actually changed.
    /// </summary>
    public void UpdateFrom(IntegrationGrantView grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (!string.Equals(grant.ClientId, ClientId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Grant update for '{grant.ClientId}' cannot be applied to the item for '{ClientId}'.",
                nameof(grant));
        }

        if (!string.Equals(_clientName, grant.ClientName, StringComparison.Ordinal))
        {
            _clientName = grant.ClientName;
            OnPropertyChanged(nameof(ClientName));
            OnPropertyChanged(nameof(ClientLabel));
        }

        var capabilities = FormatCapabilities(grant.Capabilities);
        if (!string.Equals(_capabilitiesText, capabilities, StringComparison.Ordinal))
        {
            _capabilitiesText = capabilities;
            OnPropertyChanged(nameof(CapabilitiesText));
        }

        if (_approvedAtUtc != grant.ApprovedAtUtc)
        {
            _approvedAtUtc = grant.ApprovedAtUtc;
            OnPropertyChanged(nameof(ApprovedAtUtc));
            var approvedText = FormatApproved(grant.ApprovedAtUtc);
            if (!string.Equals(_approvedAtText, approvedText, StringComparison.Ordinal))
            {
                _approvedAtText = approvedText;
                OnPropertyChanged(nameof(ApprovedAtText));
            }
        }

        if (_lastSeenUtc != grant.LastSeenUtc)
        {
            _lastSeenUtc = grant.LastSeenUtc;
            OnPropertyChanged(nameof(LastSeenUtc));
            var lastSeenText = FormatLastSeen(grant.LastSeenUtc);
            if (!string.Equals(_lastSeenText, lastSeenText, StringComparison.Ordinal))
            {
                _lastSeenText = lastSeenText;
                OnPropertyChanged(nameof(LastSeenText));
            }
        }
    }

    private static string FormatCapabilities(IReadOnlyList<string> capabilities) =>
        capabilities.Count == 0 ? "None" : string.Join(", ", capabilities);

    private static string FormatApproved(DateTimeOffset approvedAtUtc) =>
        "Approved " + approvedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string FormatLastSeen(DateTimeOffset lastSeenUtc) =>
        "Last seen " + lastSeenUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// View model for the Integrations page. It projects the host's integrations bridge status,
/// pending approval requests, persisted grants and the persisted integration preferences.
/// Enabling and disabling runs off the UI thread and every bridge event is marshalled back
/// through the supplied dispatcher.
/// </summary>
public sealed class IntegrationsViewModel : ObservableObject, IDisposable
{
    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly Action<Action> _dispatch;
    private readonly SettingsService _settings;
    private readonly List<string> _pendingSignature = new();

    private bool _disposed;
    private bool _isBusy;
    private bool _isBridgeEnabled;
    private bool _isGateOpen = true;
    private string _stateText = "Off";
    private string _stateDetail = string.Empty;
    private string _statusSeverity = SeverityNeutral;
    private string _pipeName = string.Empty;
    private string _targetSlotText = "No slot latched";
    private string _targetProcess = string.Empty;
    private bool _autoStart;
    // True while the user has typed a target process that has not been saved yet. Settings
    // saves from this page or the Settings page reload the edit copies; a dirty target text
    // must survive them instead of being overwritten with the persisted value.
    private bool _targetProcessDirty;
    private readonly Action<string> _clipboardWriter;
    private string _connectedClientsText = "0 connected";
    private string _appliedClientsText = "0 contributing";
    private string _pendingCountText = "0 pending";
    private string _grantCountText = "0 grants";
    private string _acceptedText = "0";
    private string _coalescedText = "0";
    private string _rejectedText = "0";
    private string _expiredLeasesText = "0";
    private string _approvalsGrantedText = "0";
    private string _approvalsDeniedText = "0";
    private string _lastErrorText = "No errors reported.";
    private bool _hasError;
    private string _gateStatusText = "Gate open";

    public const string SeverityNeutral = "Neutral";
    public const string SeveritySuccess = "Success";
    public const string SeverityCaution = "Caution";
    public const string SeverityError = "Error";

    /// <summary>Status reported after the pipe name is written to the clipboard.</summary>
    public const string PipeNameCopiedMessage = "Integrations pipe name copied to the clipboard.";

    /// <summary>Status prefix reported when writing the pipe name to the clipboard fails.</summary>
    public const string PipeNameCopyFailedPrefix = "Copying the integrations pipe name failed: ";

    public IntegrationsViewModel(
        BreadHost host,
        StatusReporter setStatus,
        Action<Action> dispatch,
        SettingsService settingsService,
        Action<string>? clipboardWriter = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
        _settings = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _clipboardWriter = clipboardWriter ?? Clipboard.SetText;

        ToggleBridgeCommand = new RelayCommand(ToggleBridge, () => !IsBusy);
        SaveTargetProcessCommand = new RelayCommand(SaveTargetProcess, () => CanEditTargetProcess);
        CopyPipeNameCommand = new RelayCommand(CopyPipeName, () => !string.IsNullOrEmpty(_pipeName));
        RefreshCommand = new RelayCommand(Refresh, () => !IsBusy);
        ApproveCommand = new RelayCommand<IntegrationPendingItemViewModel>(
            Approve,
            item => item is not null && !IsBusy);
        DenyCommand = new RelayCommand<IntegrationPendingItemViewModel>(
            Deny,
            item => item is not null && !IsBusy);
        RevokeCommand = new RelayCommand<IntegrationGrantItemViewModel>(
            Revoke,
            item => item is not null && !IsBusy);

        _host.Integrations.Changed += OnBridgeChanged;
        _settings.Changed += OnSettingsSaved;
        LoadEditCopies();
        Refresh();
    }

    public ObservableCollection<IntegrationPendingItemViewModel> PendingRequests { get; } = new();

    public ObservableCollection<IntegrationGrantItemViewModel> Grants { get; } = new();

    public RelayCommand ToggleBridgeCommand { get; }

    public RelayCommand SaveTargetProcessCommand { get; }

    public RelayCommand CopyPipeNameCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public RelayCommand<IntegrationPendingItemViewModel> ApproveCommand { get; }

    public RelayCommand<IntegrationPendingItemViewModel> DenyCommand { get; }

    public RelayCommand<IntegrationGrantItemViewModel> RevokeCommand { get; }

    public bool IsBridgeEnabled
    {
        get => _isBridgeEnabled;
        private set
        {
            if (SetProperty(ref _isBridgeEnabled, value))
            {
                OnPropertyChanged(nameof(ToggleBridgeText));
                OnPropertyChanged(nameof(CanEditTargetProcess));
                RaiseCommandStates();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanEditTargetProcess));
                OnPropertyChanged(nameof(CanEditAutoStart));
                RaiseCommandStates();
            }
        }
    }

    public string ToggleBridgeText => IsBridgeEnabled ? "Disable bridge" : "Enable bridge";

    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    public string StateDetail
    {
        get => _stateDetail;
        private set => SetProperty(ref _stateDetail, value);
    }

    /// <summary>One of <c>Neutral</c>, <c>Success</c>, <c>Caution</c> or <c>Error</c> for the status dot.</summary>
    public string StatusSeverity
    {
        get => _statusSeverity;
        private set => SetProperty(ref _statusSeverity, value);
    }

    public string PipeName
    {
        get => _pipeName;
        private set
        {
            if (SetProperty(ref _pipeName, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public string ProtocolVersionText => "Protocol v1";

    public string TargetSlotText
    {
        get => _targetSlotText;
        private set => SetProperty(ref _targetSlotText, value);
    }

    /// <summary>
    /// Editable copy of <see cref="IntegrationsPreferences.TargetProcess"/>. Typing marks it
    /// dirty so unrelated settings saves (for example toggling <see cref="AutoStart"/>) do not
    /// overwrite the unsaved text; it is cleared by a successful save or a failed save revert.
    /// </summary>
    public string TargetProcess
    {
        get => _targetProcess;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_targetProcess, next, StringComparison.Ordinal))
            {
                return;
            }

            _targetProcess = next;
            // Dirty is "differs from the persisted value", not "was ever edited": typing away
            // and back to the persisted text leaves nothing unsaved, so later external saves
            // may refresh the box again.
            SetTargetProcessDirty(!string.Equals(
                next,
                _settings.Current.Integrations.TargetProcess ?? string.Empty,
                StringComparison.Ordinal));
            OnPropertyChanged();
        }
    }

    /// <summary>True when <see cref="TargetProcess"/> holds an unsaved edit.</summary>
    public bool HasUnsavedTargetProcess => _targetProcessDirty;

    /// <summary>Editable copy of <see cref="IntegrationsPreferences.AutoStart"/>; toggling persists immediately.</summary>
    public bool AutoStart
    {
        get => _autoStart;
        set
        {
            if (_autoStart == value)
            {
                return;
            }

            if (_disposed || IsBusy)
            {
                OnPropertyChanged(nameof(AutoStart));
                return;
            }

            PersistAutoStart(value);
        }
    }

    public bool CanEditTargetProcess => !IsBridgeEnabled && !IsBusy;

    public bool CanEditAutoStart => !IsBusy;

    public bool HasPendingRequests => PendingRequests.Count > 0;

    public bool HasGrants => Grants.Count > 0;

    public string PendingEmptyText => "No clients are waiting for approval.";

    public string GrantsEmptyText => "No clients have been granted access yet. Approved requests appear here.";

    public string ConnectedClientsText
    {
        get => _connectedClientsText;
        private set => SetProperty(ref _connectedClientsText, value);
    }

    public string AppliedClientsText
    {
        get => _appliedClientsText;
        private set => SetProperty(ref _appliedClientsText, value);
    }

    public string PendingCountText
    {
        get => _pendingCountText;
        private set => SetProperty(ref _pendingCountText, value);
    }

    public string GrantCountText
    {
        get => _grantCountText;
        private set => SetProperty(ref _grantCountText, value);
    }

    public string AcceptedText
    {
        get => _acceptedText;
        private set => SetProperty(ref _acceptedText, value);
    }

    public string CoalescedText
    {
        get => _coalescedText;
        private set => SetProperty(ref _coalescedText, value);
    }

    public string RejectedText
    {
        get => _rejectedText;
        private set => SetProperty(ref _rejectedText, value);
    }

    public string ExpiredLeasesText
    {
        get => _expiredLeasesText;
        private set => SetProperty(ref _expiredLeasesText, value);
    }

    public string ApprovalsGrantedText
    {
        get => _approvalsGrantedText;
        private set => SetProperty(ref _approvalsGrantedText, value);
    }

    public string ApprovalsDeniedText
    {
        get => _approvalsDeniedText;
        private set => SetProperty(ref _approvalsDeniedText, value);
    }

    public string LastErrorText
    {
        get => _lastErrorText;
        private set => SetProperty(ref _lastErrorText, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public string GateStatusText
    {
        get => _gateStatusText;
        private set => SetProperty(ref _gateStatusText, value);
    }

    public bool IsGateOpen
    {
        get => _isGateOpen;
        private set => SetProperty(ref _isGateOpen, value);
    }

    /// <summary>
    /// Reloads the status, pending requests and grants from the bridge. Must be called on the
    /// UI thread; the bridge event handler and command continuations marshal here.
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        IntegrationBridgeStatus status;
        IReadOnlyList<IntegrationPendingRequest> pending;
        IReadOnlyList<IntegrationGrantView> grants;
        IntegrationStateSnapshot snapshot;
        try
        {
            status = _host.Integrations.GetStatus();
            pending = _host.Integrations.GetPendingRequests();
            grants = _host.Integrations.GetGrants();
            snapshot = _host.GetIntegrationStateSnapshot();
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        catch (InvalidOperationException)
        {
            return;
        }

        PipeName = string.IsNullOrEmpty(status.PipeName) ? _host.Integrations.PipeName : status.PipeName;
        IsBridgeEnabled = _host.IsIntegrationBridgeEnabled || status.Enabled;
        IsGateOpen = status.TargetProcessGateOpen;
        TargetSlotText = status.LatchedSlot is int slot ? $"Slot #{slot}" : "No slot latched";

        ApplyStatusText(status, snapshot);
        ApplyDiagnostics(status);
        ApplyPending(pending);
        ApplyGrants(grants);
        RaiseCommandStates();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _host.Integrations.Changed -= OnBridgeChanged;
        }
        catch (ObjectDisposedException)
        {
        }

        _settings.Changed -= OnSettingsSaved;
        PendingRequests.Clear();
        Grants.Clear();
        _pendingSignature.Clear();
        OnPropertyChanged(nameof(HasPendingRequests));
        OnPropertyChanged(nameof(HasGrants));
        GC.SuppressFinalize(this);
    }

    private void ApplyStatusText(IntegrationBridgeStatus status, IntegrationStateSnapshot snapshot)
    {
        var enabled = IsBridgeEnabled;
        var error = status.LastError;

        if (!string.IsNullOrEmpty(error))
        {
            StateText = "Faulted";
            StatusSeverity = SeverityError;
            StateDetail = enabled
                ? $"The bridge reported an error while enabled: {error}"
                : $"The bridge could not start: {error}";
            return;
        }

        if (!enabled)
        {
            StateText = "Off";
            StatusSeverity = SeverityNeutral;
            if (!snapshot.EmulationRunning)
            {
                StateDetail = "The bridge is off. Start emulation to select a virtual controller slot, then enable the bridge.";
            }
            else if (snapshot.TranslationPaused)
            {
                StateDetail = "The bridge is off. Translation is paused; resume it before enabling the bridge.";
            }
            else
            {
                StateDetail = "The bridge is off. Enable it to listen for local integration clients on the selected slot.";
            }

            return;
        }

        var slotText = snapshot.LatchedSlot is int latched ? $"slot #{latched}" : "the latched slot";
        if (!status.TargetProcessGateOpen)
        {
            StateText = "Blocked";
            StatusSeverity = SeverityCaution;
            var target = string.IsNullOrEmpty(status.TargetProcess) ? "the configured target process" : status.TargetProcess;
            // Gate-closed frames are accepted as applied:false and are not retained or replayed;
            // only input sent while the target is running reaches the virtual controller.
            StateDetail = $"Listening on {slotText}, but the target-process gate is closed. Clients stay connected; input they send while {target} is running is applied.";
            return;
        }

        if (status.ConnectedClients > 0)
        {
            StateText = "Connected";
            StatusSeverity = SeveritySuccess;
            StateDetail = $"Listening on {slotText}. {status.ConnectedClients} client(s) connected, {status.AppliedClients} contributing input.";
            return;
        }

        StateText = "Listening";
        StatusSeverity = SeveritySuccess;
        StateDetail = snapshot.TranslationPaused
            ? $"Listening on {slotText}. Translation is paused, so contributed input is held until it resumes."
            : $"Listening on {slotText}. No clients are connected yet.";
    }

    private void ApplyDiagnostics(IntegrationBridgeStatus status)
    {
        ConnectedClientsText = $"{status.ConnectedClients} connected";
        AppliedClientsText = $"{status.AppliedClients} contributing";
        PendingCountText = $"{status.PendingCount} pending";
        GrantCountText = $"{status.GrantCount} granted";
        AcceptedText = status.AcceptedStateFrames.ToString(CultureInfo.InvariantCulture);
        CoalescedText = status.CoalescedFrames.ToString(CultureInfo.InvariantCulture);
        RejectedText = status.RejectedStateFrames.ToString(CultureInfo.InvariantCulture);
        ExpiredLeasesText = status.ExpiredLeases.ToString(CultureInfo.InvariantCulture);
        ApprovalsGrantedText = status.ApprovalsGranted.ToString(CultureInfo.InvariantCulture);
        ApprovalsDeniedText = status.ApprovalsDenied.ToString(CultureInfo.InvariantCulture);
        HasError = !string.IsNullOrEmpty(status.LastError);
        LastErrorText = string.IsNullOrEmpty(status.LastError) ? "No errors reported." : status.LastError!;
        GateStatusText = string.IsNullOrEmpty(status.TargetProcess)
            ? "Open (no target process filter)"
            : status.TargetProcessGateOpen
                ? $"Open ({status.TargetProcess} is running)"
                : $"Closed (waiting for {status.TargetProcess})";
    }

    private void ApplyPending(IReadOnlyList<IntegrationPendingRequest> pending)
    {
        // Every displayed field is part of the signature: a pending item can change without
        // its request id changing (capability set, already-granted list, request time).
        var signature = new List<string>(pending.Count);
        foreach (var request in pending)
        {
            signature.Add(DescribePending(request));
        }

        if (signature.SequenceEqual(_pendingSignature))
        {
            return;
        }

        _pendingSignature.Clear();
        _pendingSignature.AddRange(signature);
        PendingRequests.Clear();
        foreach (var request in pending)
        {
            PendingRequests.Add(new IntegrationPendingItemViewModel(request));
        }

        OnPropertyChanged(nameof(HasPendingRequests));
        RaiseCommandStates();
    }

    private void ApplyGrants(IReadOnlyList<IntegrationGrantView> grants)
    {
        // Identity is the client id. The bridge touches LastSeenUtc and raises Changed on
        // every accepted state frame (up to hundreds per second), so existing items are
        // updated in place and Grants is only structurally touched (Add / RemoveAt / Move)
        // when a grant appears, disappears or the bridge order changes. No Clear() on the
        // hot path: a Reset would recreate every row and destroy Revoke button focus and
        // mouse capture mid-click.
        var structureChanged = false;

        for (var index = Grants.Count - 1; index >= 0; index--)
        {
            var id = Grants[index].ClientId;
            if (!grants.Any(grant => string.Equals(grant.ClientId, id, StringComparison.Ordinal)))
            {
                Grants.RemoveAt(index);
                structureChanged = true;
            }
        }

        for (var index = 0; index < grants.Count; index++)
        {
            var grant = grants[index];
            IntegrationGrantItemViewModel? existing = null;
            foreach (var item in Grants)
            {
                if (string.Equals(item.ClientId, grant.ClientId, StringComparison.Ordinal))
                {
                    existing = item;
                    break;
                }
            }

            if (existing is null)
            {
                Grants.Insert(Math.Min(index, Grants.Count), new IntegrationGrantItemViewModel(grant));
                structureChanged = true;
                continue;
            }

            existing.UpdateFrom(grant);

            var currentIndex = Grants.IndexOf(existing);
            if (currentIndex != index)
            {
                Grants.Move(currentIndex, index);
                structureChanged = true;
            }
        }

        if (structureChanged)
        {
            OnPropertyChanged(nameof(HasGrants));
            RaiseCommandStates();
        }
    }

    private static string DescribePending(IntegrationPendingRequest request) =>
        string.Join(
            "|",
            request.RequestId,
            request.ClientId,
            request.ClientName,
            string.Join(",", request.RequestedCapabilities),
            string.Join(",", request.AlreadyGranted),
            request.RequestedAtUtc.UtcTicks.ToString(CultureInfo.InvariantCulture));

    private void SetTargetProcessDirty(bool value)
    {
        if (_targetProcessDirty == value)
        {
            return;
        }

        _targetProcessDirty = value;
        OnPropertyChanged(nameof(HasUnsavedTargetProcess));
    }

    private void LoadEditCopies()
    {
        var prefs = _settings.Current.Integrations;

        // A target process the user has typed but not saved is left alone; every other
        // settings save (AutoStart toggle, Settings page, setup wizard) only refreshes it
        // when there is no pending edit to lose. A dirty edit that now equals the persisted
        // value has nothing left to save, so the flag clears and refresh resumes.
        var persistedTarget = prefs.TargetProcess ?? string.Empty;
        if (_targetProcessDirty && string.Equals(_targetProcess, persistedTarget, StringComparison.Ordinal))
        {
            SetTargetProcessDirty(false);
        }

        if (!_targetProcessDirty && !string.Equals(_targetProcess, persistedTarget, StringComparison.Ordinal))
        {
            _targetProcess = persistedTarget;
            OnPropertyChanged(nameof(TargetProcess));
        }

        if (_autoStart != prefs.AutoStart)
        {
            _autoStart = prefs.AutoStart;
            OnPropertyChanged(nameof(AutoStart));
        }
    }

    /// <summary>Drops the unsaved target-process edit and reloads the persisted value.</summary>
    private void RevertTargetProcessEdit()
    {
        SetTargetProcessDirty(false);
        LoadEditCopies();
    }

    private void OnBridgeChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(() =>
        {
            if (!_disposed)
            {
                Refresh();
            }
        });
    }

    private void OnSettingsSaved(object? sender, AppSettings settings)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            LoadEditCopies();
            Refresh();
        });
    }

    private void SetBusy(bool value) => IsBusy = value;

    private void ToggleBridge()
    {
        if (IsBusy)
        {
            return;
        }

        // Snapshot the intent on the caller thread, from the same state the button label
        // ("Enable bridge" / "Disable bridge") is rendered from. The task body runs on the
        // thread pool and a host state change queued on the dispatcher may refresh
        // IsBridgeEnabled before the body reads it; the final dispatched Refresh()
        // reconciles whatever the host actually ended up doing.
        var disable = IsBridgeEnabled;
        SetBusy(true);
        _ = Task.Run(async () =>
        {
            string message;
            bool isError;
            try
            {
                // Branch on the snapshotted intent, not the host flag alone: while the host
                // flag and the bridge status briefly disagree, the button says "Disable
                // bridge" and must disable.
                if (disable)
                {
                    await _host.SetIntegrationBridgeEnabledAsync(false).ConfigureAwait(false);
                    message = "Integrations bridge disabled. All contributed input was released.";
                    isError = false;
                }
                else
                {
                    var enabled = await _host.SetIntegrationBridgeEnabledAsync(true).ConfigureAwait(false);
                    if (enabled)
                    {
                        message = "Integrations bridge enabled. Approve client requests below before they can contribute input.";
                        isError = false;
                    }
                    else
                    {
                        message = "Integrations bridge was not enabled: " + DescribeEnableFailure();
                        isError = true;
                    }
                }
            }
            catch (Exception exception)
            {
                message = "Integrations bridge change failed: " + exception.Message;
                isError = true;
            }

            _dispatch(() =>
            {
                if (_disposed)
                {
                    return;
                }

                SetBusy(false);
                Refresh();
                _setStatus(message, isError);
            });
        });
    }

    private string DescribeEnableFailure()
    {
        try
        {
            var snapshot = _host.GetIntegrationStateSnapshot();
            if (!snapshot.EmulationRunning)
            {
                return "emulation is not running. Start emulation, then enable the bridge.";
            }

            if (snapshot.TranslationPaused)
            {
                return "translation is paused. Resume translation, then enable the bridge.";
            }

            var status = _host.Integrations.GetStatus();
            if (!string.IsNullOrEmpty(status.LastError))
            {
                return status.LastError!;
            }

            if (snapshot.SlotCount == 0)
            {
                return "no virtual controller slot exists yet.";
            }
        }
        catch (Exception)
        {
        }

        return "the bridge did not start; see the last error below.";
    }

    private void SaveTargetProcess()
    {
        if (!CanEditTargetProcess)
        {
            return;
        }

        // The clone carries the persisted AutoStart; only the target process is this
        // command's concern, so an AutoStart change whose callback is still queued is not
        // clobbered with the pre-save _autoStart field.
        var candidate = _settings.Current.Clone();
        candidate.Integrations.TargetProcess = _targetProcess.Trim();

        SettingsSaveResult result;
        try
        {
            result = _settings.Save(candidate, _host);
        }
        catch (Exception exception)
        {
            // Transient failure: keep the typed text and the dirty flag so the user can
            // retry instead of re-typing. Only a rejected value is reverted.
            _setStatus("Saving integration settings failed: " + exception.Message, true);
            return;
        }

        if (!result.Success)
        {
            // A rejected candidate is a validation failure: the typed value is unusable, so
            // drop it and show the persisted value again. Any other failure (the store could
            // not write, even though the candidate is valid) leaves the typed text and its
            // dirty flag in place for a retry.
            if (candidate.Validate().Count > 0)
            {
                RevertTargetProcessEdit();
            }

            _setStatus(result.Message, true);
            return;
        }

        SetTargetProcessDirty(false);
        LoadEditCopies();
        var savedTarget = _settings.Current.Integrations.TargetProcess;
        _setStatus(string.IsNullOrEmpty(savedTarget)
            ? "Target process cleared. The target-process gate stays open to every process."
            : $"Target process set to {savedTarget}. The bridge applies client input only while it is running.");
        Refresh();
    }

    private void PersistAutoStart(bool value)
    {
        var candidate = _settings.Current.Clone();
        candidate.Integrations.AutoStart = value;
        SettingsSaveResult result;
        try
        {
            result = _settings.Save(candidate, _host);
        }
        catch (Exception exception)
        {
            OnPropertyChanged(nameof(AutoStart));
            _setStatus("Saving integration settings failed: " + exception.Message, true);
            return;
        }

        if (!result.Success)
        {
            OnPropertyChanged(nameof(AutoStart));
            _setStatus(result.Message, true);
            return;
        }

        LoadEditCopies();
        _setStatus(value
            ? "The integrations bridge will start automatically when emulation starts with a configured target process."
            : "The integrations bridge will no longer start automatically.");
        Refresh();
    }

    private void CopyPipeName()
    {
        if (string.IsNullOrEmpty(_pipeName))
        {
            return;
        }

        try
        {
            _clipboardWriter(_pipeName);
            _setStatus(PipeNameCopiedMessage);
        }
        catch (Exception exception)
        {
            _setStatus(PipeNameCopyFailedPrefix + exception.Message, true);
        }
    }

    private void Approve(IntegrationPendingItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        RunBridgeAction(
            () => _host.Integrations.ApproveAsync(item.RequestId),
            $"Approved {item.ClientName} ({item.ClientId}).",
            $"The request from {item.ClientName} is no longer pending.");
    }

    private void Deny(IntegrationPendingItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        RunBridgeAction(
            () => _host.Integrations.DenyAsync(item.RequestId),
            $"Denied {item.ClientName} ({item.ClientId}).",
            $"The request from {item.ClientName} is no longer pending.");
    }

    private void Revoke(IntegrationGrantItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        RunBridgeAction(
            () => _host.Integrations.RevokeAsync(item.ClientId),
            $"Revoked access for {item.ClientName} ({item.ClientId}). Its session was disconnected and its state released.",
            $"The grant for {item.ClientName} was not found.");
    }

    private void RunBridgeAction(Func<Task<bool>> action, string successMessage, string failureMessage)
    {
        if (IsBusy)
        {
            return;
        }

        SetBusy(true);
        _ = Task.Run(async () =>
        {
            bool ok;
            string message;
            bool isError;
            try
            {
                ok = await action().ConfigureAwait(false);
                message = ok ? successMessage : failureMessage;
                isError = !ok;
            }
            catch (Exception exception)
            {
                message = failureMessage + " " + exception.Message;
                isError = true;
            }

            _dispatch(() =>
            {
                if (_disposed)
                {
                    return;
                }

                SetBusy(false);
                Refresh();
                _setStatus(message, isError);
            });
        });
    }

    private void RaiseCommandStates()
    {
        ToggleBridgeCommand.RaiseCanExecuteChanged();
        SaveTargetProcessCommand.RaiseCanExecuteChanged();
        CopyPipeNameCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        ApproveCommand.RaiseCanExecuteChanged();
        DenyCommand.RaiseCanExecuteChanged();
        RevokeCommand.RaiseCanExecuteChanged();
    }
}

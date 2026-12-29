namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Bread.Application;
using Bread.Application.Installation;
using Bread.Application.Settings;
using Bread.Core.Common;
using Bread.Core.Distribution;
using Bread.Core.Settings;
using Bread.Desktop.Commands;

/// <summary>
/// View model behind the Install &amp; Update page. It drives the same
/// <see cref="InstallationService"/> and <see cref="UpdateService"/> as Bread.Launcher:
/// environment and installation verification, an explicitly consented driver install wizard,
/// release-feed checks on the chosen channel, verified package download/install, rollback,
/// history and clean uninstall. Nothing privileged ever runs without a checked consent box.
/// </summary>
public sealed class InstallAndUpdateViewModel : ObservableObject, IDisposable
{
    private readonly InstallationService _installation;
    private readonly UpdateService _updateService;
    private readonly BreadHost _host;
    private readonly SettingsService _settingsService;
    private readonly Func<bool> _installDriver;
    private readonly Action<string, bool> _setStatus;
    private readonly Action? _notifyHostChanged;
    private readonly string _downloadDirectory;

    private InstallationState? _state;
    private DependencyValidationResult? _dependencyResult;
    private ReleaseInfo? _latestRelease;
    private ReleaseAsset? _latestAsset;
    private bool _driverInstallConsent;
    private bool _uninstallConsent;
    private bool _allowUnsignedPackage;
    private bool _isChecking;
    private bool _isDownloading;
    private bool _updateAvailable;
    private double _downloadProgress;
    private bool _isInstallationStatusError;
    private bool _isUpdateStatusError;
    private bool _isDriverWizardStatusError;
    private bool _isVerificationStatusError;
    private string _installationStatus = "Installation state has not been verified yet.";
    private string _verificationStatus = "No installation verification has been run.";
    private string _driverWizardStatus = "No driver installation requested.";
    private string _updateStatus = "No update check has been run.";
    private string _activeDependencySummary = "No dependency check has been run.";
    private string _installedSummary = "Inspecting installation...";
    private string _rollbackSummary = "No rollback copy available.";
    private bool _hasRollback;
    private bool _isInstalled;
    private UpdateChannel _effectiveChannel = UpdateChannel.Stable;
    private bool _disposed;

    public InstallAndUpdateViewModel(
        InstallationService installation,
        UpdateService updateService,
        BreadHost host,
        SettingsService settingsService,
        Func<bool> installDriver,
        Action<string, bool> setStatus,
        Action? notifyHostChanged = null,
        string? downloadDirectory = null)
    {
        _installation = installation ?? throw new ArgumentNullException(nameof(installation));
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _installDriver = installDriver ?? throw new ArgumentNullException(nameof(installDriver));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        _notifyHostChanged = notifyHostChanged;
        _downloadDirectory = Path.GetFullPath(
            downloadDirectory ?? Path.Combine(Path.GetDirectoryName(_settingsService.FilePath) ?? Path.GetTempPath(), "updates"));

        RefreshCommand = new RelayCommand(RefreshState, () => !IsBusy);
        VerifyInstallationCommand = new RelayCommand(RunVerifyInstallation, () => !IsBusy);
        InstallDriverCommand = new RelayCommand(RunInstallDriver, () => CanInstallDriver);
        CheckForUpdatesCommand = new RelayCommand(
            () => _ = CheckForUpdatesAsync(),
            () => !IsBusy);
        DownloadAndInstallUpdateCommand = new RelayCommand(
            () => _ = DownloadAndInstallUpdateAsync(),
            () => CanInstallUpdate);
        RollbackCommand = new RelayCommand(RunRollback, () => CanRollback);
        UninstallCommand = new RelayCommand(RunUninstall, () => CanUninstall);

        _settingsService.Changed += OnSettingsChanged;
        RefreshSettings();
        RefreshState();
    }

    public ObservableCollection<DependencyCheck> Dependencies { get; } = new();

    public ObservableCollection<InstallHistoryEntry> History { get; } = new();

    public RelayCommand RefreshCommand { get; }

    public RelayCommand VerifyInstallationCommand { get; }

    public RelayCommand InstallDriverCommand { get; }

    public RelayCommand CheckForUpdatesCommand { get; }

    public RelayCommand DownloadAndInstallUpdateCommand { get; }

    public RelayCommand RollbackCommand { get; }

    public RelayCommand UninstallCommand { get; }

    public bool IsBusy => _isChecking || _isDownloading;

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (SetProperty(ref _isChecking, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        private set
        {
            if (SetProperty(ref _isDownloading, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool IsInstalled
    {
        get => _isInstalled;
        private set
        {
            if (SetProperty(ref _isInstalled, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool HasRollback
    {
        get => _hasRollback;
        private set
        {
            if (SetProperty(ref _hasRollback, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool UpdateAvailable
    {
        get => _updateAvailable;
        private set
        {
            if (SetProperty(ref _updateAvailable, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool IsDriverInstalled => _host.IsVirtualControllerDriverInstalled;

    public bool IsDriverMissing => !IsDriverInstalled;

    public string DriverStateText => IsDriverInstalled
        ? "Installed - the virtual controller driver is ready."
        : "Not installed - emulation requires it; installation asks for administrator approval.";

    public string InstallDirectory => _state?.InstallDirectory ?? InstallationService.DefaultInstallDirectory;

    public string ConfigDirectory => _state?.ConfigDirectory ?? _settingsService.FilePath;

    public string InstalledSummary
    {
        get => _installedSummary;
        private set => SetProperty(ref _installedSummary, value);
    }

    public string RollbackSummary
    {
        get => _rollbackSummary;
        private set => SetProperty(ref _rollbackSummary, value);
    }

    public string DependencySummary
    {
        get => _activeDependencySummary;
        private set => SetProperty(ref _activeDependencySummary, value);
    }

    public string InstallationStatus
    {
        get => _installationStatus;
        private set => SetProperty(ref _installationStatus, value);
    }

    public bool IsInstallationStatusError
    {
        get => _isInstallationStatusError;
        private set => SetProperty(ref _isInstallationStatusError, value);
    }

    public string VerificationStatus
    {
        get => _verificationStatus;
        private set => SetProperty(ref _verificationStatus, value);
    }

    public bool IsVerificationStatusError
    {
        get => _isVerificationStatusError;
        private set => SetProperty(ref _isVerificationStatusError, value);
    }

    public string DriverWizardStatus
    {
        get => _driverWizardStatus;
        private set => SetProperty(ref _driverWizardStatus, value);
    }

    public bool IsDriverWizardStatusError
    {
        get => _isDriverWizardStatusError;
        private set => SetProperty(ref _isDriverWizardStatusError, value);
    }

    public string UpdateStatus
    {
        get => _updateStatus;
        private set => SetProperty(ref _updateStatus, value);
    }

    public bool IsUpdateStatusError
    {
        get => _isUpdateStatusError;
        private set => SetProperty(ref _isUpdateStatusError, value);
    }

    public string CurrentVersionText { get; } = AboutViewModel.ResolveBuildVersion();

    public UpdateChannel EffectiveChannel
    {
        get => _effectiveChannel;
        private set
        {
            if (SetProperty(ref _effectiveChannel, value))
            {
                OnPropertyChanged(nameof(ChannelText));
            }
        }
    }

    public string ChannelText => $"{UpdateChannels.ToName(EffectiveChannel)} channel";

    public bool CheckOnStartupEnabled => _settingsService.Current.Update.CheckOnStartup;

    public string CheckOnStartupText => CheckOnStartupEnabled
        ? "The startup check is on (Settings > Updates)."
        : "The startup check is off; check here or enable it in Settings > Updates.";

    public string LatestVersionText => _latestRelease is null ? "none" : _latestRelease.Version.ToString();

    public string ReleaseNotesText => _latestRelease?.Notes ?? string.Empty;

    public bool HasReleaseNotes => !string.IsNullOrEmpty(ReleaseNotesText);

    public string ReleaseDetailsText
    {
        get
        {
            if (_latestRelease is null)
            {
                return "No release downloaded from the feed yet.";
            }

            return $"{_latestRelease.Title} - {UpdateChannels.ToName(_latestRelease.Channel)}, published {_latestRelease.PublishedUtc:yyyy-MM-dd}";
        }
    }

    public string PackageDetailsText
    {
        get
        {
            if (_latestRelease is null)
            {
                return "No package asset selected.";
            }

            if (_latestAsset is null)
            {
                return $"No package asset matches this architecture in Bread {_latestRelease.Version}.";
            }

            var size = _latestAsset.SizeBytes > 0
                ? $"{(_latestAsset.SizeBytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture)} MiB"
                : "size unknown";
            var digest = _latestAsset.Sha256.Length > 0 ? $"SHA-256 {_latestAsset.Sha256}" : "no feed SHA-256 (package hash is still recorded at install)";
            return $"{_latestAsset.Name} - {size} - {digest}";
        }
    }

    public string ReleaseUrl => _latestRelease?.ReleaseUrl ?? string.Empty;

    public double DownloadProgress
    {
        get => _downloadProgress;
        private set
        {
            if (SetProperty(ref _downloadProgress, value))
            {
                OnPropertyChanged(nameof(DownloadProgressText));
            }
        }
    }

    public string DownloadProgressText => IsDownloading
        ? $"Download progress: {DownloadProgress:0}%"
        : DownloadProgress > 0 && DownloadProgress >= 100
            ? "Download progress: 100%"
            : "Not downloading.";

    public bool DriverInstallConsent
    {
        get => _driverInstallConsent;
        set
        {
            if (SetProperty(ref _driverInstallConsent, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool UninstallConsent
    {
        get => _uninstallConsent;
        set
        {
            if (SetProperty(ref _uninstallConsent, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool AllowUnsignedPackage
    {
        get => _allowUnsignedPackage;
        set
        {
            if (SetProperty(ref _allowUnsignedPackage, value))
            {
                RaiseDerivedState();
            }
        }
    }

    public bool CanInstallDriver => !IsBusy && IsDriverMissing && DriverInstallConsent;

    public bool CanInstallUpdate => !IsBusy && _latestRelease is not null && _latestAsset is not null;

    public bool CanRollback => !IsBusy && HasRollback;

    public bool CanUninstall => !IsBusy && IsInstalled && UninstallConsent;

    public bool HasHistory => History.Count > 0;

    /// <summary>Last check result applied to the page, exposed for inspection and tests.</summary>
    public UpdateCheckResult? LastCheckResult { get; private set; }

    /// <summary>Re-reads the install directory, dependency checks and history.</summary>
    public void RefreshState()
    {
        if (_disposed)
        {
            return;
        }

        var state = _installation.Inspect();
        _state = state;
        IsInstalled = state.IsInstalled;
        HasRollback = state.HasRollback;
        InstalledSummary = state.Manifest is { } manifest
            ? $"Bread {manifest.Version} ({manifest.Channel}) installed in {state.InstallDirectory} with {manifest.Files.Count} manifest file(s)"
                + (state.RunningFromInstallDirectory ? " (running from this installation)." : ".")
            : state.Error is not null
                ? $"Installation manifest error: {state.Error}"
                : $"Not installed in {state.InstallDirectory}. Running build: {CurrentVersionText}.";
        RollbackSummary = state.HasRollback && state.PreviousVersion is not null
            ? $"Rollback available to Bread {state.PreviousVersion}."
            : "No rollback copy available.";

        var dependencyResult = _installation.ValidateDependencies(IsDriverInstalled);
        _dependencyResult = dependencyResult;
        Dependencies.Clear();
        foreach (var check in dependencyResult.Checks)
        {
            Dependencies.Add(check);
        }

        DependencySummary = dependencyResult.Summary;

        History.Clear();
        foreach (var entry in _installation.InspectHistory())
        {
            History.Add(entry);
        }

        OnPropertyChanged(nameof(InstallDirectory));
        OnPropertyChanged(nameof(ConfigDirectory));
        OnPropertyChanged(nameof(IsDriverInstalled));
        OnPropertyChanged(nameof(IsDriverMissing));
        OnPropertyChanged(nameof(DriverStateText));
        OnPropertyChanged(nameof(HasHistory));
        RaiseDerivedState();
    }

    /// <summary>Verifies every file recorded in the install manifest against size and SHA-256.</summary>
    public void RunVerifyInstallation()
    {
        if (IsBusy)
        {
            return;
        }

        var result = _installation.VerifyInstallation();
        var detail = result.Problems.Count == 0
            ? result.Message
            : result.Message + Environment.NewLine + string.Join(Environment.NewLine, result.Problems.Select(problem => "- " + problem));
        VerificationStatus = detail;
        IsVerificationStatusError = !result.Success;
        _setStatus(result.Message, !result.Success);
    }

    /// <summary>
    /// Driver install wizard: only invoked from <see cref="InstallDriverCommand"/>, which is
    /// disabled until <see cref="DriverInstallConsent"/> is checked. Never runs silently.
    /// </summary>
    public void RunInstallDriver()
    {
        if (!CanInstallDriver)
        {
            DriverWizardStatus = "Check the consent box before installing the virtual controller driver.";
            IsDriverWizardStatusError = true;
            return;
        }

        DriverWizardStatus = "Installing the HIDMaestro virtual controller driver. Confirm the administrator prompt...";
        IsDriverWizardStatusError = false;
        _setStatus("Installing the virtual controller driver. Confirm the administrator prompt...", false);
        try
        {
            var installerSucceeded = _installDriver();
            _host.RefreshVirtualControllerDriverState();
            if (_host.IsVirtualControllerDriverInstalled)
            {
                DriverInstallConsent = false;
                DriverWizardStatus = "Driver installed. The virtual controller driver is ready; explicit consent was reset.";
                IsDriverWizardStatusError = false;
                _setStatus("Virtual controller driver installed. You can start emulation now.", false);
            }
            else
            {
                DriverWizardStatus = installerSucceeded
                    ? "The installer finished but the virtual controller driver is still not available. Run Bread as administrator and retry."
                    : "Driver installation was cancelled or failed. No driver was installed.";
                IsDriverWizardStatusError = true;
                _setStatus(DriverWizardStatus, true);
            }
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            DriverWizardStatus = $"Driver installation failed: {exception.Message}";
            IsDriverWizardStatusError = true;
            _setStatus(DriverWizardStatus, true);
        }

        RefreshState();
        _notifyHostChanged?.Invoke();
    }

    /// <summary>Re-reads channel and startup-check preferences after Settings are saved.</summary>
    public void RefreshSettings()
    {
        if (_disposed)
        {
            return;
        }

        EffectiveChannel = UpdateChannels.ParseOrDefault(_settingsService.Current.Update.Channel);
        OnPropertyChanged(nameof(CheckOnStartupEnabled));
        OnPropertyChanged(nameof(CheckOnStartupText));
    }

    /// <summary>
    /// Checks the feed for the effective channel and updates the Updates card. Network and
    /// parse failures become a failed <see cref="UpdateCheckResult"/> and are shown inline.
    /// </summary>
    public async Task<UpdateCheckResult?> CheckForUpdatesAsync(string? feedUrl = null, CancellationToken cancellationToken = default)
    {
        if (_disposed || IsBusy)
        {
            return null;
        }

        IsChecking = true;
        UpdateStatus = $"Checking the {UpdateChannels.ToName(EffectiveChannel)} channel...";
        IsUpdateStatusError = false;
        UpdateCheckResult result;
        try
        {
            result = await _updateService
                .CheckForUpdatesAsync(CurrentSemanticVersion(), EffectiveChannel, feedUrl, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            result = new UpdateCheckResult(
                UpdateCheckStatus.Failed,
                CurrentSemanticVersion(),
                EffectiveChannel,
                null,
                $"Update check failed: {exception.Message}",
                DateTimeOffset.UtcNow);
        }
        finally
        {
            IsChecking = false;
        }

        ApplyCheckResult(result);
        return result;
    }

    /// <summary>
    /// Applies a check result to the page state. Also used by <see cref="MainViewModel"/> after
    /// the startup update check so the notification and this page agree.
    /// </summary>
    public void ApplyCheckResult(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_disposed)
        {
            return;
        }

        LastCheckResult = result;
        UpdateStatus = result.Message;
        IsUpdateStatusError = !result.Success;
        DeleteDownloadProgress();
        if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Latest is { } latest)
        {
            _latestRelease = latest;
            _latestAsset = ReleaseSelector.SelectPackageAsset(latest, ReleaseSelector.WinX64);
            UpdateAvailable = true;
        }
        else
        {
            UpdateAvailable = false;
            if (result.Latest is { } upToDate)
            {
                _latestRelease = upToDate;
                _latestAsset = null;
            }
            else
            {
                _latestRelease = null;
                _latestAsset = null;
            }
        }

        OnPropertyChanged(nameof(LastCheckResult));
        OnPropertyChanged(nameof(LatestVersionText));
        OnPropertyChanged(nameof(ReleaseNotesText));
        OnPropertyChanged(nameof(HasReleaseNotes));
        OnPropertyChanged(nameof(ReleaseDetailsText));
        OnPropertyChanged(nameof(PackageDetailsText));
        OnPropertyChanged(nameof(ReleaseUrl));
        RaiseDerivedState();
    }

    /// <summary>
    /// Downloads the selected package with a SHA-256 check, Authenticode-verifies the extracted
    /// Bread.exe, then installs or upgrades it into the install directory. Configuration is
    /// never touched. Requires <see cref="CanInstallUpdate"/>.
    /// </summary>
    public async Task<DownloadVerificationResult?> DownloadAndInstallUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !CanInstallUpdate || _latestRelease is null || _latestAsset is null)
        {
            UpdateStatus = IsBusy
                ? "An installation or update operation is already running."
                : "No downloadable package is available for the current channel; check for updates first.";
            IsUpdateStatusError = true;
            return null;
        }

        var release = _latestRelease;
        var asset = _latestAsset;
        var allowUnsigned = AllowUnsignedPackage;
        var safeName = Path.GetFileName(asset.Name);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = $"Bread-{release.Version}-win-x64.zip";
        }

        var destination = Path.Combine(_downloadDirectory, safeName);
        IsDownloading = true;
        DownloadProgress = 0;
        UpdateStatus = $"Downloading {asset.Name} for Bread {release.Version}...";
        IsUpdateStatusError = false;
        DownloadVerificationResult? download = null;
        try
        {
            download = await _updateService
                .DownloadPackageAsync(
                    release,
                    asset,
                    destination,
                    new InlineProgress(percent => DownloadProgress = Math.Clamp(percent, 0, 1) * 100),
                    allowUnsigned,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(true);
            if (!download.Success)
            {
                DownloadProgress = 0;
                UpdateStatus = download.Message;
                IsUpdateStatusError = true;
                return download;
            }

            DownloadProgress = 100;
            UpdateStatus = $"{download.Message} Installing...";
            var install = _installation.InstallFromPackage(
                download.FilePath!,
                download.Sha256,
                release.Channel,
                release.Version,
                release.Notes,
                release.ReleaseUrl,
                allowUnsigned);
            UpdateStatus = install.Success
                ? $"{install.Message} {download.Message}"
                : $"Package was downloaded and verified but installation failed: {install.Message}";
            IsUpdateStatusError = !install.Success;
            _setStatus(install.Message, !install.Success);
            if (install.Success)
            {
                UpdateAvailable = false;
            }

            RefreshState();
            _notifyHostChanged?.Invoke();
            return download;
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            UpdateStatus = $"Update failed: {exception.Message}";
            IsUpdateStatusError = true;
            return download;
        }
        finally
        {
            IsDownloading = false;
            OnPropertyChanged(nameof(DownloadProgressText));
            RaiseDerivedState();
        }
    }

    /// <summary>Restores the previous version saved by the last upgrade, then refreshes state.</summary>
    public void RunRollback()
    {
        if (!CanRollback)
        {
            InstallationStatus = HasRollback
                ? "Wait for the running operation to finish before rolling back."
                : "No rollback copy is available.";
            IsInstallationStatusError = true;
            return;
        }

        var result = _installation.Rollback();
        InstallationStatus = result.Success
            ? result.Message + " Configuration was preserved."
            : result.Message;
        IsInstallationStatusError = !result.Success;
        _setStatus(InstallationStatus, !result.Success);
        RefreshState();
        _notifyHostChanged?.Invoke();
    }

    /// <summary>
    /// Removes every program file recorded in the manifest and the install metadata, leaving
    /// the configuration directory untouched. Requires <see cref="UninstallConsent"/>.
    /// </summary>
    public void RunUninstall()
    {
        if (!CanUninstall)
        {
            InstallationStatus = IsBusy
                ? "Wait for the running operation to finish before uninstalling."
                : !IsInstalled
                    ? "No managed installation was found to uninstall."
                    : "Check the uninstall confirmation box first.";
            IsInstallationStatusError = true;
            return;
        }

        var result = _installation.Uninstall();
        InstallationStatus = result.Success
            ? result.Message
            : result.Message + (result.Problems.Count > 0
                ? Environment.NewLine + string.Join(Environment.NewLine, result.Problems.Select(problem => "- " + problem))
                : string.Empty);
        IsInstallationStatusError = !result.Success;
        if (result.Success)
        {
            UninstallConsent = false;
        }

        _setStatus(InstallationStatus, !result.Success);
        RefreshState();
        _notifyHostChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsService.Changed -= OnSettingsChanged;
        GC.SuppressFinalize(this);
    }

    private SemanticVersion CurrentSemanticVersion()
    {
        var text = CurrentVersionText;
        var plus = text.IndexOf('+');
        if (plus >= 0)
        {
            text = text[..plus];
        }

        return SemanticVersion.TryParse(text, out var parsed) ? parsed : SemanticVersion.Parse("0.0.0");
    }

    private void DeleteDownloadProgress()
    {
        if (DownloadProgress != 0)
        {
            DownloadProgress = 0;
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => RefreshSettings();

    private void RaiseDerivedState()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanInstallDriver));
        OnPropertyChanged(nameof(CanInstallUpdate));
        OnPropertyChanged(nameof(CanRollback));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(DriverStateText));
        OnPropertyChanged(nameof(DownloadProgressText));
        RefreshCommand.RaiseCanExecuteChanged();
        VerifyInstallationCommand.RaiseCanExecuteChanged();
        InstallDriverCommand.RaiseCanExecuteChanged();
        CheckForUpdatesCommand.RaiseCanExecuteChanged();
        DownloadAndInstallUpdateCommand.RaiseCanExecuteChanged();
        RollbackCommand.RaiseCanExecuteChanged();
        UninstallCommand.RaiseCanExecuteChanged();
    }

    private sealed class InlineProgress : IProgress<double>
    {
        private readonly Action<double> _report;

        public InlineProgress(Action<double> report) => _report = report;

        public void Report(double value) => _report(value);
    }
}

namespace Bread.Application.Installation;

using System.Runtime.InteropServices;
using System.Text.Json;
using Bread.Core.Distribution;

/// <summary>Severity of one dependency or environment check.</summary>
public enum DependencyStatus
{
    Ok,
    Warning,
    Missing,
}

/// <summary>One named dependency or environment check result.</summary>
public sealed record DependencyCheck(string Name, DependencyStatus Status, string Detail)
{
    public string StatusText => Status switch
    {
        DependencyStatus.Ok => "OK",
        DependencyStatus.Warning => "Warning",
        _ => "Missing",
    };
}

/// <summary>Result of validating the host environment and the current installation.</summary>
public sealed record DependencyValidationResult(IReadOnlyList<DependencyCheck> Checks, DateTimeOffset CheckedUtc)
{
    public int OkCount => Checks.Count(check => check.Status == DependencyStatus.Ok);

    public int WarningCount => Checks.Count(check => check.Status == DependencyStatus.Warning);

    public int MissingCount => Checks.Count(check => check.Status == DependencyStatus.Missing);

    public bool IsReady => MissingCount == 0;

    public string Summary =>
        $"{Checks.Count} check(s): {OkCount} ok, {WarningCount} warning, {MissingCount} missing.";
}

/// <summary>Snapshot of what is installed under the install directory.</summary>
public sealed record InstallationState(
    string InstallDirectory,
    string ConfigDirectory,
    bool IsInstalled,
    InstallManifest? Manifest,
    bool RunningFromInstallDirectory,
    bool HasRollback,
    string? PreviousVersion,
    string? Error);

/// <summary>Outcome of install, upgrade or rollback.</summary>
public sealed record InstallOperationResult(bool Success, string Message, InstallManifest? Manifest = null)
{
    public static InstallOperationResult Fail(string message) => new(false, message);
}

/// <summary>Outcome of checking every manifest file against disk.</summary>
public sealed record InstallationVerificationResult(
    bool Success,
    string Message,
    int VerifiedFiles,
    IReadOnlyList<string> Problems);

/// <summary>Outcome of a clean uninstall.</summary>
public sealed record UninstallResult(
    bool Success,
    string Message,
    int FilesRemoved,
    IReadOnlyList<string> Problems,
    bool ConfigPreserved,
    string ConfigDirectory);

/// <summary>
/// Installs, upgrades, rolls back, verifies and cleanly uninstalls Bread's program files.
/// The install directory holds only packaged program files plus an install manifest,
/// history and a single-level rollback copy; user configuration under the data directory is
/// never written by install/upgrade/rollback and is always preserved by uninstall.
/// Packages must pass SHA-256 verification when a digest is supplied, extract safely and
/// carry an Authenticode-verified <c>Bread.exe</c> unless explicitly allowed otherwise.
/// </summary>
public sealed class InstallationService
{
    private const string RollbackHistoryDetail = "Restored the previous version from the rollback copy.";

    private readonly InstallStateStore _store;
    private readonly string _configDirectory;
    private readonly ISignatureVerifier _signatureVerifier;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<string?> _processPath;

    public InstallationService(
        string? installDirectory = null,
        string? configDirectory = null,
        ISignatureVerifier? signatureVerifier = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<string?>? processPath = null)
    {
        var resolvedInstall = Path.GetFullPath(installDirectory ?? DefaultInstallDirectory);
        _configDirectory = Path.GetFullPath(configDirectory ?? DefaultConfigDirectory);
        if (IsSameOrAncestor(resolvedInstall, _configDirectory))
        {
            throw new ArgumentException(
                "The install directory must not be the configuration directory or one of its ancestors.",
                nameof(installDirectory));
        }

        _store = new InstallStateStore(resolvedInstall);
        _signatureVerifier = signatureVerifier ?? new AuthenticodeVerifier();
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _processPath = processPath ?? (() => Environment.ProcessPath);
    }

    /// <summary>Default per-user program directory: <c>%LocalAppData%\Programs\Bread</c>.</summary>
    public static string DefaultInstallDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs",
        "Bread");

    /// <summary>Default configuration/data directory: <c>%LocalAppData%\Bread</c>.</summary>
    public static string DefaultConfigDirectory => BreadHostOptions.DefaultDataDirectory;

    public InstallationState Inspect()
    {
        var manifest = _store.TryLoadManifest(out var error);
        var processPath = _processPath();
        var runningFromInstall = !string.IsNullOrWhiteSpace(processPath)
            && IsSameOrAncestor(_store.InstallDirectory, Path.GetFullPath(processPath!));
        var hasRollback = manifest is not null
            && !string.IsNullOrWhiteSpace(manifest.PreviousVersion)
            && _store.HasRollbackAssets;
        return new InstallationState(
            _store.InstallDirectory,
            _configDirectory,
            manifest is not null,
            manifest,
            runningFromInstall,
            hasRollback,
            hasRollback ? manifest!.PreviousVersion : null,
            error);
    }

    /// <summary>Returns the bounded install/upgrade/rollback history stored beside the manifest.</summary>
    public IReadOnlyList<InstallHistoryEntry> InspectHistory() => _store.LoadHistory();

    /// <summary>Verifies the manifest, then every recorded file's existence, size and SHA-256 digest.</summary>
    public InstallationVerificationResult VerifyInstallation()
    {
        var manifest = _store.TryLoadManifest(out var error);
        if (manifest is null)
        {
            var problem = error ?? $"No installation manifest was found in '{_store.InstallDirectory}'.";
            return new InstallationVerificationResult(false, problem, 0, new[] { problem });
        }

        var problems = new List<string>();
        var verified = 0;
        foreach (var file in manifest.Files)
        {
            var relative = InstallStateStore.NormalizeRelativePath(file.RelativePath);
            if (relative is null)
            {
                problems.Add($"Unsafe manifest path '{file.RelativePath}'.");
                continue;
            }

            var fullPath = InstallStateStore.ResolveRelativePath(_store.InstallDirectory, relative);
            if (!File.Exists(fullPath))
            {
                problems.Add($"Missing file: {relative}");
                continue;
            }

            long length;
            try
            {
                length = new FileInfo(fullPath).Length;
                if (length != file.SizeBytes)
                {
                    problems.Add($"Size mismatch: {relative}");
                    continue;
                }

                var actual = PackageIntegrity.ComputeFileSha256(fullPath);
                if (!PackageIntegrity.FixedTimeEqualsSha256(file.Sha256, actual))
                {
                    problems.Add($"Hash mismatch: {relative}");
                    continue;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Could not read {relative}: {exception.Message}");
                continue;
            }

            verified++;
        }

        if (problems.Count == 0)
        {
            return new InstallationVerificationResult(
                true,
                $"Installation verified: {verified} file(s) match the manifest for Bread {manifest.Version}.",
                verified,
                Array.Empty<string>());
        }

        return new InstallationVerificationResult(
            false,
            $"Installation verification failed: {problems.Count} problem(s) found for Bread {manifest.Version}.",
            verified,
            problems);
    }

    /// <summary>
    /// Validates the environment, configuration directory, install directory, packaged runtime
    /// and virtual-controller driver state. Driver state is reported as a warning, never a
    /// missing dependency, because emulation-specific installation requires explicit consent.
    /// </summary>
    public DependencyValidationResult ValidateDependencies(bool driverInstalled)
    {
        var checks = new List<DependencyCheck>();
        var processPath = _processPath();

        if (!OperatingSystem.IsWindows())
        {
            checks.Add(new DependencyCheck("Operating system", DependencyStatus.Missing, "Windows 11 is required."));
        }
        else if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            checks.Add(new DependencyCheck(
                "Operating system",
                DependencyStatus.Ok,
                $"Windows 11 (build {Environment.OSVersion.Version.Build})."));
        }
        else
        {
            checks.Add(new DependencyCheck(
                "Operating system",
                DependencyStatus.Warning,
                $"Windows build {Environment.OSVersion.Version.Build}; Windows 11 is recommended."));
        }

        var architecture = RuntimeInformation.ProcessArchitecture;
        checks.Add(architecture is Architecture.X64 or Architecture.Arm64
            ? new DependencyCheck("Process architecture", DependencyStatus.Ok, $"{architecture} process on {RuntimeInformation.OSArchitecture} Windows.")
            : new DependencyCheck("Process architecture", DependencyStatus.Warning, $"{architecture} is not a supported release architecture (x64 or Arm64)."));

        var framework = RuntimeInformation.FrameworkDescription;
        checks.Add(Environment.Version.Major >= 10
            ? new DependencyCheck(".NET runtime", DependencyStatus.Ok, $"{framework} ({Environment.Version}).")
            : new DependencyCheck(".NET runtime", DependencyStatus.Warning, $"{framework}; Bread targets .NET 10."));

        var configParent = Path.GetDirectoryName(_configDirectory);
        if (Directory.Exists(_configDirectory))
        {
            checks.Add(new DependencyCheck("Configuration directory", DependencyStatus.Ok, $"{_configDirectory} exists; configuration is preserved by uninstall."));
        }
        else if (!string.IsNullOrEmpty(configParent) && Directory.Exists(configParent))
        {
            checks.Add(new DependencyCheck("Configuration directory", DependencyStatus.Ok, $"{_configDirectory} is created on first settings save."));
        }
        else
        {
            checks.Add(new DependencyCheck("Configuration directory", DependencyStatus.Warning, $"Parent of {_configDirectory} does not exist yet."));
        }

        var manifest = _store.TryLoadManifest(out var manifestError);
        if (manifest is null && manifestError is not null)
        {
            checks.Add(new DependencyCheck("Installation manifest", DependencyStatus.Missing, manifestError));
        }
        else if (manifest is null)
        {
            checks.Add(new DependencyCheck(
                "Installation",
                DependencyStatus.Ok,
                Directory.Exists(_store.InstallDirectory) && Directory.EnumerateFileSystemEntries(_store.InstallDirectory).Any()
                    ? $"No manifest in {_store.InstallDirectory}; the directory is not managed by the installer."
                    : $"Not installed in {_store.InstallDirectory}; running the launched build{(string.IsNullOrWhiteSpace(processPath) ? string.Empty : $" ({processPath})")}."));
        }
        else
        {
            var executable = Path.Combine(_store.InstallDirectory, PackageExtractor.RequiredExecutable);
            if (File.Exists(executable))
            {
                checks.Add(new DependencyCheck(
                    "Installation",
                    DependencyStatus.Ok,
                    $"Bread {manifest.Version} ({manifest.Channel}) is installed in {_store.InstallDirectory} with {manifest.Files.Count} manifest file(s)."));
            }
            else
            {
                checks.Add(new DependencyCheck(
                    "Installation",
                    DependencyStatus.Missing,
                    $"Manifest for Bread {manifest.Version} exists but {PackageExtractor.RequiredExecutable} is missing; reinstall or upgrade."));
            }
        }

        var hidMaestro = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "HIDMaestro.Core.dll"),
            Path.Combine(_store.InstallDirectory, "HIDMaestro.Core.dll"),
        }.Any(File.Exists);
        checks.Add(hidMaestro
            ? new DependencyCheck("HIDMaestro runtime", DependencyStatus.Ok, "HIDMaestro.Core.dll is present in the application files.")
            : new DependencyCheck("HIDMaestro runtime", DependencyStatus.Missing, "HIDMaestro.Core.dll is missing from the application files."));

        checks.Add(driverInstalled
            ? new DependencyCheck("Virtual controller driver", DependencyStatus.Ok, "The HIDMaestro virtual controller driver is installed.")
            : new DependencyCheck(
                "Virtual controller driver",
                DependencyStatus.Warning,
                "Not installed. Emulation needs it once; installation requires explicit consent and administrator approval."));

        checks.Add(File.Exists(Path.Combine(AppContext.BaseDirectory, "Bread.Launcher.exe"))
            ? new DependencyCheck("Installer/uninstaller helper", DependencyStatus.Ok, "Bread.Launcher.exe is available beside the application.")
            : new DependencyCheck(
                "Installer/uninstaller helper",
                DependencyStatus.Warning,
                "Bread.Launcher.exe was not found beside the running executable; install and uninstall still work from the Install & Update page."));

        return new DependencyValidationResult(checks, _utcNow());
    }

    /// <summary>Verifies the Authenticode signature of an arbitrary file with the configured verifier.</summary>
    public SignatureVerificationResult VerifySignature(string filePath) => _signatureVerifier.Verify(filePath);

    /// <summary>
    /// Installs a zip package into the install directory, or upgrades an existing managed
    /// installation. An existing version is copied to <c>.rollback/previous</c> before its
    /// files are replaced, enabling <see cref="Rollback"/>; configuration is never touched.
    /// </summary>
    public InstallOperationResult InstallFromPackage(
        string packagePath,
        string? expectedSha256,
        UpdateChannel channel,
        SemanticVersion version,
        string releaseNotes = "",
        string releaseUrl = "",
        bool allowUnsigned = false)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            return InstallOperationResult.Fail("Package path is empty.");
        }

        ArgumentNullException.ThrowIfNull(version);
        if (channel == UpdateChannel.Stable && version.IsPrerelease)
        {
            return InstallOperationResult.Fail(
                $"Prerelease version {version} cannot be installed on the Stable channel.");
        }

        string fullPackage;
        try
        {
            fullPackage = Path.GetFullPath(packagePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return InstallOperationResult.Fail($"Package path is invalid: {exception.Message}");
        }

        if (!File.Exists(fullPackage))
        {
            return InstallOperationResult.Fail($"Package '{fullPackage}' does not exist.");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            if (!PackageIntegrity.IsValidSha256(expectedSha256))
            {
                return InstallOperationResult.Fail("Expected SHA-256 digest is not a valid 64-character hex value.");
            }

            if (!PackageIntegrity.VerifyFileSha256(fullPackage, expectedSha256))
            {
                return InstallOperationResult.Fail("Package SHA-256 does not match the expected digest; installation refused.");
            }
        }

        var existing = _store.TryLoadManifest(out var manifestError);
        if (existing is null && manifestError is not null)
        {
            return InstallOperationResult.Fail($"Existing installation manifest could not be read: {manifestError}");
        }

        if (existing is null && Directory.Exists(_store.InstallDirectory)
            && Directory.EnumerateFileSystemEntries(_store.InstallDirectory).Any())
        {
            return InstallOperationResult.Fail(
                $"Install directory '{_store.InstallDirectory}' already contains files but no installation manifest; choose an empty directory.");
        }

        var parent = Path.GetDirectoryName(_store.InstallDirectory)
            ?? throw new InvalidOperationException("Install directory has no parent.");
        var staging = Path.Combine(parent, ".bread-staging-" + Guid.NewGuid().ToString("N"));
        InstallOperationResult result;
        try
        {
            Directory.CreateDirectory(parent);
            var extraction = PackageExtractor.Extract(fullPackage, staging);
            if (!extraction.Success || extraction.ExtractedRoot is null)
            {
                return InstallOperationResult.Fail(extraction.Error ?? "Package could not be extracted.");
            }

            var extractedRoot = extraction.ExtractedRoot;
            if (ContainsInstallMetadata(extractedRoot))
            {
                return InstallOperationResult.Fail(
                    "Package must not contain install-manifest.json, install-history.json or .rollback entries.");
            }

            var extractedExecutable = Path.Combine(extractedRoot, PackageExtractor.RequiredExecutable);
            var signature = _signatureVerifier.Verify(extractedExecutable);
            if (signature.Status != SignatureStatus.Verified && !(signature.Status == SignatureStatus.NotSigned && allowUnsigned))
            {
                return InstallOperationResult.Fail(
                    $"Package {PackageExtractor.RequiredExecutable} signature verification failed ({signature.StatusText}): {signature.Detail}");
            }

            result = ApplyPackage(
                existing,
                extractedRoot,
                version,
                channel,
                releaseNotes,
                releaseUrl,
                allowUnsigned);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            result = InstallOperationResult.Fail($"Installation failed: {exception.Message}");
        }
        finally
        {
            PackageExtractor.TryDeleteDirectory(staging);
        }

        return result;
    }

    /// <summary>Upgrades a managed installation; refuses when no installation manifest exists.</summary>
    public InstallOperationResult UpgradeFromPackage(
        string packagePath,
        string? expectedSha256,
        UpdateChannel channel,
        SemanticVersion version,
        string releaseNotes = "",
        string releaseUrl = "",
        bool allowUnsigned = false)
    {
        var existing = _store.TryLoadManifest(out var manifestError);
        if (existing is null)
        {
            return InstallOperationResult.Fail(
                manifestError ?? $"No installation manifest was found in '{_store.InstallDirectory}'; install instead of upgrading.");
        }

        return InstallFromPackage(
            packagePath,
            expectedSha256,
            channel,
            version,
            releaseNotes,
            releaseUrl,
            allowUnsigned);
    }

    /// <summary>Restores the previous version saved under <c>.rollback</c> by the last install or upgrade.</summary>
    public InstallOperationResult Rollback()
    {
        var current = _store.TryLoadManifest(out var error);
        if (current is null)
        {
            return InstallOperationResult.Fail(error ?? $"No installation manifest was found in '{_store.InstallDirectory}'.");
        }

        if (string.IsNullOrWhiteSpace(current.PreviousVersion))
        {
            return InstallOperationResult.Fail("No previous version is available to roll back to.");
        }

        if (!_store.HasRollbackAssets)
        {
            return InstallOperationResult.Fail("Rollback data for the previous version is missing.");
        }

        var previous = _store.TryLoadPreviousManifest(out var previousError);
        if (previous is null)
        {
            return InstallOperationResult.Fail(previousError ?? "Rollback manifest could not be read.");
        }

        if (!string.Equals(previous.Version, current.PreviousVersion, StringComparison.Ordinal))
        {
            return InstallOperationResult.Fail(
                $"Rollback manifest version {previous.Version} does not match the recorded previous version {current.PreviousVersion}.");
        }

        try
        {
            previous.InstallDirectory = _store.InstallDirectory;
            CopyDirectory(_store.RollbackPreviousDirectory, _store.InstallDirectory);
            var previousPaths = new HashSet<string>(
                previous.Files.Select(file => file.RelativePath),
                StringComparer.OrdinalIgnoreCase);
            foreach (var file in current.Files)
            {
                if (previousPaths.Contains(file.RelativePath))
                {
                    continue;
                }

                var fullPath = InstallStateStore.ResolveRelativePath(_store.InstallDirectory, file.RelativePath);
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }

            PruneEmptyDirectories(_store.InstallDirectory, keepRoot: true, skipDirectoryName: InstallStateStore.RollbackDirectoryName);
            _store.SaveManifest(previous);
            _store.AppendHistory(new InstallHistoryEntry(
                _utcNow(),
                InstallActions.Rollback,
                current.Version,
                previous.Version,
                previous.Channel,
                RollbackHistoryDetail));
            PackageExtractor.TryDeleteDirectory(_store.RollbackDirectory);
            return new InstallOperationResult(
                true,
                $"Rolled back Bread from {current.Version} to {previous.Version} ({previous.Channel}).",
                previous);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return InstallOperationResult.Fail(
                $"Rollback to {previous.Version} failed: {exception.Message} Close running Bread instances and retry, or reinstall.");
        }
    }

    /// <summary>
    /// Removes every program file recorded in the manifest, the rollback copy, the manifest
    /// and history, then removes the install directory when empty. Configuration under the
    /// config directory is preserved untouched. Files that cannot be removed (for example a
    /// running executable) fail the operation so the manifest survives for a retry.
    /// </summary>
    public UninstallResult Uninstall()
    {
        var manifest = _store.TryLoadManifest(out var error);
        if (manifest is null)
        {
            var message = error ?? $"No installation manifest was found in '{_store.InstallDirectory}'; nothing was removed.";
            return new UninstallResult(false, message, 0, new[] { message }, ConfigPreserved: true, _configDirectory);
        }

        var problems = new List<string>();
        var removed = 0;
        foreach (var file in manifest.Files)
        {
            string fullPath;
            try
            {
                fullPath = InstallStateStore.ResolveRelativePath(_store.InstallDirectory, file.RelativePath);
            }
            catch (InvalidDataException exception)
            {
                problems.Add(exception.Message);
                continue;
            }

            if (!File.Exists(fullPath))
            {
                continue;
            }

            try
            {
                File.SetAttributes(fullPath, FileAttributes.Normal);
                File.Delete(fullPath);
                removed++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Could not remove {file.RelativePath}: {exception.Message}");
            }
        }

        if (problems.Count > 0)
        {
            return new UninstallResult(
                false,
                $"Uninstall could not remove {problems.Count} file(s). Close Bread and any other process using the installation, then retry.",
                removed,
                problems,
                ConfigPreserved: true,
                _configDirectory);
        }

        try
        {
            if (Directory.Exists(_store.RollbackDirectory))
            {
                Directory.Delete(_store.RollbackDirectory, recursive: true);
            }

            PruneEmptyDirectories(_store.InstallDirectory, keepRoot: true, skipDirectoryName: null);
            _store.DeleteManifest();
            _store.DeleteHistory();
            if (Directory.Exists(_store.InstallDirectory)
                && !Directory.EnumerateFileSystemEntries(_store.InstallDirectory).Any())
            {
                Directory.Delete(_store.InstallDirectory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problems.Add(exception.Message);
            return new UninstallResult(
                false,
                $"Uninstall removed the program files but could not finish cleanup: {exception.Message}",
                removed,
                problems,
                ConfigPreserved: true,
                _configDirectory);
        }

        return new UninstallResult(
            true,
            $"Uninstalled Bread from {_store.InstallDirectory} ({removed} file(s) removed). Configuration in {_configDirectory} was preserved.",
            removed,
            Array.Empty<string>(),
            ConfigPreserved: true,
            _configDirectory);
    }

    private InstallOperationResult ApplyPackage(
        InstallManifest? existing,
        string extractedRoot,
        SemanticVersion version,
        UpdateChannel channel,
        string releaseNotes,
        string releaseUrl,
        bool allowUnsigned)
    {
        var installDirectory = _store.InstallDirectory;
        var channelName = UpdateChannels.ToName(channel);
        var newManifest = new InstallManifest
        {
            Version = version.ToString(),
            Channel = channelName,
            InstallDirectory = installDirectory,
            PreviousVersion = existing?.Version,
            InstalledUtc = _utcNow(),
            ReleaseNotes = releaseNotes ?? string.Empty,
            ReleaseUrl = releaseUrl ?? string.Empty,
            Files = BuildFileList(extractedRoot),
        };

        var validation = InstallStateStore.ValidateManifest(newManifest);
        if (validation is not null)
        {
            return InstallOperationResult.Fail($"Package produced an invalid install manifest: {validation}");
        }

        var backupCreated = false;
        var oldFilesRemoved = false;
        try
        {
            if (existing is not null)
            {
                Directory.CreateDirectory(installDirectory);
                CreateRollbackCopy(existing);
                backupCreated = true;
                foreach (var file in existing.Files)
                {
                    var fullPath = InstallStateStore.ResolveRelativePath(installDirectory, file.RelativePath);
                    if (File.Exists(fullPath))
                    {
                        File.Delete(fullPath);
                    }
                }

                oldFilesRemoved = true;
                PruneEmptyDirectories(installDirectory, keepRoot: true, skipDirectoryName: InstallStateStore.RollbackDirectoryName);
            }
            else
            {
                Directory.CreateDirectory(installDirectory);
            }

            CopyDirectory(extractedRoot, installDirectory);
            _store.SaveManifest(newManifest);
            _store.AppendHistory(new InstallHistoryEntry(
                _utcNow(),
                existing is null ? InstallActions.Install : InstallActions.Upgrade,
                existing?.Version,
                version.ToString(),
                channelName,
                existing is null
                    ? $"Installed Bread {version} ({channelName}){(allowUnsigned ? " from a locally built unsigned package" : string.Empty)}."
                    : $"Upgraded Bread from {existing.Version} to {version} ({channelName}); previous version kept for rollback."));
            return new InstallOperationResult(
                true,
                existing is null
                    ? $"Installed Bread {version} ({channelName}) to {installDirectory}."
                    : $"Upgraded Bread from {existing.Version} to {version} ({channelName}). The previous version is available for rollback.",
                newManifest);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            var restored = RestoreAfterFailedApply(existing, backupCreated, oldFilesRemoved);
            var suffix = existing is null
                ? " Partial installation files were removed."
                : restored
                    ? " The previous installation was restored."
                    : " The previous installation could not be fully restored; reinstall it.";
            return InstallOperationResult.Fail($"Installation failed: {exception.Message}.{suffix}");
        }
    }

    private void CreateRollbackCopy(InstallManifest existing)
    {
        PackageExtractor.TryDeleteDirectory(_store.RollbackDirectory);
        Directory.CreateDirectory(_store.RollbackPreviousDirectory);
        foreach (var file in existing.Files)
        {
            var source = InstallStateStore.ResolveRelativePath(_store.InstallDirectory, file.RelativePath);
            if (!File.Exists(source))
            {
                throw new InvalidDataException(
                    $"Current installation is incomplete (missing {file.RelativePath}); reinstall instead of upgrading.");
            }

            var relative = InstallStateStore.NormalizeRelativePath(file.RelativePath)!;
            var target = Path.Combine(
                _store.RollbackPreviousDirectory,
                relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }

        _store.SavePreviousManifest(existing);
    }

    private bool RestoreAfterFailedApply(InstallManifest? existing, bool backupCreated, bool oldFilesRemoved)
    {
        try
        {
            if (existing is null)
            {
                PackageExtractor.TryDeleteDirectory(_store.InstallDirectory);
                return true;
            }

            if (!backupCreated)
            {
                return false;
            }

            // Remove anything the failed package copied into the install directory, then put
            // the backed-up files back and restore the previous manifest.
            if (Directory.Exists(_store.InstallDirectory))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(_store.InstallDirectory))
                {
                    var name = Path.GetFileName(entry);
                    if (string.Equals(name, InstallStateStore.RollbackDirectoryName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Directory.Exists(entry))
                    {
                        Directory.Delete(entry, recursive: true);
                    }
                    else
                    {
                        File.Delete(entry);
                    }
                }
            }

            if (oldFilesRemoved || !File.Exists(_store.ManifestPath))
            {
                CopyDirectory(_store.RollbackPreviousDirectory, _store.InstallDirectory);
                _store.SaveManifest(existing);
            }

            PackageExtractor.TryDeleteDirectory(_store.RollbackDirectory);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static bool ContainsInstallMetadata(string extractedRoot)
    {
        foreach (var name in new[]
                 {
                     InstallStateStore.ManifestFileName,
                     InstallStateStore.HistoryFileName,
                     InstallStateStore.RollbackDirectoryName,
                 })
        {
            if (File.Exists(Path.Combine(extractedRoot, name)) || Directory.Exists(Path.Combine(extractedRoot, name)))
            {
                return true;
            }
        }

        return false;
    }

    private static List<InstalledFile> BuildFileList(string root)
    {
        var files = new List<InstalledFile>();
        foreach (var fullPath in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
            var normalized = InstallStateStore.NormalizeRelativePath(relative)
                ?? throw new InvalidDataException($"Package contains an unsafe path '{relative}'.");
            var info = new FileInfo(fullPath);
            files.Add(new InstalledFile
            {
                RelativePath = normalized,
                Sha256 = PackageIntegrity.ComputeFileSha256(fullPath),
                SizeBytes = info.Length,
            });
        }

        files.Sort((left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        return files;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void PruneEmptyDirectories(string root, bool keepRoot, string? skipDirectoryName)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var directories = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path.Length)
            .ToList();
        foreach (var directory in directories)
        {
            if (skipDirectoryName is not null
                && string.Equals(Path.GetFileName(directory), skipDirectoryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Leftover empty directories are harmless; uninstall will remove the root when empty.
            }
        }

        if (!keepRoot)
        {
            try
            {
                if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                {
                    Directory.Delete(root);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool IsSameOrAncestor(string candidateAncestor, string path)
    {
        var ancestor = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidateAncestor));
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return string.Equals(ancestor, target, StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(ancestor + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

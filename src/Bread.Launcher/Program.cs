namespace Bread.Launcher;

using System.Globalization;
using System.Reflection;
using Bread.Application;
using Bread.Application.Installation;
using Bread.Core.Distribution;

/// <summary>
/// Command-line installer, upgrader, rollback, uninstaller, verifier and update checker.
/// Every subcommand drives the same <see cref="InstallationService"/> and
/// <see cref="UpdateService"/> the Desktop Install &amp; Update page uses; configuration under
/// the config directory is never modified by any command.
/// </summary>
public static class Program
{
    private const string Usage = """
        Bread.Launcher - installer and update helper

        Usage:
          Bread.Launcher install      --package <zip> --version <semver> [options]
          Bread.Launcher upgrade      --package <zip> --version <semver> [options]
          Bread.Launcher rollback     [options]
          Bread.Launcher uninstall    [options]
          Bread.Launcher verify       [options]
          Bread.Launcher check-update [options]

        Options:
          --package <path>            Zip package containing Bread.exe at its root or a single top folder
          --version <semver>          Version of the package (for example 2.1.0 or 2.2.0-preview.1)
          --install-dir <path>        Install directory (default %LocalAppData%\Programs\Bread)
          --config-dir <path>         Configuration directory (default %LocalAppData%\Bread)
          --channel <Stable|Preview>  Release channel (default Stable)
          --sha256 <hex>              Expected package SHA-256; also accepts sha256:<hex>
          --release-notes-file <path> Text file whose contents are stored as release notes
          --release-url <url>         Release page URL stored with the manifest
          --allow-unsigned            Allow a package whose Bread.exe has no Authenticode signature
          --feed-url <url>            Release feed URL for check-update (default GitHub releases API)

        Exit codes: 0 success, 1 failure, 2 invalid arguments.
        """;

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || HasFlag(args, "--help") || HasFlag(args, "-h"))
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        if (!TryParse(args, out var command, out var options, out var parseError))
        {
            Console.Error.WriteLine($"error: {parseError}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage);
            return 2;
        }

        if (!KnownCommand(command))
        {
            Console.Error.WriteLine($"error: unknown command '{command}'.");
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage);
            return 2;
        }

        if (!TryBuildService(options, out var service, out var serviceError))
        {
            Console.Error.WriteLine($"error: {serviceError}");
            return 2;
        }

        return command switch
        {
            "install" => RunInstall(service!, options, upgrade: false),
            "upgrade" => RunInstall(service!, options, upgrade: true),
            "rollback" => RunRollback(service!),
            "uninstall" => RunUninstall(service!),
            "verify" => RunVerify(service!),
            "check-update" => await RunCheckUpdateAsync(options).ConfigureAwait(false),
            _ => 2,
        };
    }

    private static int RunInstall(InstallationService service, OptionSet options, bool upgrade)
    {
        if (!options.TryGet("--package", out var package) || !options.TryGet("--version", out var versionText))
        {
            Console.Error.WriteLine("error: --package and --version are required.");
            return 2;
        }

        if (!SemanticVersion.TryParse(versionText, out var version))
        {
            Console.Error.WriteLine($"error: --version '{versionText}' is not a valid semantic version.");
            return 2;
        }

        var channel = ParseChannel(options, out var channelError);
        if (channelError is not null)
        {
            Console.Error.WriteLine($"error: {channelError}");
            return 2;
        }

        options.TryGet("--sha256", out var sha256);
        options.TryGet("--release-url", out var releaseUrl);
        var notes = string.Empty;
        if (options.TryGet("--release-notes-file", out var notesPath))
        {
            try
            {
                notes = File.ReadAllText(Path.GetFullPath(notesPath));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.Error.WriteLine($"error: release notes file could not be read: {exception.Message}");
                return 2;
            }
        }

        var result = upgrade
            ? service.UpgradeFromPackage(
                package,
                sha256,
                channel,
                version,
                notes,
                releaseUrl ?? string.Empty,
                options.HasFlag("--allow-unsigned"))
            : service.InstallFromPackage(
                package,
                sha256,
                channel,
                version,
                notes,
                releaseUrl ?? string.Empty,
                options.HasFlag("--allow-unsigned"));

        return Report(result.Success, result.Message);
    }

    private static int RunRollback(InstallationService service)
    {
        var result = service.Rollback();
        return Report(result.Success, result.Message);
    }

    private static int RunUninstall(InstallationService service)
    {
        var result = service.Uninstall();
        if (!result.Success)
        {
            Console.Error.WriteLine(result.Message);
            foreach (var problem in result.Problems)
            {
                Console.Error.WriteLine($"  - {problem}");
            }

            return 1;
        }

        Console.WriteLine(result.Message);
        Console.WriteLine($"Configuration preserved: {result.ConfigDirectory}");
        return 0;
    }

    private static int RunVerify(InstallationService service)
    {
        var state = service.Inspect();
        Console.WriteLine($"Install directory: {state.InstallDirectory}");
        Console.WriteLine($"Config directory:  {state.ConfigDirectory}");
        if (state.Manifest is not null)
        {
            Console.WriteLine($"Installed: Bread {state.Manifest.Version} ({state.Manifest.Channel}), {state.Manifest.Files.Count} file(s){((state.HasRollback && state.PreviousVersion is not null) ? $", rollback available to {state.PreviousVersion}" : string.Empty)}");
        }
        else
        {
            Console.WriteLine(state.Error is null
                ? "Installed: no installation manifest (not installed by the installer)."
                : $"Installed: manifest error - {state.Error}");
        }

        var verification = service.VerifyInstallation();
        Console.WriteLine(verification.Message);
        foreach (var problem in verification.Problems)
        {
            Console.Error.WriteLine($"  - {problem}");
        }

        var driverInstalled = TryDetectDriverInstalled();
        var dependencies = service.ValidateDependencies(driverInstalled);
        foreach (var check in dependencies.Checks)
        {
            Console.WriteLine($"  [{check.StatusText}] {check.Name}: {check.Detail}");
        }

        Console.WriteLine(dependencies.Summary);
        return verification.Success && dependencies.IsReady ? 0 : 1;
    }

    private static async Task<int> RunCheckUpdateAsync(OptionSet options)
    {
        var channel = ParseChannel(options, out var channelError);
        if (channelError is not null)
        {
            Console.Error.WriteLine($"error: {channelError}");
            return 2;
        }

        if (!options.HasFlag("--channel"))
        {
            var configDir = options.TryGet("--config-dir", out var configured)
                ? configured
                : InstallationService.DefaultConfigDirectory;
            try
            {
                var settings = AppSettingsLoader.TryLoadUpdateChannel(configDir);
                if (settings is not null)
                {
                    channel = settings.Value;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"warning: persisted settings could not be read; using {UpdateChannels.ToName(channel)}: {exception.Message}");
            }
        }

        options.TryGet("--feed-url", out var feedUrl);
        using var updates = new UpdateService(currentVersion: CurrentVersionText());
        var result = await updates
            .CheckForUpdatesAsync(CurrentVersion(), channel, feedUrl)
            .ConfigureAwait(false);
        Console.WriteLine(result.Message);
        if (result.Latest is { } latest && result.IsUpdateAvailable)
        {
            var asset = ReleaseSelector.SelectPackageAsset(latest, CurrentArchitecture());
            Console.WriteLine($"Release: {latest.Title} ({latest.Version}, {UpdateChannels.ToName(latest.Channel)}, published {latest.PublishedUtc:u})");
            if (asset is not null)
            {
                Console.WriteLine($"Package: {asset.Name} ({asset.SizeBytes} bytes)");
                Console.WriteLine($"URL: {asset.DownloadUrl}");
                if (asset.Sha256.Length > 0)
                {
                    Console.WriteLine($"SHA-256: {asset.Sha256}");
                }
            }
            else
            {
                Console.WriteLine($"No package asset found for {CurrentArchitecture()}; release assets:");
                foreach (var item in latest.Assets)
                {
                    Console.WriteLine($"  - {item.Name} ({item.SizeBytes} bytes) {item.DownloadUrl}");
                }
            }

            if (!string.IsNullOrWhiteSpace(latest.Notes))
            {
                Console.WriteLine();
                Console.WriteLine("Release notes:");
                Console.WriteLine(latest.Notes);
            }
        }

        return result.Success ? 0 : 1;
    }

    private static bool TryBuildService(OptionSet options, out InstallationService? service, out string? error)
    {
        service = null;
        error = null;
        try
        {
            var installDir = options.TryGet("--install-dir", out var install)
                ? install
                : InstallationService.DefaultInstallDirectory;
            var configDir = options.TryGet("--config-dir", out var config)
                ? config
                : InstallationService.DefaultConfigDirectory;
            service = new InstallationService(installDir, configDir);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or PathTooLongException)
        {
            error = exception.Message;
            return false;
        }
    }

    private static UpdateChannel ParseChannel(OptionSet options, out string? error)
    {
        error = null;
        if (!options.TryGet("--channel", out var text))
        {
            return UpdateChannel.Stable;
        }

        if (!UpdateChannels.TryParse(text, out var channel))
        {
            error = $"--channel '{text}' must be Stable or Preview.";
            return UpdateChannel.Stable;
        }

        return channel;
    }

    private static bool TryDetectDriverInstalled()
    {
        try
        {
            using var host = BreadHost.CreateDefault();
            return host.IsVirtualControllerDriverInstalled;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static int Report(bool success, string message)
    {
        if (success)
        {
            Console.WriteLine(message);
            return 0;
        }

        Console.Error.WriteLine(message);
        return 1;
    }

    private static bool KnownCommand(string command) =>
        command is "install" or "upgrade" or "rollback" or "uninstall" or "verify" or "check-update";

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(argument => string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase));

    private static bool TryParse(
        string[] args,
        out string command,
        out OptionSet options,
        out string? error)
    {
        command = args[0].Trim().ToLowerInvariant();
        options = new OptionSet();
        error = null;
        var index = 1;
        while (index < args.Length)
        {
            var token = args[index];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"unexpected argument '{token}'.";
                return false;
            }

            var equals = token.IndexOf('=');
            if (equals > 0)
            {
                var inlineName = token[..equals];
                if (string.Equals(inlineName, "--allow-unsigned", StringComparison.OrdinalIgnoreCase))
                {
                    error = "--allow-unsigned does not take a value.";
                    return false;
                }

                options.Set(inlineName, token[(equals + 1)..]);
                index++;
                continue;
            }

            if (string.Equals(token, "--allow-unsigned", StringComparison.OrdinalIgnoreCase))
            {
                options.Set(token, string.Empty);
                index++;
                continue;
            }

            if (!IsValueOption(token))
            {
                error = $"unknown option '{token}'.";
                return false;
            }

            if (index + 1 >= args.Length)
            {
                error = $"option '{token}' requires a value.";
                return false;
            }

            options.Set(token, args[index + 1]);
            index += 2;
        }

        return true;
    }

    private static bool IsValueOption(string token) =>
        token.ToLowerInvariant() is "--package" or "--version" or "--install-dir" or "--config-dir"
            or "--channel" or "--sha256" or "--release-notes-file" or "--release-url" or "--feed-url";

    private static string CurrentVersionText()
    {
        var assembly = typeof(Program).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "0.0.0" : informational;
    }

    private static SemanticVersion CurrentVersion()
    {
        var text = CurrentVersionText();
        var plus = text.IndexOf('+');
        if (plus >= 0)
        {
            text = text[..plus];
        }

        return SemanticVersion.TryParse(text, out var parsed) ? parsed : SemanticVersion.Parse("0.0.0");
    }

    private static string CurrentArchitecture() =>
        System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64
            ? ReleaseSelector.WinArm64
            : ReleaseSelector.WinX64;

    private sealed class OptionSet
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public void Set(string name, string value) => _values[name] = value;

        public bool HasFlag(string name) => _values.ContainsKey(name);

        public bool TryGet(string name, out string value) =>
            _values.TryGetValue(name, out value!) && !string.IsNullOrWhiteSpace(value);
    }
}

/// <summary>Reads the persisted update channel from the configuration directory without altering it.</summary>
internal static class AppSettingsLoader
{
    public static UpdateChannel? TryLoadUpdateChannel(string configDirectory)
    {
        var path = Path.Combine(Path.GetFullPath(configDirectory), Bread.Core.Settings.SettingsStore.FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
            && document.RootElement.TryGetProperty("update", out var update)
            && update.ValueKind == System.Text.Json.JsonValueKind.Object
            && update.TryGetProperty("channel", out var channel)
            && channel.ValueKind == System.Text.Json.JsonValueKind.String
            && UpdateChannels.TryParse(channel.GetString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }
}

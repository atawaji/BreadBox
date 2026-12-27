namespace Bread.Desktop.Services;

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Bread.Application;

/// <summary>
/// Installs the HIDMaestro virtual-controller driver. The driver needs administrator rights,
/// so the UI process relaunches itself elevated with <see cref="InstallDriverSwitch"/> and
/// waits for that helper instance to finish.
/// </summary>
public static class DriverInstallation
{
    /// <summary>Command-line switch that runs the driver installation helper and exits.</summary>
    public const string InstallDriverSwitch = "--install-driver";

    private const int ErrorCancelled = 1223;

    /// <summary>Returns true when the current process already runs elevated.</summary>
    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Returns true when the command line asks for the driver installation helper.</summary>
    public static bool IsInstallDriverRequest(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Any(arg => string.Equals(arg, InstallDriverSwitch, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Installs the driver in this process (which must be elevated) and returns whether the
    /// driver is installed afterwards.
    /// </summary>
    public static bool InstallInCurrentProcess(BreadHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.InstallVirtualControllerDriver();
        host.RefreshVirtualControllerDriverState();
        return host.IsVirtualControllerDriverInstalled;
    }

    /// <summary>
    /// Installs the driver: directly when this process is already elevated, otherwise through
    /// an elevated helper instance. Returns false when the user cancels the UAC prompt or
    /// installation fails.
    /// </summary>
    public static bool Install(BreadHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (IsElevated())
        {
            host.InstallVirtualControllerDriver();
            return true;
        }

        return InstallElevated();
    }

    /// <summary>
    /// Starts an elevated copy of the application with <see cref="InstallDriverSwitch"/> and
    /// waits for it. Returns false when installation fails.
    /// </summary>
    public static bool InstallElevated()
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The current executable path could not be determined.");
        var arguments = string.Empty;
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assemblyPath = Environment.GetCommandLineArgs().FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(assemblyPath))
            {
                arguments = $"\"{assemblyPath}\" ";
            }
        }

        arguments += InstallDriverSwitch;
        var startInfo = new ProcessStartInfo
        {
            FileName = processPath,
            Arguments = arguments,
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
        };

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The elevated installer process could not be started.");
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
    }
}

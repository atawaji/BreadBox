namespace Bread.Application;

using System.ComponentModel;
using System.Diagnostics;
using Bread.Core.Profiles;
using Microsoft.Extensions.Logging;

/// <summary>
/// Supplies the names of currently running processes so the host can activate a
/// matching <see cref="Bread.Core.Profiles.GameProfile"/>.
/// </summary>
public interface IRunningProcessSource
{
    IReadOnlyList<string> GetRunningProcessNames();
}

/// <summary>
/// Optional richer process source exposing executable paths alongside process names.
/// Sources that only implement <see cref="IRunningProcessSource"/> still work; matching
/// then falls back to process names only.
/// </summary>
public interface IRunningProcessDetailsSource : IRunningProcessSource
{
    IReadOnlyList<RunningProcessInfo> GetRunningProcesses();
}

/// <summary>
/// Default <see cref="IRunningProcessSource"/> enumerating Windows processes.
/// </summary>
public sealed class RunningProcessSource : IRunningProcessDetailsSource
{
    private readonly ILogger<RunningProcessSource>? _logger;

    public RunningProcessSource(ILogger<RunningProcessSource>? logger = null)
    {
        _logger = logger;
    }

    public IReadOnlyList<string> GetRunningProcessNames() =>
        GetRunningProcesses().Select(process => process.Name).ToList();

    public IReadOnlyList<RunningProcessInfo> GetRunningProcesses()
    {
        var processes = new List<RunningProcessInfo>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var name = process.ProcessName;
                string? executablePath = null;
                try
                {
                    executablePath = process.MainModule?.FileName;
                }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
                {
                    // Elevated or protected processes deny module access; name matching still applies.
                    _logger?.LogDebug(exception, "Could not read the executable path of {Process}", name);
                }

                processes.Add(new RunningProcessInfo(process.Id, name, executablePath));
            }
            catch (InvalidOperationException)
            {
                // The process exited between enumeration and reading its name.
            }
            catch (Win32Exception exception)
            {
                _logger?.LogDebug(exception, "Could not read the name of a running process");
            }
            finally
            {
                process.Dispose();
            }
        }

        return processes;
    }
}

namespace Bread.Application;

using System.ComponentModel;
using System.Diagnostics;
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
/// Default <see cref="IRunningProcessSource"/> enumerating Windows processes.
/// </summary>
public sealed class RunningProcessSource : IRunningProcessSource
{
    private readonly ILogger<RunningProcessSource>? _logger;

    public RunningProcessSource(ILogger<RunningProcessSource>? logger = null)
    {
        _logger = logger;
    }

    public IReadOnlyList<string> GetRunningProcessNames()
    {
        var names = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                names.Add(process.ProcessName);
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

        return names;
    }
}

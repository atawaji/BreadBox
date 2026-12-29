namespace Bread.Desktop.Services;

using System.IO;
using Microsoft.Win32;

/// <summary>Per-user Windows startup registration used by the General settings category.</summary>
public interface IStartupRegistration
{
    bool IsEnabled();

    bool SetEnabled(bool enabled, out string? error);
}

/// <summary>
/// Registers Bread under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> for the
/// current user. No administrator rights are needed and no machine-wide keys are touched.
/// </summary>
public sealed class RegistryStartupRegistration : IStartupRegistration
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Bread";

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public bool SetEnabled(bool enabled, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                error = "The per-user startup registry key could not be opened.";
                return false;
            }

            if (enabled)
            {
                key.SetValue(ValueName, BuildCommandLine(), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            error = exception.Message;
            return false;
        }
    }

    /// <summary>Builds the quoted command Windows should launch at sign-in.</summary>
    public static string BuildCommandLine()
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The current executable path could not be determined.");
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assemblyPath = Environment.GetCommandLineArgs().FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(assemblyPath))
            {
                return $"\"{processPath}\" \"{assemblyPath}\"";
            }
        }

        return $"\"{processPath}\"";
    }
}

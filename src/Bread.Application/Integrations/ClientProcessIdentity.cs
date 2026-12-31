namespace Bread.Application.Integrations;

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

/// <summary>
/// Resolves the executable identity of the process on the client end of a local named pipe
/// (server side). Every failure returns null so the bridge can fail closed with
/// <c>identity-unavailable</c>; nothing here throws to the caller.
/// </summary>
internal static class ClientProcessIdentity
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int MaxImagePathChars = 32768;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        SafeProcessHandle process,
        uint flags,
        [Out] StringBuilder exeName,
        ref uint size);

    /// <summary>
    /// Resolves the identity of the process connected to <paramref name="pipe"/>. On success
    /// <paramref name="processHandle"/> holds the opened process handle, which pins the process
    /// object so the pid cannot be recycled while the caller keeps it; the caller owns and must
    /// dispose it. Returns null (and leaves <paramref name="processHandle"/> null) on any failure.
    /// </summary>
    public static IntegrationClientIdentity? TryResolve(
        SafePipeHandle pipe,
        out SafeProcessHandle? processHandle,
        out string? error)
    {
        processHandle = null;
        error = null;
        try
        {
            if (!GetNamedPipeClientProcessId(pipe, out var processId) || processId == 0)
            {
                error = "GetNamedPipeClientProcessId failed: "
                    + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return null;
            }

            var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle.IsInvalid)
            {
                error = "OpenProcess failed: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                handle.Dispose();
                return null;
            }

            try
            {
                var path = QueryImagePath(handle);
                if (path is null)
                {
                    error = "QueryFullProcessImageName failed: "
                        + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    handle.Dispose();
                    return null;
                }

                if (!TryHashExecutable(path, out var sha256, out var size, out error))
                {
                    handle.Dispose();
                    return null;
                }

                var identity = IntegrationClientIdentity.TryCreate(path, sha256, size);
                if (identity is null)
                {
                    handle.Dispose();
                    error = "executable identity is outside the accepted limits.";
                    return null;
                }

                processHandle = handle;
                return identity;
            }
            catch (Exception ex)
            {
                handle.Dispose();
                error = ex.Message;
                return null;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            processHandle = null;
            return null;
        }
    }

    private static string? QueryImagePath(SafeProcessHandle process)
    {
        var builder = new StringBuilder(MaxImagePathChars);
        var size = (uint)MaxImagePathChars;
        if (!QueryFullProcessImageNameW(process, 0, builder, ref size))
        {
            return null;
        }

        return builder.ToString(0, (int)size);
    }

    private static bool TryHashExecutable(string path, out string? sha256, out long size, out string? error)
    {
        sha256 = null;
        size = 0;
        error = null;
        try
        {
            // A running executable image is opened by Windows without write/delete sharing, so
            // request only read access with the most permissive sharing flags we can get.
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                FileOptions.SequentialScan);

            var length = stream.Length;
            if (length <= 0 || length > IntegrationClientIdentity.MaxExecutableSizeBytes)
            {
                error = "executable size is outside the identity limits.";
                return false;
            }

            var digest = SHA256.HashData(stream);
            if (stream.Position != length)
            {
                error = "executable changed while its identity was being read.";
                return false;
            }

            sha256 = Convert.ToHexStringLower(digest);
            size = length;
            return true;
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or System.Security.SecurityException)
        {
            error = ex.Message;
            return false;
        }
    }
}

using System.ComponentModel;
using System.Diagnostics;
using Rackster.App.Native;

namespace Rackster.App.Services;

public static class ElevationService
{
    private static readonly Lazy<bool> Elevated = new(() =>
    {
        try
        {
            // Process.Handle allocates an OS handle per access - own and dispose
            // the Process so the kernel handle does not leak on first evaluation.
            using var proc = Process.GetCurrentProcess();
            if (!NativeMethods.OpenProcessToken(proc.Handle, 0x0008, out IntPtr token))
                return false;
            try
            {
                return NativeMethods.GetTokenInformation(token, NativeMethods.TokenElevation, out var elevation, 4, out _)
                       && elevation.TokenIsElevated != 0;
            }
            finally
            {
                NativeMethods.CloseHandle(token);
            }
        }
        catch
        {
            return false;
        }
    });

    public static bool IsElevated => Elevated.Value;

    public static bool TryRestartElevated(out string error)
    {
        error = "";
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            error = "Could not locate the application executable.";
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
                ArgumentList = { "--elevated" }
            };
            // Disposed per this file's own no-leaked-handles convention
            // (UseShellExecute holds no kernel handle, but the component is
            // still IDisposable - audit 2026-12-16).
            using Process? started = Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "Elevation was cancelled.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}

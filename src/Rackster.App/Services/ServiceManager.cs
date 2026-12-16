using System.Runtime.InteropServices;
using Microsoft.Win32;
using Rackster.App.Models;
using Rackster.App.Native;

namespace Rackster.App.Services;

public sealed class ServiceManager
{
    private readonly object _sync = new();

    public IReadOnlyList<ServiceInfo> Snapshot()
    {
        lock (_sync)
        {
            var result = new List<ServiceInfo>();
            IntPtr manager = NativeMethods.OpenSCManagerW(null, null, NativeMethods.SC_MANAGER_CONNECT | NativeMethods.SC_MANAGER_ENUMERATE_SERVICE);
            if (manager == IntPtr.Zero) return result;

            try
            {
                uint bufferSize = 8192;
                IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
                try
                {
                    uint resume = 0;
                    uint bytesNeeded = 0;
                    uint returned = 0;

                    if (!NativeMethods.EnumServicesStatusExW(
                            manager, NativeMethods.SC_ENUM_PROCESS_INFO,
                            NativeMethods.SERVICE_WIN32, NativeMethods.SERVICE_STATE_ALL,
                            buffer, bufferSize, out bytesNeeded, out returned, ref resume, null))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 234 && bytesNeeded > bufferSize)
                        {
                            // Alloc-then-swap: freeing the original BEFORE the
                            // replacement is allocated double-frees it if the
                            // re-alloc throws (audit 2026-12-16; CpuService
                            // already uses this pattern for the same reason).
                            int newLen = bytesNeeded + 4096 > int.MaxValue ? int.MaxValue : (int)(bytesNeeded + 4096);
                            IntPtr bigger = Marshal.AllocHGlobal(newLen);
                            Marshal.FreeHGlobal(buffer);
                            buffer = bigger;
                            bufferSize = (uint)newLen;
                            resume = 0;
                            if (!NativeMethods.EnumServicesStatusExW(
                                    manager, NativeMethods.SC_ENUM_PROCESS_INFO,
                                    NativeMethods.SERVICE_WIN32, NativeMethods.SERVICE_STATE_ALL,
                                    buffer, bufferSize, out bytesNeeded, out returned, ref resume, null))
                                return result;
                        }
                        else
                        {
                            return result;
                        }
                    }

                    int structSize = Marshal.SizeOf<NativeMethods.ENUM_SERVICE_STATUS_PROCESSW>();
                    for (int i = 0; i < returned; i++)
                    {
                        var item = Marshal.PtrToStructure<NativeMethods.ENUM_SERVICE_STATUS_PROCESSW>(
                            IntPtr.Add(buffer, i * structSize));
                        string name = Marshal.PtrToStringUni(item.lpServiceName) ?? "";
                        string display = Marshal.PtrToStringUni(item.lpDisplayName) ?? name;
                        var state = item.ServiceStatusProcess;

                        result.Add(new ServiceInfo
                        {
                            Name = name,
                            DisplayName = display,
                            State = ServiceStateName(state.dwCurrentState),
                            StartType = ReadStartType(name),
                            ProcessId = unchecked((int)state.dwProcessId),
                            CanStart = state.dwCurrentState == 1,
                            CanStop = state.dwCurrentState is 4 or 7
                        });
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                NativeMethods.CloseServiceHandle(manager);
            }

            return result.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    private static string ReadStartType(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName);
            object? value = key?.GetValue("Start");
            return value is int start
                ? start switch
                {
                    0 => "Boot",
                    1 => "System",
                    2 => "Automatic",
                    3 => "Manual",
                    4 => "Disabled",
                    _ => "Unknown"
                }
                : "Unknown";
        }
        catch
        {
            return "Unknown";
        }
    }

    private static string ServiceStateName(uint state) => state switch
    {
        1 => "Stopped",
        2 => "Start pending",
        3 => "Stop pending",
        4 => "Running",
        5 => "Continue pending",
        6 => "Pause pending",
        7 => "Paused",
        _ => "Unknown"
    };

    public ActionResult Start(string serviceName)
    {
        IntPtr manager = NativeMethods.OpenSCManagerW(null, null, NativeMethods.SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
            return new ActionResult(false, $"SCM open failed (Win32 {Marshal.GetLastWin32Error()}).");
        try
        {
            IntPtr service = NativeMethods.OpenServiceW(manager, serviceName, NativeMethods.SERVICE_START | NativeMethods.SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
                return new ActionResult(false, $"Service open failed (Win32 {Marshal.GetLastWin32Error()}).");
            try
            {
                bool ok = NativeMethods.StartServiceW(service, 0, null);
                return ok
                    ? new ActionResult(true, $"Service '{serviceName}' started.")
                    : new ActionResult(false, $"Start failed (Win32 {Marshal.GetLastWin32Error()}).");
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(manager);
        }
    }

    public ActionResult Stop(string serviceName)
    {
        IntPtr manager = NativeMethods.OpenSCManagerW(null, null, NativeMethods.SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
            return new ActionResult(false, $"SCM open failed (Win32 {Marshal.GetLastWin32Error()}).");
        try
        {
            IntPtr service = NativeMethods.OpenServiceW(
                manager, serviceName, NativeMethods.SERVICE_STOP | NativeMethods.SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
                return new ActionResult(false, $"Service open failed (Win32 {Marshal.GetLastWin32Error()}).");
            try
            {
                bool ok = NativeMethods.ControlService(service, NativeMethods.SERVICE_CONTROL_STOP, out var status);
                return ok
                    ? new ActionResult(true, $"Stop requested for '{serviceName}' (state {ServiceStateName(status.dwCurrentState)}).")
                    : new ActionResult(false, $"Stop failed (Win32 {Marshal.GetLastWin32Error()}).");
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(manager);
        }
    }
}

using System.Runtime.InteropServices;
using Rackster.App.Models;
using Rackster.App.Native;
using Rackster.App.Util;

namespace Rackster.App.Services;

public readonly record struct ActionResult(bool Success, string Message);

public sealed class ProcessService
{
    private readonly object _sync = new();
    private readonly Dictionary<(int Pid, long CreateTime), (long Cpu, DateTime Wall)> _previous = new();
    private int _logicalProcessors = Math.Max(1, Environment.ProcessorCount);

    public void SetProcessorCount(int count) => _logicalProcessors = Math.Max(1, count);

    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        lock (_sync)
        {
            var result = new List<ProcessInfo>(512);
            DateTime now = DateTime.UtcNow;
            int capacity = 1 << 20;
            IntPtr buffer = Marshal.AllocHGlobal(capacity);
            try
            {
                int status;
                int returned;
                int guard = 0;
                while (true)
                {
                    status = NativeMethods.NtQuerySystemInformation(
                        NativeMethods.SystemProcessInformation, buffer, capacity, out returned);
                    if (status == 0) break;
                    if ((status == unchecked((int)0xC0000004) || returned > capacity) && guard++ < 12 && capacity < 256 * 1024 * 1024)
                    {
                        capacity = Math.Min(256 * 1024 * 1024, Math.Max(capacity * 2, returned + 65536));
                        // ReAlloc leaves the original allocation intact on failure;
                        // finally still owns exactly one valid allocation.
                        buffer = Marshal.ReAllocHGlobal(buffer, (IntPtr)capacity);
                        continue;
                    }
                    return Array.Empty<ProcessInfo>();
                }

                int offset = 0;
                int structSize = Marshal.SizeOf<NativeMethods.SYSTEM_PROCESS_INFORMATION>();
                var seen = new HashSet<(int, long)>();

                while (true)
                {
                    var info = Marshal.PtrToStructure<NativeMethods.SYSTEM_PROCESS_INFORMATION>(IntPtr.Add(buffer, offset));
                    int pid = unchecked((int)info.UniqueProcessId);
                    int parent = unchecked((int)info.InheritedFromUniqueProcessId);
                    long create = info.CreateTime;

                    string name = "";
                    if (info.ImageNameBuffer != IntPtr.Zero && info.ImageNameLength > 0)
                    {
                        name = Marshal.PtrToStringUni(info.ImageNameBuffer, info.ImageNameLength / 2) ?? "";
                    }
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = pid == 0 ? "System Idle Process" : pid == 4 ? "System" : "Unknown";
                    }

                    long totalCpu = info.UserTime + info.KernelTime;
                    double cpuPercent = 0;
                    var key = (pid, create);
                    if (pid == 0)
                    {
                        cpuPercent = 0;
                    }
                    else if (_previous.TryGetValue(key, out var prev))
                    {
                        double elapsedSeconds = (now - prev.Wall).TotalSeconds;
                        long delta = totalCpu - prev.Cpu;
                        if (elapsedSeconds > 0.05 && delta > 0)
                        {
                            cpuPercent = delta / 10_000_000.0 / elapsedSeconds * 100.0 / _logicalProcessors;
                        }
                    }

                    _previous[key] = (totalCpu, now);
                    seen.Add(key);

                    result.Add(new ProcessInfo
                    {
                        Pid = pid,
                        ParentPid = parent,
                        Name = name,
                        CpuPercent = Math.Clamp(cpuPercent, 0, 100),
                        WorkingSetBytes = (long)info.WorkingSetSize,
                        PrivateBytes = (long)info.PrivatePageCount,
                        Threads = (int)info.ThreadCount,
                        Handles = (int)info.HandleCount,
                        BasePriority = info.BasePriority,
                        StartTime = create > 0 ? DateTime.FromFileTimeUtc(create).ToLocalTime() : null,
                        CreateTime = create,
                        PriorityLabel = Format.PriorityLabel(info.BasePriority)
                    });

                    if (info.NextEntryOffset == 0) break;
                    offset += (int)info.NextEntryOffset;
                    if (offset <= 0 || offset >= capacity) break;
                }

                foreach (var key in _previous.Keys.Where(k => !seen.Contains(k)).ToList())
                    _previous.Remove(key);

                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    public ActionResult Terminate(int pid, long createTime) =>
        ActOnProcess(pid, createTime, NativeMethods.PROCESS_TERMINATE, handle =>
            NativeMethods.TerminateProcess(handle, 1)
                ? new ActionResult(true, $"Process {pid} terminated.")
                : new ActionResult(false, $"Terminate failed (Win32 {Marshal.GetLastWin32Error()})."));

    public ActionResult Suspend(int pid, long createTime) =>
        ActOnProcess(pid, createTime, NativeMethods.PROCESS_SUSPEND_RESUME, handle =>
        {
            int status = NativeMethods.NtSuspendProcess(handle);
            return status == 0
                ? new ActionResult(true, $"Process {pid} suspended.")
                : new ActionResult(false, $"Suspend failed (NTSTATUS 0x{status:X8}).");
        });

    public ActionResult Resume(int pid, long createTime) =>
        ActOnProcess(pid, createTime, NativeMethods.PROCESS_SUSPEND_RESUME, handle =>
        {
            int status = NativeMethods.NtResumeProcess(handle);
            return status == 0
                ? new ActionResult(true, $"Process {pid} resumed.")
                : new ActionResult(false, $"Resume failed (NTSTATUS 0x{status:X8}).");
        });

    public ActionResult SetPriority(int pid, long createTime, uint priorityClass, string label) =>
        ActOnProcess(pid, createTime, NativeMethods.PROCESS_SET_INFORMATION, handle =>
            NativeMethods.SetPriorityClass(handle, priorityClass)
                ? new ActionResult(true, $"Process {pid} priority set to {label}.")
                : new ActionResult(false, $"Priority change failed (Win32 {Marshal.GetLastWin32Error()})."));

    private static ActionResult ActOnProcess(int pid, long createTime, uint access, Func<IntPtr, ActionResult> act)
    {
        if (pid <= 4) return new ActionResult(false, $"Refusing to change system process (PID {pid}).");
        if (createTime <= 0) return new ActionResult(false, "Process identity is unavailable. Select a current process.");

        IntPtr handle = NativeMethods.OpenProcess(access | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero)
            return new ActionResult(false, "Access denied or process already exited.");
        try
        {
            // Check the identity on the same handle used for the action so a
            // PID recycled during the confirmation cannot target a new process.
            if (!NativeMethods.GetProcessTimes(handle, out var created, out _, out _, out _))
                return new ActionResult(false, "Cannot verify process identity. No action was taken.");
            long actualCreation = ((long)created.dwHighDateTime << 32) | (uint)created.dwLowDateTime;
            if (actualCreation != createTime)
                return new ActionResult(false, "The selected process has exited or changed. No action was taken.");
            return act(handle);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}

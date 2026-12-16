using System.Runtime.InteropServices;
using Rackster.App.Models;
using Rackster.App.Native;

namespace Rackster.App.Services;

public sealed class CpuService : IDisposable
{
    private readonly object _sync = new();
    private long[] _prevIdle = Array.Empty<long>();
    private long[] _prevKernel = Array.Empty<long>();
    private long[] _prevUser = Array.Empty<long>();
    private bool _haveBaseline;
    private readonly PdhSampler _clockSampler = new();
    private bool _clockInitialized;
    // Terminal disposal: a stray post-dispose Sample() must not resurrect a
    // PDH query on the released sampler (audit 2026-12-16).
    private volatile bool _disposed;

    private readonly int _logicalProcessors;
    private readonly int _physicalCores;
    private readonly string _modelName;
    private readonly uint _nominalMhz;

    public CpuService(SystemFacts facts)
    {
        _logicalProcessors = facts.LogicalProcessors;
        _physicalCores = facts.PhysicalCores;
        _modelName = facts.CpuName;
        _nominalMhz = facts.NominalMhz;
    }

    public CpuSnapshot Sample()
    {
        if (_disposed)
            return new CpuSnapshot { ModelName = _modelName, LogicalProcessors = _logicalProcessors, PhysicalCores = _physicalCores, NominalMhz = _nominalMhz };
        lock (_sync)
        {
            double currentMhz = ReadCurrentClock();
            int count = Math.Max(1, Environment.ProcessorCount);
            int structSize = Marshal.SizeOf<NativeMethods.PROCESSOR_PERFORMANCE_INFORMATION>();
            int length = count * structSize;
            IntPtr buffer = Marshal.AllocHGlobal(length);
            // Zero-fill: AllocHGlobal returns UNINITIALIZED memory - should the
            // query ever under-write while reporting success, the parse loop
            // would seed garbage baselines instead of clean zeros (audit
            // 2026-12-16). Marshal.Copy keeps this unsafe-context-free.
            Marshal.Copy(new byte[length], 0, buffer, length);
            try
            {
                int status = NativeMethods.NtQuerySystemInformation(
                    NativeMethods.SystemProcessorPerformanceInformation,
                    buffer,
                    length,
                    out int returnedLength);

                // Sanity-cap the reported size: a garbage returnedLength (huge or
                // negative) must not drive a runaway allocation.
                if (status != 0 && returnedLength > length && returnedLength <= 64 * 1024 * 1024)
                {
                    // Alloc-then-swap: if the re-alloc throws, `buffer` still references the
                    // original (valid) block so the finally below cannot double-free it.
                    IntPtr bigger = Marshal.AllocHGlobal(returnedLength);
                    Marshal.FreeHGlobal(buffer);
                    buffer = bigger;
                    length = returnedLength;
                    status = NativeMethods.NtQuerySystemInformation(
                        NativeMethods.SystemProcessorPerformanceInformation,
                        buffer,
                        length,
                        out returnedLength);
                }

                // A success claiming MORE bytes than allocated contradicts the
                // API contract - refuse to parse it (audit 2026-12-16).
                if (status != 0 || returnedLength > length)
                    return new CpuSnapshot { ModelName = _modelName, LogicalProcessors = _logicalProcessors, PhysicalCores = _physicalCores, NominalMhz = _nominalMhz, CurrentMhz = currentMhz };

                int actualCount = returnedLength / structSize;
                if (actualCount <= 0) actualCount = count;
                actualCount = Math.Min(actualCount, count);

                if (_prevIdle.Length != actualCount)
                {
                    _prevIdle = new long[actualCount];
                    _prevKernel = new long[actualCount];
                    _prevUser = new long[actualCount];
                    _haveBaseline = false;
                }

                var perCore = new double[actualCount];
                double totalBusy = 0, totalTrueKernel = 0, totalUser = 0, totalCapacity = 0;

                for (int i = 0; i < actualCount; i++)
                {
                    var info = Marshal.PtrToStructure<NativeMethods.PROCESSOR_PERFORMANCE_INFORMATION>(
                        IntPtr.Add(buffer, i * structSize));

                    if (!_haveBaseline)
                    {
                        _prevIdle[i] = info.IdleTime;
                        _prevKernel[i] = info.KernelTime;
                        _prevUser[i] = info.UserTime;
                        perCore[i] = 0;
                        continue;
                    }

                    long dIdle = Math.Max(0, info.IdleTime - _prevIdle[i]);
                    long dKernel = Math.Max(0, info.KernelTime - _prevKernel[i]);
                    long dUser = Math.Max(0, info.UserTime - _prevUser[i]);

                    // The processor performance counters fold IDLE into KernelTime
                    // (verified against GetSystemTimes: kernel ≈ idle + true kernel —
                    // so (k+u)/(i+k+u) pinned this page at a bogus ~51% all day while
                    // Task Manager read single digits). True busy = kernel − idle +
                    // user; true capacity = kernel + user.
                    long dTrueKernel = Math.Max(0, dKernel - dIdle);
                    long dBusy = dTrueKernel + dUser;
                    long dCapacity = dKernel + dUser;
                    perCore[i] = dCapacity > 0 ? dBusy * 100.0 / dCapacity : 0;

                    totalBusy += dBusy;
                    totalTrueKernel += dTrueKernel;
                    totalUser += dUser;
                    totalCapacity += dCapacity;

                    _prevIdle[i] = info.IdleTime;
                    _prevKernel[i] = info.KernelTime;
                    _prevUser[i] = info.UserTime;
                }

                _haveBaseline = true;

                double overall = totalCapacity > 0 ? totalBusy * 100.0 / totalCapacity : 0;
                double kernelPct = totalCapacity > 0 ? totalTrueKernel * 100.0 / totalCapacity : 0;
                double userPct = totalCapacity > 0 ? totalUser * 100.0 / totalCapacity : 0;

                return new CpuSnapshot
                {
                    OverallPercent = Clamp(overall),
                    KernelPercent = Clamp(kernelPct),
                    UserPercent = Clamp(userPct),
                    PerCorePercent = perCore.Select(Clamp).ToArray(),
                    LogicalProcessors = _logicalProcessors,
                    PhysicalCores = _physicalCores,
                    ModelName = _modelName,
                    NominalMhz = _nominalMhz,
                    CurrentMhz = currentMhz
                };
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private double ReadCurrentClock()
    {
        if (!_clockInitialized)
        {
            bool ok = _clockSampler.Initialize((
                "perf",
                @"\Processor Information(_Total)\% Processor Performance"));
            // Only mark initialized on success — a failed counter-path resolve
            // (localized names, counters not yet registered) gets retried.
            if (ok) _clockInitialized = true;
        }

        if (_clockSampler.Available)
        {
            var values = _clockSampler.Collect();
            if (values.TryGetValue("perf", out double perf) && perf > 0 && _nominalMhz > 0)
            {
                // Windows reports turbo state as a percentage of the nominal clock.
                return _nominalMhz * perf / 100.0;
            }
        }

        return ReadProcessorPowerClock();
    }

    private static double ReadProcessorPowerClock()
    {
        try
        {
            int count = Math.Max(1, Environment.ProcessorCount);
            int size = Marshal.SizeOf<NativeMethods.PROCESSOR_POWER_INFORMATION>();
            int bytes = count * size;
            IntPtr buffer = Marshal.AllocHGlobal(bytes);
            try
            {
                int status = NativeMethods.CallNtPowerInformation(
                    11, // ProcessorInformation
                    IntPtr.Zero,
                    0,
                    buffer,
                    bytes);

                if (status != 0) return 0;

                double total = 0;
                for (int i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<NativeMethods.PROCESSOR_POWER_INFORMATION>(
                        IntPtr.Add(buffer, i * size));
                    total += info.CurrentMhz;
                }
                return total / count;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        // Same lock Sample() takes: releasing the clock sampler underneath an
        // in-flight Collect would close its query handle mid-use.
        lock (_sync) { _disposed = true; _clockSampler.Dispose(); }
    }

    private static double Clamp(double v) => Math.Clamp(v, 0, 100);
}

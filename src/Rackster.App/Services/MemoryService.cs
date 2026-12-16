using System.Runtime.InteropServices;
using Rackster.App.Models;
using Rackster.App.Native;

namespace Rackster.App.Services;

public sealed class MemoryService : IDisposable
{
    private readonly PdhSampler _pdh = new();
    private bool _pdhReady;

    public MemoryService()
    {
        _pdhReady = _pdh.Initialize(
            ("PageFaults", @"\Memory\Page Faults/sec"),
            ("PagesInput", @"\Memory\Pages Input/sec"),
            ("PagesOutput", @"\Memory\Pages Output/sec"),
            ("CacheBytes", @"\Memory\Cache Bytes"));
    }

    public MemorySnapshot Sample()
    {
        ulong total = 0, available = 0;
        try
        {
            var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            if (NativeMethods.GlobalMemoryStatusEx(ref status))
            {
                total = status.ullTotalPhys;
                available = status.ullAvailPhys;
            }
        }
        catch
        {
            // Leave zeros; the UI will show unavailable values.
        }

        ulong cached = 0, commit = 0, commitLimit = 0, pageSize = 0;
        try
        {
            uint cb = (uint)Marshal.SizeOf<NativeMethods.PERFORMANCE_INFORMATION>();
            if (NativeMethods.GetPerformanceInfo(out var info, cb))
            {
                pageSize = info.PageSize;
                cached = info.SystemCache * pageSize;
                commit = info.CommitTotal * pageSize;
                commitLimit = info.CommitLimit * pageSize;
            }
        }
        catch
        {
            // Non-fatal; usage still comes from GlobalMemoryStatusEx.
        }

        double pageFaults = 0, pagesInput = 0, pagesOutput = 0, cacheBytes = 0;
        bool countersAvailable = false;
        if (_pdhReady)
        {
            var values = _pdh.Collect();
            countersAvailable = values.Count > 0;
            if (values.TryGetValue("PageFaults", out double pf)) pageFaults = pf;
            if (values.TryGetValue("PagesInput", out double pi)) pagesInput = pi;
            if (values.TryGetValue("PagesOutput", out double po)) pagesOutput = po;
            if (values.TryGetValue("CacheBytes", out double cb)) cacheBytes = Math.Max(0, cb);
        }

        if (cacheBytes > 0)
            cached = (ulong)Math.Min(cacheBytes, available);
        else
            cached = Math.Min(cached, available);

        ulong free = available >= cached ? available - cached : 0;
        ulong used = total >= available ? total - available : 0;
        double usedPercent = total > 0 ? used * 100.0 / total : 0;

        return new MemorySnapshot
        {
            TotalBytes = total,
            AvailableBytes = available,
            UsedBytes = used,
            CachedBytes = cached,
            FreeBytes = free,
            CommitBytes = commit,
            CommitLimitBytes = commitLimit,
            UsedPercent = usedPercent,
            PageFaultsPerSecond = pageFaults,
            PagesInputPerSecond = pagesInput,
            PagesOutputPerSecond = pagesOutput,
            PageSize = pageSize,
            PagingCountersAvailable = countersAvailable
        };
    }

    public void Dispose() => _pdh.Dispose();
}

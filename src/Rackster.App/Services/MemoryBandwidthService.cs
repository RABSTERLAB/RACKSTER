using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Rackster.App.Models;

namespace Rackster.App.Services;

internal sealed class NativeDram : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StartDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void StopDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate ulong MissesDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ActiveDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private delegate int StatusDelegate(StringBuilder buffer, int length);

    private IntPtr _library;
    private readonly StartDelegate _start;
    private readonly StopDelegate _stop;
    private readonly MissesDelegate _misses;
    private readonly ActiveDelegate _active;
    private readonly StatusDelegate _status;

    public NativeDram(string path)
    {
        _library = NativeLibrary.Load(path);
        try
        {
            _start = Marshal.GetDelegateForFunctionPointer<StartDelegate>(NativeLibrary.GetExport(_library, "rackster_dram_start"));
            _stop = Marshal.GetDelegateForFunctionPointer<StopDelegate>(NativeLibrary.GetExport(_library, "rackster_dram_stop"));
            _misses = Marshal.GetDelegateForFunctionPointer<MissesDelegate>(NativeLibrary.GetExport(_library, "rackster_dram_misses"));
            _active = Marshal.GetDelegateForFunctionPointer<ActiveDelegate>(NativeLibrary.GetExport(_library, "rackster_dram_active"));
            _status = Marshal.GetDelegateForFunctionPointer<StatusDelegate>(NativeLibrary.GetExport(_library, "rackster_dram_status"));
        }
        catch
        {
            // Partial load failure: free the module before rethrowing so the
            // caller's catch cannot reach it (the field was never assigned).
            NativeLibrary.Free(_library);
            _library = IntPtr.Zero;
            throw;
        }
    }

    public int Start() => _start();
    public void Stop() => _stop();
    public ulong Misses() => _misses();
    public bool Active => _active() != 0;

    public string Status()
    {
        var sb = new StringBuilder(256);
        _status(sb, sb.Capacity);
        return sb.ToString();
    }

    public void Dispose()
    {
        // Idempotent: a second Dispose must never jump into the freed module
        // (uncatchable AccessViolationException on .NET Core). _stop is only
        // callable while the library is still mapped.
        if (_library == IntPtr.Zero) return;
        // Stop the native ETW session BEFORE unmapping — delegates must never
        // jump into freed code.
        try { _stop(); } catch { }
        NativeLibrary.Free(_library);
        _library = IntPtr.Zero;
    }
}

/// <summary>Result of the on-demand cache-busting memory probe.</summary>
public sealed record MemoryProbeResult
{
    public double ReadBytesPerSecond { get; init; }
    public double WriteBytesPerSecond { get; init; }
    public double CopyBytesPerSecond { get; init; }
    public int Threads { get; init; }
    public long WorkingSetBytes { get; init; }
}

public sealed class MemoryBandwidthService : IDisposable
{
    private NativeDram? _native;
    private bool _started;
    private ulong _lastMisses;
    private DateTime _lastSample = DateTime.UtcNow;
    private double _readBytesPerSecond;
    private string _status = "Not initialized";
    private string _detail = "";
    private double _theoreticalPeak;
    private double _probeResult;
    private DateTime _lastStartAttempt = DateTime.MinValue;
    // Serializes every native-module touch (load/Start/Misses/Stop/Free).
    // Sample() runs on the sampler thread while Dispose() runs on the shutdown
    // thread: without this gate a Misses() call can jump into a module another
    // thread already Free()d - an uncatchable AccessViolationException
    // (audit 2026-12-16, critical). Monitor is reentrant, so Sample's own
    // self-heal TryStartNative() cannot deadlock against it.
    private readonly object _nativeGate = new();
    private Task<MemoryProbeResult>? _probeTask;
    private readonly object _probeGate = new();

    public double TheoreticalPeak => _theoreticalPeak;
    public bool ProbeAvailable => true;

    public void Initialize(SystemFacts facts)
    {
        _theoreticalPeak = SystemInfoService.TheoreticalPeakBytesPerSecond(facts.MemoryModules);
        TryStartNative();
    }

    /// <summary>Pure-math peak from the SMBIOS module list (microseconds) for the
    /// fast startup path; the slow native ETW/PMC probe self-heals from Sample()
    /// on the sampler thread instead of blocking the UI constructor.</summary>
    public void InitializeTheoretical(SystemFacts facts)
        => _theoreticalPeak = SystemInfoService.TheoreticalPeakBytesPerSecond(facts.MemoryModules);

    /// <summary>
    /// (Re)acquire the native ETW PMC counter. Called at startup and retried
    /// periodically from Sample() while it never started — if another profiler
    /// held the counters at startup, the card self-heals once they free up.
    /// </summary>
    private void TryStartNative()
    {
        // Serialized against Dispose()/Sample()'s native calls (see _nativeGate).
        lock (_nativeGate) TryStartNativeCore();
    }

    private void TryStartNativeCore()
    {
        _lastStartAttempt = DateTime.UtcNow;

        if (!ElevationService.IsElevated)
        {
            // A refused start must never leave stale Live counters pointing at
            // a module nobody will refresh (audit 2026-12-16).
            _started = false;
            _native?.Dispose();
            _native = null;
            _status = "Administrator elevation required";
            _detail = "Windows exposes DRAM read counters only through ETW PMC profiling, which needs an elevated process.";
            return;
        }

        string path = Path.Combine(AppContext.BaseDirectory, "rackster_dram.dll");
        if (!File.Exists(path))
        {
            _started = false;
            _native?.Dispose();
            _native = null;
            _status = "Native counter library missing";
            _detail = "rackster_dram.dll was not found beside the application.";
            return;
        }

        try
        {
            _native?.Dispose();   // re-Initialize: never leak the previous module/session
            _native = null;
            _native = new NativeDram(path);
            int result = _native.Start();
            _started = result == 0 && _native.Active;
            _lastMisses = _started ? _native.Misses() : 0;
            _lastSample = DateTime.UtcNow;
            _status = _native.Status();
            _detail = _started
                ? "Read bandwidth from ETW CPU PMCs (64-byte DRAM line fills). Write-backs, non-temporal stores and DMA are not counted."
                : "Live DRAM counter unavailable.";
        }
        catch (Exception ex)
        {
            _status = "Native counter unavailable";
            _detail = ex.Message;
            _native?.Dispose();
            _native = null;
        }
    }

    public BandwidthSnapshot Sample()
    {
        // Self-heal: retry a never-started native counter every 30 s so the
        // DRAM card recovers on its own once the PMC session frees up.
        if (!_started && (DateTime.UtcNow - _lastStartAttempt).TotalSeconds >= 30)
            TryStartNative();

        // The native call goes through the same gate Dispose() holds: a Misses()
        // jump into a Free()d module is an uncatchable AV (audit critical).
        ulong misses = 0;
        bool live;
        lock (_nativeGate)
        {
            live = _started && _native is not null;
            if (live) misses = _native!.Misses();
        }
        if (live)
        {
            DateTime now = DateTime.UtcNow;
            double seconds = Math.Max(0.001, (now - _lastSample).TotalSeconds);
            if (misses >= _lastMisses)
            {
                double delta = misses - _lastMisses;
                _readBytesPerSecond = delta * 64.0 / seconds;
            }
            _lastMisses = misses;
            _lastSample = now;

            return new BandwidthSnapshot
            {
                Live = true,
                ReadBytesPerSecond = _readBytesPerSecond,
                WriteBytesPerSecond = 0,
                TotalBytesPerSecond = _readBytesPerSecond,
                TheoreticalPeakBytesPerSecond = _theoreticalPeak,
                Source = "ETW PMC (DRAM reads)",
                Status = _status,
                Detail = _detail,
                ProbeBytesPerSecond = _probeResult,
                ProbeAvailable = true
            };
        }

        return new BandwidthSnapshot
        {
            Live = false,
            ReadBytesPerSecond = 0,
            WriteBytesPerSecond = 0,
            TotalBytesPerSecond = 0,
            TheoreticalPeakBytesPerSecond = _theoreticalPeak,
            Source = "Unavailable",
            Status = _status,
            Detail = _detail,
            ProbeBytesPerSecond = _probeResult,
            ProbeAvailable = true
        };
    }

    /// <summary>
    /// Real memory-bandwidth probe: separate read / write / copy passes over a
    /// working set far larger than the CPU's last-level cache, so the numbers
    /// reflect DRAM traffic instead of cache hits. Thread count and buffer size
    /// adapt to the machine at runtime (logical cores + available RAM). Pure
    /// user-mode — no elevation required, and every byte counted is really moved.
    /// </summary>
    /// <summary>Single-flight: a second probe (double-click, scripted retry)
    /// joins the in-flight task instead of multiplying the ~0.8 GB LOH working
    /// set with an unbounded second allocation (audit 2026-12-16).</summary>
    public Task<MemoryProbeResult> ProbeAsync()
    {
        lock (_probeGate)
        {
            if (_probeTask is { IsCompleted: false } running) return running;
            _probeTask = RunProbeAsync();
            return _probeTask;
        }
    }

    private async Task<MemoryProbeResult> RunProbeAsync()
    {
        int threads = Math.Clamp(Environment.ProcessorCount / 4, 4, 12);
        long available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        int bufBytes = available >= 4L * 1024 * 1024 * 1024 ? 32 * 1024 * 1024 : 8 * 1024 * 1024;
        const double passSeconds = 0.7;

        var sources = new byte[threads][];
        var dests = new byte[threads][];
        for (int t = 0; t < threads; t++)
        {
            sources[t] = GC.AllocateUninitializedArray<byte>(bufBytes);
            dests[t] = GC.AllocateUninitializedArray<byte>(bufBytes);
        }

        double read = await RunPassAsync(threads, passSeconds, (s, _) => ReadWork(s), sources, dests).ConfigureAwait(false);
        double write = await RunPassAsync(threads, passSeconds, (s, _) => WriteWork(s), sources, dests).ConfigureAwait(false);
        double copy = await RunPassAsync(threads, passSeconds,
            (s, d) => { Buffer.BlockCopy(s, 0, d, 0, s.Length); return (long)s.Length; },
            sources, dests).ConfigureAwait(false);

        _probeResult = read;
        return new MemoryProbeResult
        {
            ReadBytesPerSecond = read,
            WriteBytesPerSecond = write,
            CopyBytesPerSecond = copy,
            Threads = threads,
            WorkingSetBytes = (long)threads * bufBytes * 2
        };
    }

    private static async Task<double> RunPassAsync(int threads, double seconds,
        Func<byte[], byte[], long> work, byte[][] sources, byte[][] dests)
    {
        long total = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tasks = new Task[threads];
        for (int t = 0; t < threads; t++)
        {
            int id = t;
            tasks[t] = Task.Run(() =>
            {
                var src = sources[id];
                var dst = dests[id];
                long local = 0;
                while (sw.Elapsed.TotalSeconds < seconds)
                    local += work(src, dst);
                Interlocked.Add(ref total, local);
            });
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
        sw.Stop();
        return total / Math.Max(0.001, sw.Elapsed.TotalSeconds);
    }

    // One 8-byte load per 64-byte cache line: every line is pulled from DRAM,
    // so the measured rate is memory bandwidth, not cache bandwidth.
    private static unsafe long ReadWork(byte[] buf)
    {
        fixed (byte* p = buf)
        {
            ulong acc = 0;
            int len = buf.Length;
            for (int i = 0; i < len; i += 64)
                acc += *(ulong*)(p + i);
            if (acc == ulong.MaxValue) return 0; // consume acc so the loads cannot be elided
            return len;
        }
    }

    private static unsafe long WriteWork(byte[] buf)
    {
        fixed (byte* p = buf)
        {
            int len = buf.Length;
            for (int i = 0; i < len; i += 64)
                *(ulong*)(p + i) = (ulong)i;
            return len;
        }
    }

    public void Dispose()
    {
        lock (_nativeGate)
        {
            if (_native is not null)
            {
                try { _native.Stop(); } catch { }
                _native.Dispose();
                _native = null;
            }
            _started = false;
        }
    }
}

/// <summary>A compact thermal/power readout chip for the Overview HUD strip.
/// A chip either carries a live value (with a nominal/elevated/critical level)
/// or a status badge when the sensor is elevation-gated or not exposed.</summary>
public sealed class ThermalChip
{
    public required string Label { get; init; }
    public required string ValueText { get; init; }
    public string Unit { get; init; } = "";
    public string Level { get; init; } = "nominal";
    public string? Badge { get; init; }
    public bool IsBadge => Badge is not null;
    /// <summary>Raw numeric reading for the mini gauge under the value; 0 when gated.</summary>
    public double GaugeValue { get; init; }
    /// <summary>Full-scale value for the mini gauge (°C or W depending on the chip).</summary>
    public double GaugeMax { get; init; } = 100;
    /// <summary>Rolling history of recent live readings for the sparkline-strips
    /// variant (°C or W, newest last); empty for gated chips. Assigned by the
    /// ViewModel after construction — chips are transient POCOs rebuilt each poll.</summary>
    public double[] History { get; set; } = System.Array.Empty<double>();

    public static ThermalChip Value(string label, string value, string unit, string level,
        double gaugeValue = 0, double gaugeMax = 100)
        => new() { Label = label, ValueText = value, Unit = unit, Level = level,
                   GaugeValue = gaugeValue, GaugeMax = gaugeMax };

    public static ThermalChip Gated(string label, string badge)
        => new() { Label = label, ValueText = "", Badge = badge };
}

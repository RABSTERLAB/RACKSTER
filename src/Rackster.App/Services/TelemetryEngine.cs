using System.Diagnostics;
using Rackster.App.Models;
using Rackster.App.Util;

namespace Rackster.App.Services;

public sealed class TelemetryEngine : IDisposable
{
    private readonly SystemInfoService _systemInfo = new();
    private readonly ProcessService _processes = new();
    private readonly CpuService _cpu;
    private readonly MemoryService _memory = new();
    private readonly DiskService _disks = new();
    private readonly NetworkService _network = new();
    private readonly NetworkTrafficMonitor _traffic = new();
    private readonly MemoryBandwidthService _bandwidth = new();
    private readonly ServiceManager _services = new();

    private Thread? _thread;
    private volatile bool _stop;
    private int _intervalMs = 1000;
    private DateTime _lastServiceScan = DateTime.MinValue;
    private IReadOnlyList<ServiceInfo> _serviceCache = Array.Empty<ServiceInfo>();

    private DateTime _selfLastWall = DateTime.UtcNow;
    private TimeSpan _selfLastCpu = TimeSpan.Zero;
    private Process? _self;          // cached: GetCurrentProcess() opens a handle each call
    // Volatile: written on the UI thread, read from the sampler/pool threads
    // (audit 2026-12-16). _stop was already volatile for exactly this reason.
    private volatile bool _disposed;

    public SystemFacts Facts { get; }
    public ProcessService ProcessService => _processes;
    public ServiceManager ServiceManager => _services;
    public bool ServicesEnabled { get; set; }
    public event Action<SystemSnapshot>? SnapshotProduced;

    public TelemetryEngine()
    {
        // Startup timing evidence: each heavy init step is marked so the launch
        // cost of facts / process baseline is attributable on any machine.
        var sw = Stopwatch.StartNew();
        Facts = _systemInfo.Read();
        StartupTiming.Mark("engine: facts read (+" + sw.ElapsedMilliseconds + " ms)");
        _cpu = new CpuService(Facts);
        _processes.SetProcessorCount(Facts.LogicalProcessors);

        // Prime delta-based collectors so the first visible sample has a baseline.
        _cpu.Sample();
        _processes.Snapshot();
        StartupTiming.Mark("engine: cpu+process baselines (+" + sw.ElapsedMilliseconds + " ms)");

        // ETW session start moved to StartSensors() (background, post-window):
        // the elevated run measured 678 ms here (startup.log), blocking the UI
        // constructor before the window could appear. The DRAM native probe
        // self-heals from Sample() on the sampler thread, so only its pure-math
        // theoretical peak is computed now (microseconds).
        _bandwidth.InitializeTheoretical(Facts);
    }

    private bool _sensorsStarted;

    /// <summary>Heavy sensor-session starts, off the UI path (invoked on a pool
    /// thread from MainViewModel.Start). Serialized with Collect and idempotent.</summary>
    public void StartSensors()
    {
        if (_disposed) return;
        lock (_collectSync)
        {
            if (_sensorsStarted) return;
            _sensorsStarted = true;
            var sw = Stopwatch.StartNew();
            _traffic.Start();
            StartupTiming.Mark("engine: ETW traffic session (+" + sw.ElapsedMilliseconds + " ms, background post-window)");
        }
    }

    public void SetInterval(int milliseconds)
    {
        if (_disposed) return;
        _intervalMs = Math.Clamp(milliseconds, 400, 5000);
    }

    public void Start()
    {
        if (_disposed || _thread is not null) return;
        _stop = false;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "Rackster telemetry",
            Priority = ThreadPriority.BelowNormal
        };
        _thread.Start();
    }

    private void Loop()
    {
        while (!_stop)
        {
            SystemSnapshot snapshot;
            try
            {
                snapshot = Collect();
            }
            catch
            {
                snapshot = new SystemSnapshot { Timestamp = DateTime.UtcNow };
            }

            try
            {
                SnapshotProduced?.Invoke(snapshot);
            }
            catch
            {
                // A UI subscriber failure must not kill the sampler.
            }

            int sleep = _intervalMs;
            int waited = 0;
            while (!_stop && waited < sleep)
            {
                int step = Math.Min(100, sleep - waited);
                Thread.Sleep(step);
                waited += step;
            }
        }
    }

    private readonly object _collectSync = new();

    public SystemSnapshot Collect()
    {
        // Serialized: the sampler thread and external callers (startup snapshot,
        // page refresh) share delta baselines inside the collectors — concurrent
        // Collect calls would interleave them and corrupt the computed rates.
        lock (_collectSync) return CollectCore();
    }

    private SystemSnapshot CollectCore()
    {
        IReadOnlyList<ProcessInfo> processes;
        try { processes = _processes.Snapshot(); }
        catch { processes = Array.Empty<ProcessInfo>(); }

        var names = new Dictionary<int, string>();
        foreach (var p in processes)
            names[p.Pid] = p.Name;

        CpuSnapshot cpu;
        try { cpu = _cpu.Sample(); }
        catch { cpu = new CpuSnapshot { ModelName = Facts.CpuName, LogicalProcessors = Facts.LogicalProcessors, PhysicalCores = Facts.PhysicalCores, NominalMhz = Facts.NominalMhz }; }

        MemorySnapshot memory;
        try { memory = _memory.Sample(); }
        catch { memory = new MemorySnapshot(); }

        DiskSnapshot disk;
        try { disk = _disks.Sample(); }
        catch { disk = new DiskSnapshot(); }

        TrafficSnapshot traffic;
        try { traffic = _traffic.Snapshot(); }
        catch { traffic = new TrafficSnapshot { Active = false, Status = "Flow capture unavailable" }; }

        NetworkSnapshot network;
        try { network = _network.Sample(names, traffic); }
        catch { network = new NetworkSnapshot { ConnectionsAvailable = false, ConnectionStatus = "Connection table unavailable", FlowActive = traffic.Active, FlowStatus = traffic.Status }; }

        IReadOnlyList<ServiceInfo> services;
        if (ServicesEnabled &&
            (DateTime.UtcNow - _lastServiceScan > TimeSpan.FromSeconds(5) || _serviceCache.Count == 0))
        {
            try { _serviceCache = _services.Snapshot(); }
            catch { _serviceCache = Array.Empty<ServiceInfo>(); }
            _lastServiceScan = DateTime.UtcNow;
        }
        services = ServicesEnabled ? _serviceCache : Array.Empty<ServiceInfo>();

        BandwidthSnapshot bandwidth;
        try { bandwidth = _bandwidth.Sample(); }
        catch { bandwidth = new BandwidthSnapshot { Live = false, Status = "Bandwidth sampler error" }; }

        return new SystemSnapshot
        {
            Timestamp = DateTime.UtcNow,
            Cpu = cpu,
            Memory = memory,
            Disk = disk,
            Network = network,
            Processes = processes,
            Services = services,
            Bandwidth = bandwidth,
            Self = ReadSelfUsage()
        };
    }

    private SelfUsage ReadSelfUsage()
    {
        try
        {
            // Cache the Process instance: Process.GetCurrentProcess() opens a new OS handle on
            // every call, and this runs once per sample — leaking handles until the finalizer ran.
            var p = _self ??= Process.GetCurrentProcess();
            p.Refresh();
            DateTime now = DateTime.UtcNow;
            double elapsed = Math.Max(0.001, (now - _selfLastWall).TotalSeconds);
            TimeSpan cpu = p.TotalProcessorTime;
            double delta = Math.Max(0, (cpu - _selfLastCpu).TotalSeconds);
            _selfLastCpu = cpu;
            _selfLastWall = now;

            return new SelfUsage
            {
                CpuPercent = delta / elapsed * 100.0 / Math.Max(1, Facts.LogicalProcessors),
                WorkingSetBytes = p.WorkingSet64,
                Threads = p.Threads.Count
            };
        }
        catch
        {
            return new SelfUsage();
        }
    }

    public async Task<MemoryProbeResult> ProbeBandwidthAsync() => await _bandwidth.ProbeAsync().ConfigureAwait(false);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop = true;
        bool exited = _thread is null;   // never started = nothing to wait for
        if (_thread is not null)
        {
            try
            {
                exited = _thread.Join(2000);
                if (!exited) exited = _thread.Join(2000);   // one more chance before teardown
            }
            catch { }
            _thread = null;
        }
        if (!exited)
        {
            // Sampler thread never stopped: disposing the collectors underneath
            // a live Collect() can raise uncatchable native failures at shutdown.
            // Leak the handles instead - a thread stuck through 4 s of joins is
            // pathological, and a leak beats a crash on the way out.
            return;
        }
        // Collect() wraps every collector call in try/catch, so a straggler loop
        // iteration degrades to an empty snapshot instead of crashing. Acquire
        // _collectSync so an EXTERNAL Collect() in flight (page refresh, startup
        // snapshot) finishes before its collectors are torn down - the sampler
        // thread is already joined above; this closes the remaining caller
        // (audit 2026-12-16).
        lock (_collectSync)
        {
            _traffic.Dispose();
            _bandwidth.Dispose();
            _memory.Dispose();
            _disks.Dispose();
            _cpu.Dispose();
            _self?.Dispose();
            _self = null;
        }
    }
}

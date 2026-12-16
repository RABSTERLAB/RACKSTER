using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using Rackster.App.Models;

namespace Rackster.App.Services;

/// <summary>
/// Hardware sensor collector built on LibreHardwareMonitor. Polls on a background
/// thread and publishes filtered snapshots (CPU/GPU/motherboard/storage temps,
/// power, voltage, clocks and fan RPM + PWM). Degrades gracefully when the sensor
/// driver is unavailable or the process is not elevated.
/// </summary>
public sealed class HardwareSensorService : IDisposable
{
    private const int PollIntervalMs = 1500;

    private readonly object _gate = new();
    private Computer? _computer;
    private Thread? _thread;
    private volatile bool _running;
    private readonly List<string> _openErrors = new();

    public bool IsElevated { get; }
    // Volatile-backed: written on the poll thread, read by UI/consumer threads
    // (audit 2026-12-16).
    private volatile bool _available;
    public bool Available { get => _available; private set => _available = value; }
    public event Action<HardwareSnapshot>? SnapshotProduced;

    public HardwareSensorService()
    {
        IsElevated = CheckElevated();
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(PollLoop)
            {
                IsBackground = true,
                Name = "RacksterHardwareSensors",
                Priority = ThreadPriority.BelowNormal
            };
            _thread.Start();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
        }
        Thread? thread = _thread;
        if (thread is not null)
        {
            try { thread.Join(1500); } catch { }
            // Only close the Computer once the poll loop has actually exited -
            // closing underneath BuildSnapshot/hw.Update is a use-after-close.
            // If it is still alive, the exiting loop closes it at its tail.
            if (!thread.IsAlive) CloseComputer();
        }
        else
        {
            CloseComputer();
        }
        Available = false;
    }

    public void Dispose() => Stop();

    private static bool CheckElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private void PollLoop()
    {
        // Open lazily on the background thread: driver init can be slow and must not touch the UI thread.
        try
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMotherboardEnabled = true,
                IsStorageEnabled = true,
                IsControllerEnabled = false,
                IsMemoryEnabled = false,
                IsNetworkEnabled = false,
                IsBatteryEnabled = false,
            };
            _computer.Open();
            Available = true;
        }
        catch (Exception ex)
        {
            Available = false;
            _openErrors.Add(ex.Message);
            // Reset the run flag so Start() can be retried - otherwise the
            // short-circuit on _running would pin the service dead forever.
            _running = false;
            // A partially-opened Computer holds driver handles: close it here
            // or every failed start leaks them (audit 2026-12-16).
            CloseComputer();
            try
            {
                SnapshotProduced?.Invoke(new HardwareSnapshot
                {
                    Available = false,
                    Elevated = IsElevated,
                    StatusText = "sensor driver unavailable: " + ex.Message
                });
            }
            catch { /* subscriber failure must not kill the poll thread */ }
            return;
        }

        while (_running)
        {
            HardwareSnapshot snapshot;
            try
            {
                snapshot = BuildSnapshot();
            }
            catch (Exception ex)
            {
                snapshot = new HardwareSnapshot
                {
                    Available = false,
                    Elevated = IsElevated,
                    StatusText = "sensor read error: " + ex.Message
                };
            }
            // Stop() may have landed while BuildSnapshot ran: do not deliver a
            // snapshot from a service that was told to stop (audit 2026-12-16).
            if (_running)
            {
                try { SnapshotProduced?.Invoke(snapshot); }
                catch { /* subscriber failure must not kill the poll thread */ }
            }

            for (int i = 0; i < PollIntervalMs && _running; i += 100)
            {
                try { Thread.Sleep(100); } catch { break; }
            }
        }

        CloseComputer();
    }

    private void CloseComputer()
    {
        // Swap-then-close UNDER the gate: Stop() (after a join timeout) and the
        // exiting poll loop can both get here, and read-then-null-then-close
        // outside a lock breaks the exactly-once guarantee (audit 2026-12-16).
        // Close() itself runs outside the lock so a slow driver close cannot
        // block Start()/Stop(); the swap makes it run exactly once.
        Computer? computer;
        lock (_gate)
        {
            computer = _computer;
            _computer = null;
        }
        try { computer?.Close(); } catch { }
    }

    private HardwareSnapshot BuildSnapshot()
    {
        var sensors = new List<SensorReading>();
        var gpus = new List<GpuInfo>();
        // Capture once: Stop()'s join timeout can null the field mid-iterate
        // (audit 2026-12-16).
        Computer? computer = _computer;
        if (computer is null)
        {
            return new HardwareSnapshot { Available = false, Elevated = IsElevated, StatusText = "not started" };
        }

        int gpuIndex = 0;
        foreach (var hw in computer.Hardware)
        {
            try
            {
                hw.Update();
                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu:
                        CollectCpu(hw, sensors);
                        break;
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel:
                        CollectGpu(hw, "GPU " + gpuIndex, sensors);
                        gpus.Add(BuildGpuInfo(hw, "GPU " + gpuIndex));
                        gpuIndex++;
                        break;
                    case HardwareType.Motherboard:
                        CollectMotherboard(hw, sensors);
                        break;
                    case HardwareType.Storage:
                        CollectStorage(hw, sensors);
                        break;
                }
            }
            catch
            {
                // One misbehaving hardware item must not kill the whole poll.
            }
        }

        string status;
        bool hasMbFans = false;
        foreach (var s in sensors)
            if (s.Source == "Motherboard" && s.Category == "Fan") { hasMbFans = true; break; }

        if (!IsElevated)
            status = hasMbFans
                ? "live · standard user"
                : "GPU sensors live · elevate for CPU package power and chassis fans";
        else
            status = hasMbFans ? "live · administrator" : "live · no chassis fan sensors reported by this board";

        return new HardwareSnapshot
        {
            Available = true,
            Elevated = IsElevated,
            StatusText = status,
            Sensors = sensors,
            Gpus = gpus
        };
    }

    private static void CollectCpu(IHardware hw, List<SensorReading> sensors)
    {
        const string source = "CPU";
        double? tctl = null;
        double? coreTempMax = null;
        double? packagePower = null;
        double? vidMax = null;
        double? avgClock = null;

        foreach (var s in hw.Sensors)
        {
            string name = s.Name ?? "";
            if (s.SensorType == SensorType.Temperature)
            {
                if (name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                {
                    tctl ??= s.Value;
                }
                else if (!name.Contains("#", StringComparison.Ordinal))
                {
                    // e.g. "Core Average" / "CPU Package" variants without per-core noise
                    coreTempMax = Max(coreTempMax, s.Value);
                }
                else
                {
                    coreTempMax = Max(coreTempMax, s.Value);
                }
            }
            else if (s.SensorType == SensorType.Power && name.Contains("Package", StringComparison.OrdinalIgnoreCase))
            {
                packagePower = Max(packagePower, s.Value);
            }
            else if (s.SensorType == SensorType.Voltage && name.Contains("VID", StringComparison.OrdinalIgnoreCase))
            {
                vidMax = Max(vidMax, s.Value);
            }
            else if (s.SensorType == SensorType.Clock && name.Contains("Average", StringComparison.OrdinalIgnoreCase)
                                                      && !name.Contains("Effective", StringComparison.OrdinalIgnoreCase))
            {
                avgClock = Max(avgClock, s.Value);
            }
        }

        // 0°C / 0W package power are read failures on un-elevated probes, not real values.
        double? cpuTemp = tctl is > 0 ? tctl : coreTempMax is > 0 ? coreTempMax : null;
        if (cpuTemp is not null)
            sensors.Add(new SensorReading { Name = "CPU Temperature", Category = "Temperature", Source = source, Value = cpuTemp, Unit = "°C" });
        if (packagePower is > 0)
            sensors.Add(new SensorReading { Name = "Package Power", Category = "Power", Source = source, Value = packagePower, Unit = "W" });
        if (vidMax is > 0)
            sensors.Add(new SensorReading { Name = "Core VID (max)", Category = "Voltage", Source = source, Value = vidMax, Unit = "V" });
        if (avgClock is > 0)
            sensors.Add(new SensorReading { Name = "Core Clock (avg)", Category = "Clock", Source = source, Value = avgClock, Unit = "MHz" });
    }

    private static void CollectGpu(IHardware hw, string source, List<SensorReading> sensors)
    {
        foreach (var s in hw.Sensors)
        {
            string name = s.Name ?? "";
            switch (s.SensorType)
            {
                case SensorType.Temperature:
                    if (s.Value is > 0)
                    {
                        string label = name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ? "Hot Spot"
                            : name.Contains("Memory", StringComparison.OrdinalIgnoreCase) ? "Memory"
                            : name.Contains("Core", StringComparison.OrdinalIgnoreCase) ? "Core"
                            : name;
                        sensors.Add(new SensorReading { Name = label, Category = "Temperature", Source = source, Value = s.Value, Unit = "°C" });
                    }
                    break;
                case SensorType.Fan:
                    if (s.Value is > 0)
                        sensors.Add(new SensorReading { Name = name, Category = "Fan", Source = source, Value = s.Value, Unit = "RPM" });
                    break;
                case SensorType.Control:
                    if (name.Contains("Fan", StringComparison.OrdinalIgnoreCase) && s.Value is not null)
                        sensors.Add(new SensorReading { Name = name, Category = "PWM", Source = source, Value = s.Value, Unit = "%" });
                    break;
                case SensorType.Power:
                    if (s.Value is > 0)
                        sensors.Add(new SensorReading { Name = name.Contains("Memory", StringComparison.OrdinalIgnoreCase) ? "Memory Power" : "GPU Power", Category = "Power", Source = source, Value = s.Value, Unit = "W" });
                    break;
                case SensorType.Load:
                    if (name.Contains("Core", StringComparison.OrdinalIgnoreCase) || name.Contains("GPU", StringComparison.OrdinalIgnoreCase))
                        sensors.Add(new SensorReading { Name = "GPU Load", Category = "Load", Source = source, Value = s.Value, Unit = "%" });
                    break;
            }
        }
    }

    /// <summary>Builds the structured per-GPU metrics for the Overview GPU card from one
    /// GPU's raw sensors. Matches on SensorType + Name because "GPU Memory" is both a Clock
    /// (VRAM clock) and a Load (controller %), so the type disambiguates. Nullable fields stay
    /// null when a vendor/driver doesn't expose a metric — the UI then shows an honest em-dash,
    /// never a fabricated number. Names follow LibreHardwareMonitor's runtime output; nothing is
    /// hardcoded to a specific vendor or board.</summary>
    private static GpuInfo BuildGpuInfo(IHardware hw, string source)
    {
        double? coreClock = null, memClock = null, vramUsed = null, vramFree = null, vramTotal = null;
        // VRAM capture. d3dDedUsed = the WDDM "D3D Dedicated Memory Used" counter — per-adapter
        // exact, and the same source Task Manager's "Dedicated GPU memory" reads. nvmlUsed /
        // nvmlFree = NVML "GPU Memory Used / Free", kept as a fallback only: on multi-GPU NVIDIA
        // systems those return near-identical, inflated values for every adapter, which would print
        // one card's number on all of them. Resolved into vramUsed / vramFree after the scan.
        double? d3dDedUsed = null, nvmlUsed = null;
        double? load = null, temp = null, power = null;
        foreach (var s in hw.Sensors)
        {
            string name = s.Name ?? "";
            switch (s.SensorType)
            {
                case SensorType.Clock:
                    // "GPU Core" = core clock; "GPU Memory" = VRAM clock (Clock type, not Load).
                    if (name.Contains("Memory", StringComparison.OrdinalIgnoreCase)) memClock ??= s.Value;
                    else coreClock ??= s.Value;
                    break;
                case SensorType.SmallData:
                    // Per-GPU dedicated VRAM in MB. Prefer the WDDM dedicated-used counter (exact per
                    // card, matches Task Manager); fall back to NVML's "GPU Memory ..." when D3D is
                    // not exposed (single-GPU rigs or non-WDDM vendors).
                    if (name.Contains("Dedicated", StringComparison.OrdinalIgnoreCase)
                        && name.Contains("Used", StringComparison.OrdinalIgnoreCase)) d3dDedUsed ??= s.Value;
                    else if (name.StartsWith("GPU Memory", StringComparison.OrdinalIgnoreCase))
                    {
                        if (name.Contains("Used", StringComparison.OrdinalIgnoreCase)) nvmlUsed ??= s.Value;
                        // "GPU Memory Free/Available" deliberately NOT captured:
                        // on multi-GPU NVIDIA rigs NVML repeats ONE adapter's
                        // value across all of them (audit 2026-12-16). Free is
                        // derived from total - used, or stays null (em-dash).
                        else if (name.Contains("Total", StringComparison.OrdinalIgnoreCase) || name.Contains("Capacity", StringComparison.OrdinalIgnoreCase)) vramTotal ??= s.Value;
                    }
                    break;
                case SensorType.Load:
                    if (name.Contains("Core", StringComparison.OrdinalIgnoreCase)) load ??= s.Value;
                    break;
                case SensorType.Temperature:
                    if (name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                        && !name.Contains("Hot", StringComparison.OrdinalIgnoreCase)
                        && !name.Contains("Junction", StringComparison.OrdinalIgnoreCase)
                        && !name.Contains("Memory", StringComparison.OrdinalIgnoreCase)) temp ??= s.Value;
                    break;
                case SensorType.Power:
                    power ??= s.Value;
                    break;
            }
        }
        // Resolve usage: D3D dedicated first (per-card exact), NVML used as the
        // fallback. Free is derived from total - used; NVML's free value is
        // never used because it repeats one adapter's number across all cards.
        vramUsed = d3dDedUsed ?? nvmlUsed;
        vramFree = (vramTotal.HasValue && vramUsed.HasValue) ? vramTotal.Value - vramUsed.Value : null;
        return new GpuInfo
        {
            Source = source,
            Name = string.IsNullOrWhiteSpace(hw.Name) ? source : hw.Name,
            CoreClockMHz = coreClock,
            MemClockMHz = memClock,
            VramUsedMB = vramUsed,
            VramFreeMB = vramFree,
            VramTotalMB = vramTotal,
            LoadPercent = load,
            TempC = temp,
            PowerW = power
        };
    }

    private static void CollectMotherboard(IHardware hw, List<SensorReading> sensors)
    {
        CollectBoardSensors(hw, "", sensors);

        // Many desktop boards expose chassis fans, pump headers and board
        // temperatures through LPC super-I/O EC chips. The sensor library
        // surfaces them as SUB-hardware of the motherboard; without this
        // traversal only GPU fans are ever seen. Ring-0 gated: the EC chips
        // only appear when the process runs elevated. Everything collected
        // below is detected at runtime — no board- or vendor-specific names.
        foreach (var sub in hw.SubHardware)
        {
            try
            {
                sub.Update();
                string tag = ShortChipTag(sub.Name);
                CollectBoardSensors(sub, tag.Length > 0 ? tag + " " : "", sensors);
            }
            catch
            {
                // One unreadable EC must not kill the whole poll.
            }
        }
    }

    /// <summary>Keeps UI labels short: trims a vendor-prefixed EC name down to its part tag when one is present.</summary>
    private static string ShortChipTag(string? name)
    {
        string tag = name ?? "";
        int it = tag.IndexOf("IT8", StringComparison.OrdinalIgnoreCase);
        if (it >= 0)
        {
            tag = tag.Substring(it);
            int slash = tag.IndexOf('/');
            if (slash > 0) tag = tag.Substring(0, slash);
        }
        return tag.Trim();
    }

    private static void CollectBoardSensors(IHardware hw, string namePrefix, List<SensorReading> sensors)
    {
        const string source = "Motherboard";
        foreach (var s in hw.Sensors)
        {
            string name = s.Name ?? "";
            switch (s.SensorType)
            {
                case SensorType.Temperature:
                    // 0°C from a gated/failed EC read is a failure, not a temperature.
                    if (s.Value is > 0)
                        sensors.Add(new SensorReading { Name = namePrefix + name, Category = "Temperature", Source = source, Value = s.Value, Unit = "°C" });
                    break;
                case SensorType.Fan:
                    // 0 RPM is a real state (fan stop / zero-RPM mode); null means the
                    // EC read failed. Neither is silently dropped.
                    if (s.Value is not null)
                        sensors.Add(new SensorReading { Name = namePrefix + name, Category = "Fan", Source = source, Value = s.Value, Unit = "RPM" });
                    break;
                case SensorType.Control:
                    // Fan duty cycles; pair with the same-named fan for the PWM readout.
                    if (name.Contains("Fan", StringComparison.OrdinalIgnoreCase) && s.Value is not null)
                        sensors.Add(new SensorReading { Name = namePrefix + name, Category = "PWM", Source = source, Value = s.Value, Unit = "%" });
                    break;
            }
        }
    }

    private static void CollectStorage(IHardware hw, List<SensorReading> sensors)
    {
        string source = "Storage";
        foreach (var s in hw.Sensors)
        {
            if (s.SensorType == SensorType.Temperature && s.Value is > 0)
            {
                if (!string.IsNullOrWhiteSpace(hw.Name) && !source.Contains(hw.Name, StringComparison.Ordinal))
                    source = hw.Name;
                sensors.Add(new SensorReading { Name = s.Name, Category = "Temperature", Source = source, Value = s.Value, Unit = "°C" });
            }
        }
    }

    private static double? Max(double? current, double? candidate)
    {
        if (candidate is null) return current;
        return current is null || candidate > current ? candidate : current;
    }
}
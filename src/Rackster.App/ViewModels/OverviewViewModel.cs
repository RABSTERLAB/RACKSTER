using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using Rackster.App.Models;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public sealed class OverviewViewModel : PageViewModelBase
{
    private readonly RingBuffer _cpuHistory = new(120);
    private readonly RingBuffer _netHistory = new(120);
    private readonly RingBuffer _memHistory = new(120);
    private readonly RingBuffer _bandwidthHistory = new(120);

    // ---- Per-card visualization styles (persisted per card id; RESET LAYOUT restores defaults).
    public CardStyleVM MemStyle { get; }
    public CardStyleVM CpuStyle { get; }
    public CardStyleVM NetStyle { get; }
    public CardStyleVM MatrixStyle { get; }
    public CardStyleVM ThermalStyle { get; }
    public CardStyleVM GpuStyle { get; }
    public CardStyleVM DramStyle { get; }

    private static readonly VizStyleOption[] PrimaryVizStyles =
    {
        new() { Id = "radial-arc", Label = "NEON DIAL" },
        new() { Id = "ring-donut", Label = "RING DONUT" },
        new() { Id = "segmented-bar", Label = "SEGMENTED BAR" },
        new() { Id = "sparkline-area", Label = "SPARKLINE AREA" },
        new() { Id = "minimal-digital", Label = "MINIMAL DIGITAL" },
        // Stage C (P8): five new renderers for the RAM/CPU/NET cards. Ids are
        // persisted (OverviewLayoutStore.GetVizStyle) - never rename once shipped.
        new() { Id = "tach-cluster", Label = "TACH CLUSTER" },
        new() { Id = "mirrored-wave", Label = "MIRRORED WAVE" },
        new() { Id = "oscilloscope-crt", Label = "OSCILLOSCOPE CRT" },
        new() { Id = "hex-matrix", Label = "HEX MATRIX" },
        new() { Id = "dot-matrix", Label = "DOT MATRIX" },
    };
    private static readonly VizStyleOption[] MatrixVizStyles =
    {
        new() { Id = "core-deck", Label = "CORE DECK · LIVE" },
        new() { Id = "heatmap-grid", Label = "CPU TIMELINE" },
        new() { Id = "vertical-bars", Label = "SPECTRUM BARS" },
        new() { Id = "core-terrain", Label = "CORE TERRAIN" },
        new() { Id = "honeycomb", Label = "HONEYCOMB" },
    };
    private static readonly VizStyleOption[] ThermalVizStyles =
    {
        new() { Id = "mini-dials", Label = "MINI DIALS" },
        new() { Id = "horizontal-bars", Label = "HORIZONTAL BARS" },
        new() { Id = "sparkline-strips", Label = "SPARKLINE STRIPS" },
    };
    private static readonly VizStyleOption[] GpuDramVizStyles =
    {
        new() { Id = "ring-donut", Label = "RING DONUT" },
        new() { Id = "segmented-bar", Label = "SEGMENTED BAR" },
        new() { Id = "live-waveform", Label = "LIVE WAVEFORM" },
    };

    // ---- Overclocker hero readouts: live CPU clock (GHz/MHz toggle + session peak) and RAM speed.
    private double _cpuClockMhz;
    private double _cpuClockPeakMhz;
    private bool _clockUseMhz;
    private string _cpuClockHeroText = "—";
    private string _cpuClockUnitText = "";
    private string _cpuClockPeakText = "";
    private string _cpuIdleText = "—";
    private string _ramSpeedHeroText = "—";
    private string _ramSpeedUnitText = "MT/s";
    private string _ramTypeText = "";

    public string CpuClockHeroText { get => _cpuClockHeroText; private set => SetProperty(ref _cpuClockHeroText, value); }
    public string CpuClockUnitText { get => _cpuClockUnitText; private set => SetProperty(ref _cpuClockUnitText, value); }
    public string CpuClockPeakText { get => _cpuClockPeakText; private set => SetProperty(ref _cpuClockPeakText, value); }
    public string CpuIdleText { get => _cpuIdleText; private set => SetProperty(ref _cpuIdleText, value); }
    public string RamSpeedHeroText { get => _ramSpeedHeroText; private set => SetProperty(ref _ramSpeedHeroText, value); }
    public string RamSpeedUnitText { get => _ramSpeedUnitText; private set => SetProperty(ref _ramSpeedUnitText, value); }
    public string RamTypeText { get => _ramTypeText; private set => SetProperty(ref _ramTypeText, value); }

    /// <summary>False = GHz hero ("4.85"), true = MHz ("4850"). Toggled by clicking the unit badge.</summary>
    public bool ClockUseMhz
    {
        get => _clockUseMhz;
        set { if (SetProperty(ref _clockUseMhz, value)) UpdateClockHero(); }
    }

    public RelayCommand ToggleClockUnitCommand { get; }

    public override string Title => "Overview";
    public override string Subtitle => "Live system state, resource pressure and outbound activity";

    public MetricCardViewModel CpuCard { get; } = new() { Title = "CPU" };
    public MetricCardViewModel MemoryCard { get; } = new() { Title = "Memory" };
    public MetricCardViewModel DiskCard { get; } = new() { Title = "Disk throughput" };
    public MetricCardViewModel NetworkCard { get; } = new() { Title = "Network flow" };

    public ObservableCollection<ProcessRow> TopProcesses { get; } = new();
    public ObservableCollection<DestinationRow> TopDestinations { get; } = new();
    public ObservableCollection<FanRow> Fans { get; } = new();

    private double _compositionUsed;
    private double _compositionCached;
    private double _compositionFree;
    private double[] _compositionParts = Array.Empty<double>();
    private string _compositionUsedText = "";
    private string _compositionCachedText = "";
    private string _compositionFreeText = "";
    private string _ramUsedBigText = "";
    private string _ramAvailBigText = "";
    private string _ramTotalBigText = "";
    private string _bandwidthReadText = "—";
    private string _bandwidthStatus = "";
    private string _bandwidthPeakText = "—";
    private string _bandwidthDetail = "";
    private bool _bandwidthLive;
    private string _bandwidthUnitText = "offline";
    private double[] _bandwidthValues = Array.Empty<double>();
    private double _bandwidthScale = 1e8;
    private string _ramConfigText = "";
    private string _cpuClockText = "";
    private string _cpuClockShortText = "";
    private double[] _coreValues = Array.Empty<double>();
    private readonly CoreTelemetryHistory _coreHistory = new(18);
    private double[][] _coreHistoryRows = Array.Empty<double[]>();
    private double[] _cpuValues = Array.Empty<double>();
    private double[] _netValues = Array.Empty<double>();
    private double[] _memValues = Array.Empty<double>();
    public double[] CpuValues { get => _cpuValues; private set => SetProperty(ref _cpuValues, value); }
    public double[] NetValues { get => _netValues; private set => SetProperty(ref _netValues, value); }
    public double[] MemValues { get => _memValues; private set => SetProperty(ref _memValues, value); }
    private double _memoryCachedPercent;
    private double _memoryFreePercent;
    private double _networkUtilizationPercent;
    private double _networkSentShare;
    private double _networkRecvShare;
    private string _networkLinkText = "link capacity unknown";

    private readonly SystemFacts _facts;

    public OverviewViewModel(SystemFacts facts)
    {
        _facts = facts;
        RamConfigText = BuildRamConfig(facts.MemoryModules);
        InitRamSpeed(facts.MemoryModules);
        ToggleClockUnitCommand = new RelayCommand(_ => ClockUseMhz = !ClockUseMhz);

        MemStyle = new CardStyleVM("mem", PrimaryVizStyles, "radial-arc");
        CpuStyle = new CardStyleVM("cpu", PrimaryVizStyles, "radial-arc");
        NetStyle = new CardStyleVM("net", PrimaryVizStyles, "radial-arc");
        MatrixStyle = new CardStyleVM("matrix", MatrixVizStyles, "core-deck");
        ThermalStyle = new CardStyleVM("thermal", ThermalVizStyles, "mini-dials");
        GpuStyle = new CardStyleVM("gpu", GpuDramVizStyles, "ring-donut");
        DramStyle = new CardStyleVM("dram", GpuDramVizStyles, "live-waveform");
    }

    /// <summary>CPU model name for the CPU card header - back on the Overview
    /// (the user, 2026-12-16). Facts are immutable after engine construction, so a
    /// plain getter suffices.</summary>
    public string CpuNameText => _facts.CpuName;

    public double CompositionUsed { get => _compositionUsed; private set => SetProperty(ref _compositionUsed, value); }
    public double CompositionCached { get => _compositionCached; private set => SetProperty(ref _compositionCached, value); }
    public double CompositionFree { get => _compositionFree; private set => SetProperty(ref _compositionFree, value); }
    public double[] CompositionParts { get => _compositionParts; private set => SetProperty(ref _compositionParts, value); }
    public string CompositionUsedText { get => _compositionUsedText; private set => SetProperty(ref _compositionUsedText, value); }
    public string CompositionCachedText { get => _compositionCachedText; private set => SetProperty(ref _compositionCachedText, value); }
    public string CompositionFreeText { get => _compositionFreeText; private set => SetProperty(ref _compositionFreeText, value); }
    public string RamUsedBigText { get => _ramUsedBigText; private set => SetProperty(ref _ramUsedBigText, value); }
    public string RamAvailBigText { get => _ramAvailBigText; private set => SetProperty(ref _ramAvailBigText, value); }
    public string RamTotalBigText { get => _ramTotalBigText; private set => SetProperty(ref _ramTotalBigText, value); }
    public string BandwidthReadText { get => _bandwidthReadText; private set => SetProperty(ref _bandwidthReadText, value); }
    public string BandwidthStatus { get => _bandwidthStatus; private set => SetProperty(ref _bandwidthStatus, value); }
    public string BandwidthPeakText { get => _bandwidthPeakText; private set => SetProperty(ref _bandwidthPeakText, value); }
    public string BandwidthDetail { get => _bandwidthDetail; private set => SetProperty(ref _bandwidthDetail, value); }
    public bool BandwidthLive { get => _bandwidthLive; private set => SetProperty(ref _bandwidthLive, value); }
    public string BandwidthUnitText { get => _bandwidthUnitText; private set => SetProperty(ref _bandwidthUnitText, value); }
    public double[] BandwidthValues { get => _bandwidthValues; private set => SetProperty(ref _bandwidthValues, value); }
    public double BandwidthScale { get => _bandwidthScale; private set => SetProperty(ref _bandwidthScale, value); }
    private double _bandwidthPercent;
    /// <summary>Live read against the waveform auto-scale (recent observed peak),
    /// 0–100 and 0 when offline — the scalar gauge input for the DRAM ring-donut /
    /// segmented-bar variants. Theoretical peak stays footer context only.</summary>
    public double BandwidthPercent { get => _bandwidthPercent; private set => SetProperty(ref _bandwidthPercent, value); }
    private string _bandwidthPercentText = "—";
    public string BandwidthPercentText { get => _bandwidthPercentText; private set => SetProperty(ref _bandwidthPercentText, value); }
    public string RamConfigText { get => _ramConfigText; private set => SetProperty(ref _ramConfigText, value); }
    public string CpuClockText { get => _cpuClockText; private set => SetProperty(ref _cpuClockText, value); }
    public string CpuClockShortText { get => _cpuClockShortText; private set => SetProperty(ref _cpuClockShortText, value); }
    public double[] CoreValues { get => _coreValues; private set => SetProperty(ref _coreValues, value); }
    public double[][] CoreHistoryRows { get => _coreHistoryRows; private set => SetProperty(ref _coreHistoryRows, value); }
    private string _coreAvgText = "—";
    public string CoreAvgText { get => _coreAvgText; private set => SetProperty(ref _coreAvgText, value); }
    private string _corePeakText = "—";
    public string CorePeakText { get => _corePeakText; private set => SetProperty(ref _corePeakText, value); }
    private string _coreBusyText = "—";
    public string CoreBusyText { get => _coreBusyText; private set => SetProperty(ref _coreBusyText, value); }
    public double MemoryCachedPercent { get => _memoryCachedPercent; private set => SetProperty(ref _memoryCachedPercent, value); }
    public double MemoryFreePercent { get => _memoryFreePercent; private set => SetProperty(ref _memoryFreePercent, value); }
    public double NetworkUtilizationPercent { get => _networkUtilizationPercent; private set => SetProperty(ref _networkUtilizationPercent, value); }
    public double NetworkSentShare { get => _networkSentShare; private set => SetProperty(ref _networkSentShare, value); }
    public double NetworkRecvShare { get => _networkRecvShare; private set => SetProperty(ref _networkRecvShare, value); }
    public string NetworkLinkText { get => _networkLinkText; private set => SetProperty(ref _networkLinkText, value); }

    private double _networkArcScale = 100;
    /// <summary>NET gauge full-scale = recent (60 s) peak utilization × 1.25, floored
    /// at 0.01% — the DRAM pattern, so the arc reacts on fast links.</summary>
    public double NetworkArcScale { get => _networkArcScale; private set => SetProperty(ref _networkArcScale, value); }
    private double _networkArcShare;
    /// <summary>Current utilization as a share of the recent peak (0-100) — the label
    /// under the NET readout. The gauge Value stays the honest % of link; only the
    /// full-scale is relative.</summary>
    public double NetworkArcShare { get => _networkArcShare; private set => SetProperty(ref _networkArcShare, value); }

    // ---- Adaptive alert glow (spec §2): per-card load level — 0 calm, 1 amber
    // (>75%), 2 red (>88%; temps: amber >70°C, red >85°C). Cards render a tinted
    // ring while the sidebar ALERT GLOW toggle is on. DRAM never alerts: its gauge
    // is a share of the recent peak, not of capacity, so a threshold would lie. ----
    private int _memAlertLevel;
    public int MemAlertLevel { get => _memAlertLevel; private set => SetProperty(ref _memAlertLevel, value); }
    private int _cpuAlertLevel;
    public int CpuAlertLevel { get => _cpuAlertLevel; private set => SetProperty(ref _cpuAlertLevel, value); }
    private int _netAlertLevel;
    public int NetAlertLevel { get => _netAlertLevel; private set => SetProperty(ref _netAlertLevel, value); }
    private int _matrixAlertLevel;
    public int MatrixAlertLevel { get => _matrixAlertLevel; private set => SetProperty(ref _matrixAlertLevel, value); }
    private int _thermalAlertLevel;
    public int ThermalAlertLevel { get => _thermalAlertLevel; private set => SetProperty(ref _thermalAlertLevel, value); }
    private int _gpuAlertLevel;
    public int GpuAlertLevel { get => _gpuAlertLevel; private set => SetProperty(ref _gpuAlertLevel, value); }

    private static int LoadLevel(double percent) => percent > 88 ? 2 : percent > 75 ? 1 : 0;
    private static int TempAlertLevel(double celsius) => celsius > 85 ? 2 : celsius > 70 ? 1 : 0;

    private bool _waitingForHardware = true;
    public bool WaitingForHardware { get => _waitingForHardware; private set => SetProperty(ref _waitingForHardware, value); }

    private string _coreStatus = "Waiting for the first CPU sample.";
    public string CoreStatus { get => _coreStatus; private set => SetProperty(ref _coreStatus, value); }
    private bool _hasCoreData;
    public bool HasCoreData { get => _hasCoreData; private set => SetProperty(ref _hasCoreData, value); }

    private string _gpuStatus = "Detecting graphics hardware…";
    public string GpuStatus { get => _gpuStatus; private set => SetProperty(ref _gpuStatus, value); }

    public void ApplyHardware(HardwareSnapshot snapshot)
    {
        int fanColumns = FanColumns;
        int thermalColumns = ThermalColumns;
        FanTelemetry.Sync(Fans, snapshot);
        RebuildThermalChips(snapshot);
        RebuildGpus(snapshot);
        if (fanColumns != FanColumns) Raise(nameof(FanColumns));
        if (thermalColumns != ThermalColumns) Raise(nameof(ThermalColumns));
        WaitingForHardware = false;
    }

    public ObservableCollection<ThermalChip> ThermalChips { get; } = new();
    public int ThermalColumns => Math.Clamp(ThermalChips.Count, 1, 7);
    public int FanColumns => Math.Clamp(Fans.Count, 1, 6);

    // ---- Per-chip trend memory (sparkline-strips variant). Keyed by the stable
    // chip label; gated chips drop their entry so a trend never straddles a gap. ----
    private const int ChipHistoryDepth = 60;
    private readonly Dictionary<string, List<double>> _chipHistory = new();

    private void RebuildThermalChips(HardwareSnapshot snapshot)
    {
        var sensors = snapshot.Sensors;
        var chips = new List<ThermalChip>();

        void AddTemp(string label, SensorReading? s) => chips.Add(s?.Value is double v
            ? ThermalChip.Value(label, v.ToString("0"), "°C", TempLevel(v), v, 110)
            : ThermalChip.Gated(label, snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ"));

        void AddPower(string label, SensorReading? s) => chips.Add(s?.Value is double v
            ? ThermalChip.Value(label, v.ToString("0.0"), "W", "nominal", v, 400)
            : ThermalChip.Gated(label, snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ"));

        AddTemp("CPU · TEMP", sensors.FirstOrDefault(s => s.Source == "CPU" && s.Category == "Temperature"));
        AddPower("CPU · PWR", sensors.FirstOrDefault(s => s.Source == "CPU" && s.Category == "Power"));

        var mbTemps = sensors
            .Where(s => s.Source == "Motherboard" && s.Category == "Temperature" && s.Value is > 0)
            .Select(s => s.Value!.Value)
            .ToList();
        AddTemp("MB · TEMP", mbTemps.Count > 0
            ? new SensorReading { Name = "Board (max)", Category = "Temperature", Source = "Motherboard", Value = mbTemps.Max() }
            : null);

        foreach (var gpu in sensors.Where(s => s.Source.StartsWith("GPU", StringComparison.Ordinal)).Select(s => s.Source).Distinct().OrderBy(s => s))
        {
            AddTemp(gpu + " · TEMP", sensors.FirstOrDefault(s => s.Source == gpu && s.Category == "Temperature" && s.Name == "Core"));
            AddPower(gpu + " · PWR", sensors.FirstOrDefault(s => s.Source == gpu && s.Category == "Power" && s.Name == "GPU Power"));
        }

        foreach (var c in chips)
        {
            if (c.IsBadge)
            {
                _chipHistory.Remove(c.Label);
                c.History = System.Array.Empty<double>();
                continue;
            }
            if (!_chipHistory.TryGetValue(c.Label, out var hist)) _chipHistory[c.Label] = hist = new List<double>();
            hist.Add(c.GaugeValue);
            if (hist.Count > ChipHistoryDepth) hist.RemoveAt(0);
            c.History = hist.ToArray();
        }

        // Alert level: hottest °C sensor on the card (spec: amber >70°C, red >85°C).
        double hottest = double.NegativeInfinity;
        foreach (var c in chips)
            if (!c.IsBadge && c.Unit == "°C" && double.IsFinite(c.GaugeValue) && c.GaugeValue > hottest)
                hottest = c.GaugeValue;
        ThermalAlertLevel = double.IsFinite(hottest) ? TempAlertLevel(hottest) : 0;

        ThermalChips.Clear();
        foreach (var c in chips) ThermalChips.Add(c);
    }

    private static string TempLevel(double v) => v >= 80 ? "critical" : v >= 60 ? "elevated" : "nominal";

    // ---- GPU card: adaptive 1–4 sub-panels, one per detected GPU (capped at MaxGpus). ----
    private const int MaxGpus = 4;
    public ObservableCollection<GpuRow> Gpus { get; } = new();

    // Per-GPU VRAM trend for the live-waveform variant, keyed by GPU name.
    private const int GpuHistoryDepth = 60;
    private readonly Dictionary<string, List<double>> _gpuHistory = new();

    private int _gpuColumns = 1;
    public int GpuColumns { get => _gpuColumns; private set => SetProperty(ref _gpuColumns, value); }
    private Visibility _gpusVisibility = Visibility.Visible;
    public Visibility GpusVisibility { get => _gpusVisibility; private set => SetProperty(ref _gpusVisibility, value); }
    private string _gpuCountText = "";
    public string GpuCountText { get => _gpuCountText; private set => SetProperty(ref _gpuCountText, value); }

    private void RebuildGpus(HardwareSnapshot snapshot)
    {
        var rows = new List<GpuRow>();
        foreach (GpuInfo g in snapshot.Gpus.Take(MaxGpus))
        {
            double core = g.CoreClockMHz ?? 0;
            double mem = g.MemClockMHz ?? 0;
            double used = g.VramUsedMB ?? 0;
            double total = g.VramTotalMB ?? 0;
            bool hasVram = total > 0;
            double pct = hasVram ? used * 100.0 / total : 0;
            double[] vramHistory;
            if (hasVram)
            {
                // Key by SOURCE ("GPU 0"/"GPU 1"), not Name: two identical cards
                // (a dual-GPU rig) share one Name and would interleave their
                // samples into a single corrupted history (audit 2026-12-16).
                // Source is the per-card ordinal this snapshot assigns.
                if (!_gpuHistory.TryGetValue(g.Source, out var hist)) _gpuHistory[g.Source] = hist = new List<double>();
                hist.Add(pct);
                if (hist.Count > GpuHistoryDepth) hist.RemoveAt(0);
                vramHistory = hist.ToArray();
            }
            else
            {
                _gpuHistory.Remove(g.Source);
                vramHistory = System.Array.Empty<double>();
            }
            rows.Add(new GpuRow
            {
                Name = g.Name,
                CoreClockText = core > 0 ? $"{core:0} MHz" : "—",
                MemClockText = mem > 0 ? $"{mem:0} MHz" : "—",
                VramText = hasVram ? $"{used / 1024.0:0.0} / {total / 1024.0:0.0} GB" : "VRAM n/a",
                VramPercentText = hasVram ? $"{pct:0}%" : "—",
                VramPercent = hasVram ? pct : 0,
                History = vramHistory
            });
        }
        Gpus.Clear();
        foreach (GpuRow r in rows) Gpus.Add(r);
        // Alert level: hottest VRAM pressure across the detected cards (spec thresholds).
        double worstVram = 0;
        foreach (GpuRow r in rows) if (r.VramPercent > worstVram) worstVram = r.VramPercent;
        GpuAlertLevel = LoadLevel(worstVram);
        GpuColumns = Math.Min(MaxGpus, Math.Max(1, rows.Count));
        GpuStatus = rows.Count == 0 ? "No graphics telemetry reported." : "";
        GpusVisibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GpuCountText = rows.Count switch { 0 => "", 1 => "1 GPU", _ => $"{rows.Count} GPUs" };
    }

    private bool _hasTelemetry;
    public bool HasTelemetry { get => _hasTelemetry; private set => SetProperty(ref _hasTelemetry, value); }

    public void Apply(SystemSnapshot snapshot)
    {
        HasTelemetry = true;
        var cpu = snapshot.Cpu;
        string cpuClock = cpu.CurrentMhz > 0
            ? $"{Format.Mhz(cpu.CurrentMhz)} live · {Format.Mhz(cpu.NominalMhz)} base"
            : $"{Format.Mhz(cpu.NominalMhz)} base clock";
        CpuCard.Update(
            cpu.OverallPercent.ToString("0.0"),
            "%",
            $"{cpu.KernelPercent:0.0}% kernel · {cpu.UserPercent:0.0}% user\n{cpuClock}",
            cpu.OverallPercent,
            cpu.OverallPercent,
            cpu.KernelPercent,
            cpu.UserPercent);
        CpuAlertLevel = LoadLevel(cpu.OverallPercent);
        CpuClockText = cpuClock;
        CpuClockShortText = cpu.CurrentMhz > 0
            ? Format.Mhz(cpu.CurrentMhz)
            : cpu.NominalMhz > 0 ? Format.Mhz(cpu.NominalMhz) + " base"
            : "—";
        // Hero clock: track the live MHz + session peak, refresh the big readout, and keep
        // IDLE in the footer (KERNEL/USER/IDLE) now that the clock moved to its hero badge.
        if (cpu.CurrentMhz > _cpuClockPeakMhz) _cpuClockPeakMhz = cpu.CurrentMhz;
        _cpuClockMhz = cpu.CurrentMhz > 0 ? cpu.CurrentMhz : cpu.NominalMhz;
        UpdateClockHero();
        CpuIdleText = $"{Math.Max(0, 100 - cpu.OverallPercent):0.0}%";
        var cores = _coreHistory.Publish(cpu.PerCorePercent);
        CoreValues = cores.Values;
        CoreHistoryRows = cores.History;
        HasCoreData = cores.Reporting > 0;
        CoreStatus = HasCoreData ? "" : "Per-core telemetry is unavailable.";
        CoreAvgText = HasCoreData ? $"{cores.Average:0}%" : "—";
        CorePeakText = HasCoreData ? $"C{cores.PeakIndex:00} · {cores.Peak:0}%" : "—";
        CoreBusyText = HasCoreData ? $"{cores.Busy} / {cores.Reporting}" : "—";
        MatrixAlertLevel = HasCoreData ? LoadLevel(cores.Peak) : 0;
        _cpuHistory.Add(cpu.OverallPercent);
        CpuValues = _cpuHistory.Snapshot();

        var mem = snapshot.Memory;
        double total = Math.Max(1, mem.TotalBytes);
        double used = Math.Clamp(mem.UsedBytes * 100.0 / total, 0, 100);
        double cached = Math.Clamp(mem.CachedBytes * 100.0 / total, 0, Math.Max(0, 100 - used));
        double free = Math.Max(0, 100 - used - cached);
        MemAlertLevel = LoadLevel(used);
        MemoryCachedPercent = cached;
        MemoryFreePercent = free;
        _memHistory.Add(used);
        MemValues = _memHistory.Snapshot();
        MemoryCard.Update(
            mem.UsedPercent.ToString("0.0"),
            "%",
            $"{Format.Bytes(mem.UsedBytes)} used / {Format.Bytes(mem.TotalBytes)}",
            mem.UsedPercent,
            used,
            cached,
            free);
        // Big-font capacity readout on the MEM card (the user, 2026-12-10): used / available / total.
        RamUsedBigText = Format.Bytes(mem.UsedBytes);
        RamAvailBigText = Format.Bytes(mem.AvailableBytes);
        RamTotalBigText = Format.Bytes(mem.TotalBytes);

        var disk = snapshot.Disk;
        if (disk.CountersAvailable)
        {
            double diskTotal = disk.ReadBytesPerSecond + disk.WriteBytesPerSecond;
            DiskCard.Update(
                Format.Rate(diskTotal),
                "",
                $"R {Format.Rate(disk.ReadBytesPerSecond)} · W {Format.Rate(disk.WriteBytesPerSecond)}",
                diskTotal,
                0);
        }
        else
        {
            DiskCard.Update("—", "", "Physical disk counters unavailable", 0, 0);
        }

        var net = snapshot.Network;
        // The service already resolves the headline rates (adapter ground truth
        // when any adapter produced a real sample, ETW fallback otherwise) -
        // the VM used to re-sum adapter rates on top when flow was inactive,
        // which re-broke the fallback exactly when the stats API was failing
        // (audit 2026-12-16). Single source of truth: the snapshot.
        double sentRate = net.TotalSentRate;
        double recvRate = net.TotalReceivedRate;
        double totalRate = sentRate + recvRate;
        _netHistory.Add(totalRate);
        NetValues = _netHistory.Snapshot();
        // Utilization is an AGGREGATE: sum the rates AND sum the capacities -
        // dividing the all-adapter total by the max SINGLE link overstated load
        // on multi-NIC machines (two 1 Gbps links at 60% each read 120%)
        // (audit 2026-12-16). Single-NIC machines are unchanged (sum == max).
        double linkCapacity = net.Adapters.Count > 0 ? net.Adapters.Sum(a => a.LinkSpeedBps) : 0;
        double utilization = linkCapacity > 0
            ? Math.Clamp(totalRate * 8.0 * 100.0 / linkCapacity, 0, 100)
            : 0;
        double sentShare = totalRate > 0 ? Math.Clamp(sentRate * 100.0 / totalRate, 0, 100) : 0;
        double recvShare = totalRate > 0 ? Math.Clamp(recvRate * 100.0 / totalRate, 0, 100) : 0;
        NetAlertLevel = LoadLevel(utilization);
        NetworkUtilizationPercent = utilization;
        NetworkSentShare = sentShare;
        NetworkRecvShare = recvShare;
        NetworkLinkText = linkCapacity > 0
            ? (net.Adapters.Count > 1
                ? $"of {Format.LinkSpeed((long)linkCapacity)} aggregate"
                : $"of {Format.LinkSpeed((long)linkCapacity)} link")
            : "link capacity unknown";
        NetworkCard.Update(
            Format.Rate(totalRate),
            "",
            net.FlowActive
                ? $"↑ {Format.Rate(sentRate)} · ↓ {Format.Rate(recvRate)}"
                : $"↑ {Format.Rate(sentRate)} · ↓ {Format.Rate(recvRate)} · adapter total",
            utilization,   // history = utilization %, so the segmented bar's peak notch shares its scale
            utilization,
            sentShare,
            recvShare);

        // NET arc autoscale (the user: "the arc here still static doesnt react"): on a
        // 10 Gbps link anything short of saturation reads 0.00% of capacity, so the
        // gauge runs the DRAM pattern — full-scale = recent (60 s) peak utilization
        // × 1.25, floored at 0.01%. The arc then reacts to relative activity while
        // the hero readout stays the honest rate and the footer keeps the link text.
        double peakUtil = 0;
        foreach (double v in NetworkCard.Values) if (double.IsFinite(v) && v > peakUtil) peakUtil = v;
        double arcScale = peakUtil > 0 ? peakUtil * 1.25 : 0.01;
        NetworkArcScale = arcScale;
        NetworkArcShare = Math.Clamp(utilization / arcScale * 100.0, 0, 100);

        CompositionUsed = used;
        CompositionCached = cached;
        CompositionFree = free;
        CompositionParts = new[] { used, cached, free };
        CompositionUsedText = $"In use {Format.Bytes(mem.UsedBytes)}";
        CompositionCachedText = $"Cached {Format.Bytes(mem.CachedBytes)}";
        CompositionFreeText = $"Free {Format.Bytes(mem.TotalBytes - mem.UsedBytes - Math.Min(mem.CachedBytes, mem.AvailableBytes))}";

        BandwidthReadText = snapshot.Bandwidth.Live ? Format.Rate(snapshot.Bandwidth.ReadBytesPerSecond) : "—";
        BandwidthLive = snapshot.Bandwidth.Live;
        BandwidthUnitText = snapshot.Bandwidth.Live ? "live read" : "offline";
        BandwidthStatus = snapshot.Bandwidth.Status;
        BandwidthPeakText = snapshot.Bandwidth.TheoreticalPeakBytesPerSecond > 0
            ? Format.Rate(snapshot.Bandwidth.TheoreticalPeakBytesPerSecond)
            : "—";
        BandwidthDetail = snapshot.Bandwidth.Detail;

        // DRAM read waveform — auto-scaled to the observed peak so the trace
        // reads as a graph at any traffic level (idle noise to multi-GB/s).
        _bandwidthHistory.Add(snapshot.Bandwidth.ReadBytesPerSecond);
        BandwidthValues = _bandwidthHistory.Snapshot();
        double bwMax = 0;
        foreach (var v in BandwidthValues) if (v > bwMax) bwMax = v;
        BandwidthScale = Math.Max(bwMax * 1.25, 100.0 * 1024 * 1024);

        // Gauge input for the DRAM ring-donut / segmented-bar variants: the live read
        // against the waveform's own auto-scale, so the ring is alive whenever there
        // is traffic instead of pinned near zero against the theoretical peak. An
        // honest zero when the native counter is offline — never a fabricated fill.
        BandwidthPercent = snapshot.Bandwidth.Live && BandwidthScale > 0
            ? Math.Clamp(snapshot.Bandwidth.ReadBytesPerSecond * 100.0 / BandwidthScale, 0, 100)
            : 0;
        BandwidthPercentText = snapshot.Bandwidth.Live && BandwidthScale > 0 ? $"{BandwidthPercent:0.0}%" : "—";

        var top = snapshot.Processes
            .Where(p => p.Pid > 4)
            .OrderByDescending(p => p.CpuPercent)
            .ThenByDescending(p => p.WorkingSetBytes)
            .Take(8)
            .ToList();

        TopProcesses.Clear();
        foreach (var p in top)
        {
            var row = new ProcessRow();
            row.Update(p, 0, false, false);
            TopProcesses.Add(row);
        }

        TopDestinations.Clear();
        var destinationSource = snapshot.Network.Destinations.Count > 0
            ? snapshot.Network.Destinations.Select(d => d)
            : snapshot.Network.Connections
                .Where(c => c.RemotePort > 0 && c.RemoteAddress != "—" && !IsLoopback(c.RemoteAddress))
                .GroupBy(c => new { c.Pid, c.Protocol, c.RemoteAddress, c.RemotePort })
                .Select(g => new DestinationInfo
                {
                    Key = $"endpoint|{g.Key.Pid}|{g.Key.Protocol}|{g.Key.RemoteAddress}|{g.Key.RemotePort}",
                    Pid = g.Key.Pid,
                    ProcessName = g.First().ProcessName,
                    Protocol = g.Key.Protocol,
                    RemoteAddress = g.Key.RemoteAddress,
                    RemotePort = g.Key.RemotePort,
                    SentBytes = 0,
                    ReceivedBytes = 0,
                    SentRate = 0,
                    ReceivedRate = 0,
                    LastSeen = g.Max(c => c.LastSeen)
                })
                .OrderByDescending(d => d.LastSeen);

        foreach (var d in destinationSource.Where(d => !IsLoopback(d.RemoteAddress)).Take(6))
        {
            var row = new DestinationRow();
            row.Update(d, null);
            TopDestinations.Add(row);
        }
    }

    /// <summary>Refreshes the big CPU-clock hero from the last live/nominal MHz + the unit toggle.</summary>
    private void UpdateClockHero()
    {
        double mhz = _cpuClockMhz;
        if (mhz <= 0)
        {
            CpuClockHeroText = "—";
            CpuClockUnitText = "";
            CpuClockPeakText = "";
            return;
        }
        CpuClockHeroText = _clockUseMhz
            ? mhz.ToString("0", CultureInfo.InvariantCulture)
            : (mhz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
        CpuClockUnitText = _clockUseMhz ? "MHz" : "GHz";
        CpuClockPeakText = _cpuClockPeakMhz > 0
            ? (_clockUseMhz
                ? $"PEAK {_cpuClockPeakMhz:0} MHz"
                : $"PEAK {_cpuClockPeakMhz / 1000.0:0.00} GHz")
            : "";
    }

    /// <summary>RAM speed hero: the fastest module's configured (or rated) transfer rate + generation.</summary>
    private void InitRamSpeed(IReadOnlyList<MemoryModuleInfo> modules)
    {
        if (modules.Count == 0) return;
        var fastest = modules
            .OrderByDescending(m => m.ConfiguredSpeedMtps > 0 ? m.ConfiguredSpeedMtps : m.SpeedMtps)
            .First();
        int mtps = fastest.ConfiguredSpeedMtps > 0 ? fastest.ConfiguredSpeedMtps : fastest.SpeedMtps;
        if (mtps <= 0) return;
        RamSpeedHeroText = mtps.ToString("0", CultureInfo.InvariantCulture);
        RamSpeedUnitText = "MT/s";
        RamTypeText = string.IsNullOrWhiteSpace(fastest.MemoryType) ? "" : fastest.MemoryType.ToUpperInvariant();
    }

    /// <summary>RESET LAYOUT: restore every card's default visualization style (storage already cleared).</summary>
    public void ResetVizStyles()
    {
        MemStyle.ResetToDefault();
        CpuStyle.ResetToDefault();
        NetStyle.ResetToDefault();
        MatrixStyle.ResetToDefault();
        ThermalStyle.ResetToDefault();
        GpuStyle.ResetToDefault();
        DramStyle.ResetToDefault();
    }

    private static string BuildRamConfig(IReadOnlyList<MemoryModuleInfo> modules)
    {
        if (modules.Count == 0) return "RAM timing unavailable";
        var fastest = modules
            .OrderByDescending(m => m.ConfiguredSpeedMtps > 0 ? m.ConfiguredSpeedMtps : m.SpeedMtps)
            .First();
        int mtps = fastest.ConfiguredSpeedMtps > 0 ? fastest.ConfiguredSpeedMtps : fastest.SpeedMtps;
        if (mtps <= 0) return $"{modules.Count} modules · clock unknown";
        string type = string.IsNullOrWhiteSpace(fastest.MemoryType) ? "RAM" : fastest.MemoryType;
        return $"{type}-{mtps} · {mtps / 2} MHz clock · {modules.Count} modules";
    }

    private static bool IsLoopback(string address)
        => address == "127.0.0.1" || address == "::1" || address.StartsWith("127.", StringComparison.Ordinal);
}

using System.Collections.ObjectModel;
using Rackster.App.Models;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public sealed class MemoryViewModel : PageViewModelBase
{
    private readonly TelemetryEngine _engine;
    private readonly RingBuffer _usedHistory = new(120);
    private readonly RingBuffer _commitHistory = new(120);
    private readonly RingBuffer _bandwidthHistory = new(120);

    private double _bandwidthScale = 1e8;
    private double _usedPercent;
    private string _usedPercentText = "—";
    private string _totalText = "—";
    private string _usedText = "—";
    private string _availableText = "—";
    private string _cachedText = "—";
    private string _commitText = "—";
    private string _commitLimitText = "—";
    private string _pageFaultsText = "—";
    private string _hardFaultsText = "—";
    private double[] _usedValues = Array.Empty<double>();
    private double[] _commitValues = Array.Empty<double>();
    private double[] _bandwidthValues = Array.Empty<double>();
    private double _compositionUsed;
    private double _compositionCached;
    private double _compositionFree;
    private string _bandwidthReadText = "—";
    private string _bandwidthStatus = "";
    private string _bandwidthPeakText = "—";
    private string _bandwidthDetail = "";
    private string _probeText = "—";
    private bool _isProbing;
    private string _ramConfigText = "";
    private bool _bandwidthLive;
    private string _bandwidthUnitText = "offline";

    public override string Title => "Memory";
    public override string Subtitle => "Physical memory composition, commit pressure and DRAM read bandwidth";

    public ObservableCollection<ProcessRow> TopMemoryProcesses { get; } = new();

    public double UsedPercent { get => _usedPercent; private set => SetProperty(ref _usedPercent, value); }
    public string UsedPercentText { get => _usedPercentText; private set => SetProperty(ref _usedPercentText, value); }
    public string TotalText { get => _totalText; private set => SetProperty(ref _totalText, value); }
    public string UsedText { get => _usedText; private set => SetProperty(ref _usedText, value); }
    public string AvailableText { get => _availableText; private set => SetProperty(ref _availableText, value); }
    public string CachedText { get => _cachedText; private set => SetProperty(ref _cachedText, value); }
    public string CommitText { get => _commitText; private set => SetProperty(ref _commitText, value); }
    public string CommitLimitText { get => _commitLimitText; private set => SetProperty(ref _commitLimitText, value); }
    public string PageFaultsText { get => _pageFaultsText; private set => SetProperty(ref _pageFaultsText, value); }
    public string HardFaultsText { get => _hardFaultsText; private set => SetProperty(ref _hardFaultsText, value); }
    public double[] UsedValues { get => _usedValues; private set => SetProperty(ref _usedValues, value); }
    public double[] CommitValues { get => _commitValues; private set => SetProperty(ref _commitValues, value); }
    public double[] BandwidthValues { get => _bandwidthValues; private set => SetProperty(ref _bandwidthValues, value); }
    public double BandwidthScale { get => _bandwidthScale; private set => SetProperty(ref _bandwidthScale, value); }
    public double CompositionUsed { get => _compositionUsed; private set => SetProperty(ref _compositionUsed, value); }
    public double CompositionCached { get => _compositionCached; private set => SetProperty(ref _compositionCached, value); }
    public double CompositionFree { get => _compositionFree; private set => SetProperty(ref _compositionFree, value); }
    public string BandwidthReadText { get => _bandwidthReadText; private set => SetProperty(ref _bandwidthReadText, value); }
    public string BandwidthStatus { get => _bandwidthStatus; private set => SetProperty(ref _bandwidthStatus, value); }
    public string BandwidthPeakText { get => _bandwidthPeakText; private set => SetProperty(ref _bandwidthPeakText, value); }
    public string BandwidthDetail { get => _bandwidthDetail; private set => SetProperty(ref _bandwidthDetail, value); }
    public string ProbeText { get => _probeText; private set => SetProperty(ref _probeText, value); }
    public bool IsProbing { get => _isProbing; private set => SetProperty(ref _isProbing, value); }
    public string RamConfigText { get => _ramConfigText; private set => SetProperty(ref _ramConfigText, value); }
    public bool BandwidthLive { get => _bandwidthLive; private set => SetProperty(ref _bandwidthLive, value); }
    public string BandwidthUnitText { get => _bandwidthUnitText; private set => SetProperty(ref _bandwidthUnitText, value); }

    public AsyncRelayCommand ProbeCommand { get; }

    public MemoryViewModel(TelemetryEngine engine)
    {
        _engine = engine;
        RamConfigText = BuildRamConfig(engine.Facts.MemoryModules);
        ProbeCommand = new AsyncRelayCommand(async () =>
        {
            IsProbing = true;
            SetMessage("Running cache-busting memory probe (read / write / copy, ~2 s)…");
            try
            {
                var result = await _engine.ProbeBandwidthAsync();
                ProbeText = $"R {Format.Rate(result.ReadBytesPerSecond)} · W {Format.Rate(result.WriteBytesPerSecond)} · C {Format.Rate(result.CopyBytesPerSecond)}";
                SetMessage($"DRAM bandwidth measured with {result.Threads} threads · {result.WorkingSetBytes / 1e6:0} MB working set — " +
                           $"read {Format.Rate(result.ReadBytesPerSecond)}, write {Format.Rate(result.WriteBytesPerSecond)}, " +
                           $"copy {Format.Rate(result.CopyBytesPerSecond)}. Local probe, not system-wide live traffic.");
            }
            catch (Exception ex)
            {
                SetMessage("Probe failed: " + ex.Message);
            }
            finally
            {
                IsProbing = false;
            }
        });
    }

    public void Apply(SystemSnapshot snapshot)
    {
        var mem = snapshot.Memory;
        UsedPercent = mem.UsedPercent;
        UsedPercentText = Format.Percent(mem.UsedPercent);
        TotalText = Format.Bytes(mem.TotalBytes);
        UsedText = Format.Bytes(mem.UsedBytes);
        AvailableText = Format.Bytes(mem.AvailableBytes);
        CachedText = Format.Bytes(mem.CachedBytes);
        CommitText = Format.Bytes(mem.CommitBytes);
        CommitLimitText = Format.Bytes(mem.CommitLimitBytes);
        PageFaultsText = mem.PagingCountersAvailable ? Format.Number((long)mem.PageFaultsPerSecond) + "/s" : "—";
        HardFaultsText = mem.PagingCountersAvailable ? Format.Number((long)mem.PagesInputPerSecond) + "/s" : "—";

        _usedHistory.Add(mem.UsedPercent);
        double commitPercent = mem.CommitLimitBytes > 0 ? mem.CommitBytes * 100.0 / mem.CommitLimitBytes : 0;
        _commitHistory.Add(Math.Clamp(commitPercent, 0, 100));
        _bandwidthHistory.Add(snapshot.Bandwidth.ReadBytesPerSecond);
        UsedValues = _usedHistory.Snapshot();
        CommitValues = _commitHistory.Snapshot();
        BandwidthValues = _bandwidthHistory.Snapshot();
        double bwMax = 0;
        foreach (var v in BandwidthValues) if (v > bwMax) bwMax = v;
        BandwidthScale = Math.Max(bwMax * 1.25, 100.0 * 1024 * 1024);

        double total = Math.Max(1, mem.TotalBytes);
        double used = Math.Clamp(mem.UsedBytes * 100.0 / total, 0, 100);
        double cached = Math.Clamp(mem.CachedBytes * 100.0 / total, 0, Math.Max(0, 100 - used));
        CompositionUsed = used;
        CompositionCached = cached;
        CompositionFree = Math.Max(0, 100 - used - cached);

        BandwidthReadText = snapshot.Bandwidth.Live ? Format.Rate(snapshot.Bandwidth.ReadBytesPerSecond) : "—";
        BandwidthLive = snapshot.Bandwidth.Live;
        BandwidthUnitText = snapshot.Bandwidth.Live ? "live read" : "offline";
        BandwidthStatus = snapshot.Bandwidth.Status;
        BandwidthPeakText = snapshot.Bandwidth.TheoreticalPeakBytesPerSecond > 0
            ? Format.Rate(snapshot.Bandwidth.TheoreticalPeakBytesPerSecond)
            : "—";
        BandwidthDetail = snapshot.Bandwidth.Detail;
        // ProbeText is owned by ProbeCommand (R/W/C composite); the snapshot
        // tick must not clobber it with a single stale value.

        TopMemoryProcesses.Clear();
        foreach (var p in snapshot.Processes.Where(p => p.Pid > 4).OrderByDescending(p => p.WorkingSetBytes).Take(10))
        {
            var row = new ProcessRow();
            row.Update(p, 0, false, false);
            TopMemoryProcesses.Add(row);
        }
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
}

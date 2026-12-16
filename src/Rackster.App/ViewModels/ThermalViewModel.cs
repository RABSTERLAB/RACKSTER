using System.Collections.ObjectModel;
using Rackster.App.Models;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

/// <summary>
/// One thermal/power gauge tile. Updated in place so the gauge's session peak-hold
/// survives the sensor cadence. Gated or absent sensors get a badge row instead —
/// never a silent dash, never a fake reading.
/// </summary>
public sealed class ThermalGaugeRow : ObservableObject
{
    public required string Label { get; init; }
    public required double MaxValue { get; init; }
    public double ElevatedAt { get; init; }
    public double CriticalAt { get; init; }

    private string _valueText = "—";
    public string ValueText { get => _valueText; set => SetProperty(ref _valueText, value); }

    private double _value;
    public double Value { get => _value; set { if (SetProperty(ref _value, value)) Level = Classify(); } }

    private string _level = "nominal";
    public string Level { get => _level; private set => SetProperty(ref _level, value); }

    private string _unit = "";
    public string Unit { get => _unit; set => SetProperty(ref _unit, value); }

    private string? _badge;
    public string? Badge
    {
        get => _badge;
        set { if (SetProperty(ref _badge, value)) Raise(nameof(IsBadge)); }
    }
    public bool IsBadge => Badge is not null;

    private bool _isDetached;
    /// <summary>True while this row's card lives in a detached window: the
    /// source slot collapses (template trigger) and re-docking clears the flag.
    /// The window's clone binds this same row, so it stays live either way.</summary>
    public bool IsDetached { get => _isDetached; set => SetProperty(ref _isDetached, value); }

    // Rolling trace for the wall tile's mini sparkline (last 60 samples).
    private readonly RingBuffer _history = new(60);
    private double[] _sparkValues = Array.Empty<double>();
    public double[] SparkValues { get => _sparkValues; private set => SetProperty(ref _sparkValues, value); }

    private string Classify()
    {
        if (CriticalAt > 0 && _value >= CriticalAt) return "critical";
        if (ElevatedAt > 0 && _value >= ElevatedAt) return "elevated";
        return "nominal";
    }

    public static ThermalGaugeRow Live(string label, double max, double elevatedAt, double criticalAt, string unit, double value)
        => new() { Label = label, MaxValue = max, ElevatedAt = elevatedAt, CriticalAt = criticalAt, Unit = unit, Value = value, ValueText = value.ToString("0.0") };

    public static ThermalGaugeRow Gated(string label, string badge)
        => new() { Label = label, MaxValue = 100, Badge = badge };

    public void Update(double value)
    {
        Badge = null;
        Value = value;
        ValueText = value.ToString("0.0");
        _history.Add(value);
        SparkValues = _history.Snapshot();
    }

    public void SetBadge(string badge)
    {
        Badge = badge;
        ValueText = "—";
    }
}

/// <summary>
/// Dedicated thermal page split in two: every power reading becomes an elevator
/// shaft, every temperature a tile on the thermal wall. Sources are discovered
/// at runtime (no board-specific names); rows update in place so the wall's
/// sparkline history persists across the sensor cadence.
/// </summary>
public sealed class ThermalViewModel : PageViewModelBase
{
    public override string Title => "Thermal";
    public override string Subtitle => "Temperature and power draw — CPU, GPUs, board super-I/O and drives";

    public ObservableCollection<ThermalGaugeRow> ThermalRows { get; } = new();
    public ObservableCollection<ThermalGaugeRow> PowerRows { get; } = new();

    private string _summaryText = "AWAITING SENSORS";
    public string SummaryText { get => _summaryText; private set => SetProperty(ref _summaryText, value); }

    // Gauge grid column count — auto-tuned to minimize last-row dead space.
    private int _gaugeColumns = 6;
    public int GaugeColumns { get => _gaugeColumns; private set => SetProperty(ref _gaugeColumns, value); }

    // Total draw waveform history (all live power rails summed).
    private readonly RingBuffer _powerHistory = new(120);
    // Session-wide power peak: the rolling buffer ages old maxima out, so the
    // "SESSION" peak must be tracked separately (audit 2026-12-16).
    private double _sessionPowerPeak;
    private double[] _powerTotalValues = Array.Empty<double>();
    private string _powerTotalText = "—";
    private string _powerPeakText = "";
    public double[] PowerTotalValues { get => _powerTotalValues; private set => SetProperty(ref _powerTotalValues, value); }
    public string PowerTotalText { get => _powerTotalText; private set => SetProperty(ref _powerTotalText, value); }
    public string PowerPeakText { get => _powerPeakText; private set => SetProperty(ref _powerPeakText, value); }

    public void ApplyHardware(HardwareSnapshot snapshot)
    {
        var sensors = snapshot.Sensors;
        string gated = snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ";

        var thermal = new List<ThermalGaugeRow>();
        var power = new List<ThermalGaugeRow>();

        // --- CPU: temperature + package power (elevation-gated on most platforms) ---
        AddRow(thermal, Find(sensors, "CPU", "Temperature", "Temperature"), "CPU TEMP", 110, 70, 85, "°C", gated);
        AddRow(power, Find(sensors, "CPU", "Package Power", "Power"), "CPU PWR", 350, 200, 300, "W", gated);

        // --- Graphics: every GPU source detected at runtime (Core / Hot Spot / Memory / Power) ---
        var gpuSources = sensors
            .Where(s => s.Source.StartsWith("GPU", StringComparison.Ordinal))
            .Select(s => s.Source)
            .Distinct()
            .OrderBy(s => s, StringComparer.Ordinal);
        foreach (var src in gpuSources)
        {
            AddRow(thermal, Find(sensors, src, "Core", "Temperature"), $"{src} · CORE", 110, 75, 88, "°C", null);
            AddRow(thermal, Find(sensors, src, "Hot Spot", "Temperature"), $"{src} · HOT SPOT", 115, 90, 100, "°C", null);
            AddRow(thermal, Find(sensors, src, "Memory", "Temperature"), $"{src} · MEMORY", 110, 90, 100, "°C", null);
            AddRow(power, Find(sensors, src, "Power", "Power"), $"{src} · PWR", 450, 300, 380, "W", null);
        }

        // --- Board: LPC super-I/O temperatures (elevation-gated on most boards) ---
        var mbCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sensors)
        {
            if (s.Category == "Temperature" && s.Source == "Motherboard" && s.Value is > 0 && !IsThreshold(s.Name))
                thermal.Add(ThermalGaugeRow.Live(UniqueLabel(s.Name, mbCounts), 100, 70, 85, "°C", s.Value.Value));
        }

        // --- Drives: per-drive temperatures. The composite reading wins when a drive
        //     exposes one; individual sensors only for drives without a composite. ---
        var composites = new Dictionary<string, SensorReading>(StringComparer.OrdinalIgnoreCase);
        var others = new List<SensorReading>();
        foreach (var s in sensors)
        {
            if (s.Category != "Temperature" || s.Value is not > 0 || IsThreshold(s.Name)) continue;
            if (s.Source is "CPU" or "Motherboard" || s.Source.StartsWith("GPU", StringComparison.Ordinal)) continue;
            if (s.Name.Contains("Composite", StringComparison.OrdinalIgnoreCase)) composites[s.Source] = s;
            else others.Add(s);
        }
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in composites.Values)
            thermal.Add(ThermalGaugeRow.Live(UniqueLabel(s.Source, counts), 90, 65, 78, "°C", s.Value.Value));
        foreach (var s in others)
        {
            if (composites.ContainsKey(s.Source)) continue;
            thermal.Add(ThermalGaugeRow.Live(UniqueLabel(s.Source, counts) + " · " + s.Name, 90, 65, 78, "°C", s.Value.Value));
        }

        // --- Empty-state badges (never fail silently) ---
        if (thermal.Count == 0) thermal.Add(ThermalGaugeRow.Gated("THERMAL SENSORS", gated));
        if (power.Count == 0) power.Add(ThermalGaugeRow.Gated("POWER SENSORS", gated));

        Sync(ThermalRows, thermal);
        Sync(PowerRows, power);

        // Auto-tune the gauge grid columns (5–7) to minimize last-row dead space.
        int gaugeCount = ThermalRows.Count;
        int bestCols = 6;
        int bestWaste = int.MaxValue;
        for (int n = 5; n <= 7; n++)
        {
            int waste = (n - gaugeCount % n) % n;
            if (waste < bestWaste) { bestWaste = waste; bestCols = n; }
        }
        GaugeColumns = bestCols;

        // Total draw across all live rails → waveform history.
        double totalNow = 0;
        int liveRails = 0;
        foreach (var r in PowerRows)
            if (!r.IsBadge) { totalNow += r.Value; liveRails++; }
        // No live rail = no measurement: show an honest em-dash instead of a
        // fabricated flat 0 W trace (the user's no-fake-readings rule; audit
        // 2026-12-16). The waveform freezes at its last real sample.
        if (liveRails > 0)
        {
            _powerHistory.Add(totalNow);
            if (totalNow > _sessionPowerPeak) _sessionPowerPeak = totalNow;
            PowerTotalValues = _powerHistory.Snapshot();
            PowerTotalText = $"{totalNow:0.#} W";
        }
        else
        {
            PowerTotalText = "—";
        }
        // Session-wide running maximum (the rolling buffer ages maxima out).
        PowerPeakText = _sessionPowerPeak > 0 ? $"PEAK {_sessionPowerPeak:0.#} W · SESSION" : "";

        // --- Summary strip ---
        int tLive = ThermalRows.Count(r => !r.IsBadge);
        int pLive = PowerRows.Count(r => !r.IsBadge);
        double maxTemp = 0;
        foreach (var r in ThermalRows)
            if (!r.IsBadge && r.Unit == "°C" && r.Value > maxTemp) maxTemp = r.Value;
        double totalPower = 0;
        foreach (var r in PowerRows)
            if (!r.IsBadge) totalPower += r.Value;
        int live = tLive + pLive;
        SummaryText = live > 0
            ? $"{tLive} TEMP · {pLive} POWER · MAX {maxTemp:0.#} °C · {totalPower:0.#} W TOTAL"
            : (snapshot.Elevated ? "NO SENSORS EXPOSED" : "ELEVATION REQ");
        SetMessage(live > 0
            ? $"{live} live sensors · elevator shafts show power draw, the wall shows every temperature."
            : "No thermal/power sensors exposed.");
    }

    private static SensorReading? Find(IReadOnlyList<SensorReading> sensors, string sourcePart, string namePart, string category)
    {
        foreach (var s in sensors)
        {
            if (s.Category == category && s.Value is > 0 && !IsThreshold(s.Name)
                && s.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase)
                && s.Source.Contains(sourcePart, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }

    /// <summary>Adds a live row, or a badge row when the sensor is missing and a
    /// badge was requested (null = skip silently, e.g. optional per-GPU sensors).</summary>
    private static void AddRow(List<ThermalGaugeRow> target, SensorReading? s, string label,
        double max, double elevatedAt, double criticalAt, string unit, string? gatedBadge)
    {
        if (s is not null && s.Value is not null)
            target.Add(ThermalGaugeRow.Live(label, max, elevatedAt, criticalAt, unit, s.Value.Value));
        else if (gatedBadge is not null)
            target.Add(ThermalGaugeRow.Gated(label, gatedBadge));
    }

    // Names that denote a bound/threshold rather than a live reading.
    private static bool IsThreshold(string name)
    {
        string n = name.ToLowerInvariant();
        return n.Contains("max") || n.Contains("limit") || n.Contains("thresh")
            || n.Contains("tjmax") || n.Contains("warning") || n.Contains("critic")
            || n.Contains("throttl");
    }

    private static string UniqueLabel(string model, Dictionary<string, int> counts)
    {
        if (counts.TryGetValue(model, out int n)) { counts[model] = n + 1; return $"{model} #{n + 1}"; }
        counts[model] = 1;
        return model;
    }

    private static void Sync(ObservableCollection<ThermalGaugeRow> target, List<ThermalGaugeRow> desired)
    {
        var existing = new Dictionary<string, ThermalGaugeRow>();
        foreach (var r in target) existing[r.Label] = r;
        var seen = new HashSet<string>();
        foreach (var d in desired)
        {
            seen.Add(d.Label);
            if (existing.TryGetValue(d.Label, out var row))
            {
                if (d.IsBadge) row.SetBadge(d.Badge!);
                else if (row.IsBadge)
                {
                    // Badge -> live promotion: a gated row was built with
                    // placeholders (MaxValue=100, thresholds 0, no unit) and
                    // MaxValue/ElevatedAt/CriticalAt are init-only, so Update()
                    // alone would leave the promoted row unclassified at the
                    // wrong scale forever (audit 2026-12-16). Gated rows never
                    // record history, so replacing loses nothing.
                    int idx = target.IndexOf(row);
                    if (idx >= 0) target[idx] = d;
                    else target.Add(d);
                }
                else row.Update(d.Value);
            }
            else target.Add(d);
        }
        foreach (var stale in target.Where(r => !seen.Contains(r.Label)).ToList())
            target.Remove(stale);
    }
}
using System.Collections.ObjectModel;
using Rackster.App.Models;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public sealed class SystemViewModel : PageViewModelBase
{
    private readonly SystemFacts _facts;
    private HardwareSnapshot _hardware = new() { Available = false, StatusText = "sensors starting…" };

    public override string Title => "System";
    public override string Subtitle => "Hardware inventory, platform facts, live sensors and per-core utilization";

    public ObservableCollection<CoreRow> Cores { get; } = new();
    public ObservableCollection<MemoryModuleRow> Modules { get; } = new();
    public ObservableCollection<VolumeRow> Volumes { get; } = new();
    public ObservableCollection<AdapterRow> Adapters { get; } = new();
    public ObservableCollection<FanRow> Fans { get; } = new();
    public ObservableCollection<SensorRow> SensorReadouts { get; } = new();
    public double[][] CoreHistoryRows { get => _coreHistoryRows; private set => SetProperty(ref _coreHistoryRows, value); }
    private readonly Dictionary<string, VolumeRow> _volumeRows = new();
    private readonly Dictionary<string, AdapterRow> _adapterRows = new();
    private readonly List<CoreRow> _coreRows = new();
    private readonly CoreTelemetryHistory _coreHistory = new(60);
    private double[][] _coreHistoryRows = Array.Empty<double[]>();
    private string _clockText = "";
    private string _ramConfigText = "";

    public HardwareSnapshot Hardware
    {
        get => _hardware;
        private set => SetProperty(ref _hardware, value);
    }

    public string CpuName => _facts.CpuName;
    public string CpuVendor => _facts.CpuVendor;
    public string CoreText => $"{_facts.PhysicalCores} physical cores · {_facts.LogicalProcessors} logical processors";
    public string NominalMhzText => Format.Mhz(_facts.NominalMhz);
    public string ClockText { get => _clockText; private set => SetProperty(ref _clockText, value); }
    public string RamConfigText { get => _ramConfigText; private set => SetProperty(ref _ramConfigText, value); }
    public string OsText => _facts.OsDescription;
    public string MachineName => _facts.MachineName;
    public string UserName => _facts.UserName;
    public bool IsElevated => _facts.IsElevated;
    public string ElevationText => IsElevated ? "Administrator" : "Standard user";
    public string TotalMemoryText => Format.Bytes(_facts.TotalMemoryBytes);
    public string PeakBandwidthText => Format.Rate(SystemInfoService.TheoreticalPeakBytesPerSecond(_facts.MemoryModules));

    public SystemViewModel(SystemFacts facts)
    {
        _facts = facts;
        foreach (var module in facts.MemoryModules)
        {
            Modules.Add(new MemoryModuleRow
            {
                Locator = module.Locator,
                Bank = module.Bank,
                SizeText = Format.Bytes(module.SizeBytes),
                SpeedText = module.ConfiguredSpeedMtps > 0 ? $"{module.ConfiguredSpeedMtps} MT/s" : $"{module.SpeedMtps} MT/s",
                TypeText = module.MemoryType,
                Manufacturer = module.Manufacturer,
                PartNumber = module.PartNumber
            });
        }

        ClockText = $"{Format.Mhz(facts.NominalMhz)} base clock";

        if (facts.MemoryModules.Count > 0)
        {
            var fastest = facts.MemoryModules
                .OrderByDescending(m => m.ConfiguredSpeedMtps > 0 ? m.ConfiguredSpeedMtps : m.SpeedMtps)
                .First();
            int mtps = fastest.ConfiguredSpeedMtps > 0 ? fastest.ConfiguredSpeedMtps : fastest.SpeedMtps;
            int clockMhz = mtps / 2;
            string type = string.IsNullOrWhiteSpace(fastest.MemoryType) ? "RAM" : fastest.MemoryType;
            RamConfigText = $"{type}-{mtps} · {clockMhz} MHz clock · {facts.MemoryModules.Count} modules";
        }
        else
        {
            RamConfigText = "RAM timing unavailable";
        }
    }

    public void Apply(SystemSnapshot snapshot)
    {
        var cores = _coreHistory.Publish(snapshot.Cpu.PerCorePercent);
        int coreCount = cores.Values.Length;
        if (_coreRows.Count != coreCount)
        {
            Cores.Clear();
            _coreRows.Clear();
            for (int i = 0; i < coreCount; i++)
            {
                var row = new CoreRow();
                _coreRows.Add(row);
                Cores.Add(row);
            }
        }
        for (int i = 0; i < coreCount; i++)
            _coreRows[i].Update(i, cores.Values[i]);

        CoreHistoryRows = cores.History;

        ClockText = snapshot.Cpu.CurrentMhz > 0
            ? $"{Format.Mhz(snapshot.Cpu.CurrentMhz)} live · {Format.Mhz(_facts.NominalMhz)} base"
            : $"{Format.Mhz(_facts.NominalMhz)} base clock";

        var seenVolumes = new HashSet<string>();
        foreach (var volume in snapshot.Disk.Volumes)
        {
            seenVolumes.Add(volume.Name);
            if (!_volumeRows.TryGetValue(volume.Name, out var row))
            {
                row = new VolumeRow();
                _volumeRows[volume.Name] = row;
                Volumes.Add(row);
            }
            row.Update(volume);
        }
        foreach (var name in _volumeRows.Keys.Where(k => !seenVolumes.Contains(k)).ToList())
        {
            Volumes.Remove(_volumeRows[name]);
            _volumeRows.Remove(name);
        }

        var seenAdapters = new HashSet<string>();
        foreach (var adapter in snapshot.Network.Adapters)
        {
            seenAdapters.Add(adapter.Id);
            if (!_adapterRows.TryGetValue(adapter.Id, out var row))
            {
                row = new AdapterRow();
                _adapterRows[adapter.Id] = row;
                Adapters.Add(row);
            }
            row.Update(adapter);
        }
        foreach (var id in _adapterRows.Keys.Where(k => !seenAdapters.Contains(k)).ToList())
        {
            Adapters.Remove(_adapterRows[id]);
            _adapterRows.Remove(id);
        }
    }

    /// <summary>Applies a hardware sensor snapshot (raised from the sensor poll thread via the dispatcher).</summary>
    public void ApplyHardware(HardwareSnapshot snapshot)
    {
        Hardware = snapshot;
        RebuildFans(snapshot);
        RebuildSensorReadouts(snapshot);
    }

    private void RebuildSensorReadouts(HardwareSnapshot snapshot)
    {
        var rows = new List<SensorRow>();
        foreach (var s in snapshot.Sensors)
        {
            if (s.Value is not { } v) continue;
            if (s.Category is not ("Temperature" or "Power" or "Voltage" or "Clock" or "Load")) continue;
            // Max/limit/threshold metrics are bounds, not actual readings — surfacing them
            // alongside real temps reads as "warning temperature as actual temperature".
            if (IsThresholdMetric(s.Name)) continue;

            string label = s.Source == "CPU" ? s.Name : $"{s.Source} · {s.Name}";
            string level = "nominal";
            double barPct = 0;
            bool showBar = s.Category == "Temperature" || s.Category == "Load";

            if (s.Category == "Temperature")
            {
                level = v >= 80 ? "critical" : v >= 60 ? "elevated" : "nominal";
                barPct = Math.Clamp(v, 0, 100);
            }
            else if (s.Category == "Load")
            {
                level = v >= 90 ? "critical" : v >= 70 ? "elevated" : "nominal";
                barPct = Math.Clamp(v, 0, 100);
            }

            string valueText = s.Category switch
            {
                "Voltage" => v.ToString("0.00"),
                "Clock" => v.ToString("0"),
                "Power" => v.ToString("0.0"),
                _ => v.ToString("0")
            };

            rows.Add(new SensorRow
            {
                Label = label,
                ValueText = valueText,
                Unit = s.Unit ?? "",
                Level = level,
                ShowBar = showBar,
                BarPercent = barPct
            });
        }

        // Guide: never fake readings, never fail silently. Headline sensors that are
        // elevation-gated or unexposed get a styled status badge instead of vanishing.
        bool hasPackagePower = false;
        foreach (var r in rows)
            if (r.Label.Contains("Package Power", StringComparison.OrdinalIgnoreCase)) { hasPackagePower = true; break; }
        if (!hasPackagePower)
            rows.Add(MakeBadgeRow("CPU · PACKAGE POWER", snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ"));

        // CPU package temperature is elevation-gated on AMD (reads 0 un-elevated and
        // is dropped at the source) — surface the gate instead of a silent gap.
        bool hasCpuTemp = false;
        foreach (var r in rows)
            if (r.Label.Contains("CPU Temperature", StringComparison.OrdinalIgnoreCase)) { hasCpuTemp = true; break; }
        if (!hasCpuTemp)
            rows.Add(MakeBadgeRow("CPU · CPU TEMPERATURE", snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ"));

        bool hasMbTemp = false;
        foreach (var s in snapshot.Sensors)
            // Same filter the row builder applies (threshold/bound sensors are
            // not readings): scanning the RAW list let a "Thermal Limit"
            // pseudo-sensor suppress the badge while no MB temperature row was
            // actually added - the exact silent gap this block exists to
            // prevent (audit 2026-12-16).
            if (s.Source == "Motherboard" && s.Category == "Temperature" && s.Value is > 0
                && !IsThresholdMetric(s.Name)) { hasMbTemp = true; break; }
        if (!hasMbTemp)
            rows.Add(MakeBadgeRow("MB · TEMP SENSORS", snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ"));

        SensorReadouts.Clear();
        foreach (var r in rows) SensorReadouts.Add(r);
    }

    private static SensorRow MakeBadgeRow(string label, string badge) => new()
    {
        Label = label,
        ValueText = string.Empty,
        Unit = string.Empty,
        Level = "nominal",
        ShowBar = false,
        BarPercent = 0,
        Badge = badge
    };

    // Names that denote a bound/threshold rather than a live reading (e.g. "CPU Core Max",
    // "Thermal Limit", "TjMax"). These must not be rendered as if they were actual temps.
    private static bool IsThresholdMetric(string name)
    {
        string n = name.ToLowerInvariant();
        return n.Contains("max") || n.Contains("limit") || n.Contains("thresh")
            || n.Contains("tjmax") || n.Contains("warning") || n.Contains("critic")
            || n.Contains("throttl");
    }

    private void RebuildFans(HardwareSnapshot snapshot) => FanTelemetry.Sync(Fans, snapshot);
}

/// <summary>A fan reading paired with its PWM duty cycle, for the turbine gauges.</summary>
public sealed class FanRow : ObservableObject
{
    private double? _rpm;
    private double? _pwm;

    public string Name { get; set; } = "";
    public string Source { get; set; } = "";

    /// <summary>Non-null = elevation-gated or not exposed; the turbine card shows a
    /// badge instead of a spinning rotor (never fail silently).</summary>
    public string? Badge { get; init; }
    public bool IsBadge => Badge is not null;

    /// <summary>Mark a fan slot that is elevation-gated or not exposed by this board
    /// so the turbine grid shows a styled badge instead of silently omitting it.</summary>
    public static FanRow BadgeRow(string source, string name, string badge) => new()
    {
        Source = source,
        Name = name,
        Rpm = null,
        Pwm = null,
        Badge = badge
    };

    public double? Rpm      // null = sensor unavailable (distinct from a true 0 RPM)
    {
        get => _rpm;
        set { if (SetProperty(ref _rpm, value)) { Raise(nameof(RpmOrZero)); Raise(nameof(RpmText)); Raise(nameof(DetailText)); } }
    }

    public double? Pwm
    {
        get => _pwm;
        set { if (SetProperty(ref _pwm, value)) { Raise(nameof(PwmText)); Raise(nameof(DetailText)); } }
    }

    public double RpmOrZero => Rpm ?? 0;
    public string RpmText => Badge is not null ? Badge : Rpm is null ? "N/A" : Rpm > 1 ? $"{Rpm:0} RPM" : "ZERO-RPM MODE";
    public string PwmText => Badge is not null ? "" : Pwm is >= 0 and <= 100 ? $"PWM {Pwm:0}%" : "PWM unavailable";
    /// <summary>Full identity line - the fan tile tooltip. Unknown duty does not mean automatic control.</summary>
    public string DetailText => IsBadge ? $"{Label} · {RpmText}" : $"{Label} · {RpmText} · {PwmText}";
    public string Label => $"{Source} · {Name}";

    public void UpdateFrom(FanRow other)
    {
        Rpm = other.Rpm;   // setters raise RpmOrZero + RpmText so bindings refresh live
        Pwm = other.Pwm;   // raises PwmText
    }
}

/// <summary>A single hardware sensor readout for the thermal/power grid.</summary>
public sealed class SensorRow
{
    public required string Label { get; init; }
    public required string ValueText { get; init; }
    public required string Unit { get; init; }
    public required string Level { get; init; }   // nominal | elevated | critical
    public bool ShowBar { get; init; }
    public double BarPercent { get; init; }

    /// <summary>Non-null marks a status row that can't show a live value:
    /// "ELEVATION REQ" (gated behind admin), "NO SENSOR" (not exposed), or
    /// "STANDBY" (no reading yet). Rendered as a styled HUD badge, never a dash.</summary>
    public string? Badge { get; init; }
    public bool IsBadge => Badge is not null;
}

/// <summary>Shared fan-telemetry sync: pairs Fan sensors with their PWM and updates a
/// collection in place so turbine gauges (and their spin animation) persist across ticks.</summary>
public static class FanTelemetry
{
    public static void Sync(System.Collections.ObjectModel.ObservableCollection<FanRow> target, HardwareSnapshot snapshot)
    {
        // PWM lookup built once (avoids an O(fans × sensors) linear scan per tick).
        var pwmByFan = new Dictionary<(string Source, string Name), double?>();
        foreach (var s in snapshot.Sensors)
            if (s.Category == "PWM")
                pwmByFan[(s.Source, s.Name)] = s.Value;

        var desired = new List<FanRow>();
        foreach (var fan in snapshot.Sensors)
        {
            if (fan.Category != "Fan") continue;
            pwmByFan.TryGetValue((fan.Source, fan.Name), out var pwm);
            desired.Add(new FanRow { Name = fan.Name, Source = fan.Source, Rpm = fan.Value, Pwm = pwm });
        }

        var existing = new Dictionary<(string, string), FanRow>();
        foreach (var r in target) existing[(r.Source, r.Name)] = r;

        var seen = new HashSet<(string, string)>();
        foreach (var d in desired)
        {
            var key = (d.Source, d.Name);
            seen.Add(key);
            if (existing.TryGetValue(key, out var row))
                row.UpdateFrom(d);
            else
                target.Add(d);
        }

        // Chassis/motherboard fans live behind the sensor driver's elevation gate on
        // most boards. When none are reported, show a badge row instead of silently
        // listing only GPU fans (guide: never fail silently).
        bool hasMbFan = false;
        foreach (var d in desired)
            if (d.Source == "Motherboard") { hasMbFan = true; break; }
        if (!hasMbFan)
        {
            var badgeKey = ("Motherboard", "CHASSIS FANS");
            seen.Add(badgeKey);
            if (!existing.TryGetValue(badgeKey, out var badgeRow))
                target.Add(FanRow.BadgeRow("Motherboard", "CHASSIS FANS",
                    snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ"));
        }

        foreach (var key in existing.Keys.Where(k => !seen.Contains(k)).ToList())
            target.Remove(existing[key]);
    }
}

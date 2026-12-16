using System.Collections.ObjectModel;
using Rackster.App.Models;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

/// <summary>
/// Dedicated fan telemetry page: every fan the system exposes, grouped chassis
/// (super-I/O) and graphics. RPM + duty cycle only — Rackster reads fans, it
/// never controls them. Collections update in place so turbine gauges keep
/// spinning smoothly across the sensor cadence.
/// </summary>
public sealed class FansViewModel : PageViewModelBase
{
    public override string Title => "Fans";
    public override string Subtitle => "Every fan in the system — live RPM and duty cycle, readings only";

    public ObservableCollection<FanRow> ChassisFans { get; } = new();
    public ObservableCollection<FanRow> GpuFans { get; } = new();

    private string _summaryText = "AWAITING SENSORS";
    public string SummaryText { get => _summaryText; private set => SetProperty(ref _summaryText, value); }

    private double[] _fanRpmValues = Array.Empty<double>();
    private string[] _fanRpmLabels = Array.Empty<string>();
    public double[] FanRpmValues { get => _fanRpmValues; private set => SetProperty(ref _fanRpmValues, value); }
    public string[] FanRpmLabels { get => _fanRpmLabels; private set => SetProperty(ref _fanRpmLabels, value); }

    public void ApplyHardware(HardwareSnapshot snapshot)
    {
        var pwm = new Dictionary<(string Source, string Name), double?>();
        foreach (var s in snapshot.Sensors)
            if (s.Category == "PWM") pwm[(s.Source, s.Name)] = s.Value;

        SyncCollection(ChassisFans, snapshot, pwm, s => s.Source == "Motherboard",
            "SUPER-I/O", "CHASSIS & PUMP FANS", snapshot.Elevated ? "NO SENSOR" : "ELEVATION REQ");
        SyncCollection(GpuFans, snapshot, pwm, s => s.Source.StartsWith("GPU", StringComparison.Ordinal),
            "GRAPHICS", "GPU FANS", "NO SENSOR");

        var all = ChassisFans.Where(f => !f.IsBadge).Concat(GpuFans.Where(f => !f.IsBadge)).ToList();
        FanRpmValues = all.Select(f => f.RpmOrZero).ToArray();
        FanRpmLabels = all.Select(f => $"{ShortSource(f.Source)} {f.Name}").ToArray();
        if (all.Count == 0)
        {
            SummaryText = snapshot.Elevated ? "NO FAN SENSORS EXPOSED" : "ELEVATION REQ — SUPER-I/O FANS";
            SetMessage("Fan sensors unavailable.");
            return;
        }
        double max = all.Max(f => f.RpmOrZero);
        int stopped = all.Count(f => f.Rpm is 0);
        SummaryText = $"{all.Count} FANS · MAX {max:0} RPM" + (stopped > 0 ? $" · {stopped} ZERO-RPM" : "");
        SetMessage($"{all.Count} fans live · RPM and duty cycle only — readings, never control.");
    }

    private static void SyncCollection(ObservableCollection<FanRow> target, HardwareSnapshot snapshot,
        Dictionary<(string Source, string Name), double?> pwm, Func<SensorReading, bool> predicate,
        string badgeSource, string badgeName, string emptyBadge)
    {
        var desired = new List<FanRow>();
        foreach (var s in snapshot.Sensors)
        {
            if (s.Category != "Fan" || !predicate(s)) continue;
            pwm.TryGetValue((s.Source, s.Name), out var duty);
            desired.Add(new FanRow { Name = s.Name, Source = s.Source, Rpm = s.Value, Pwm = duty });
        }
        desired.Sort((a, b) =>
        {
            int c = string.Compare(a.Source, b.Source, StringComparison.Ordinal);
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });

        var existing = new Dictionary<(string, string), FanRow>();
        foreach (var r in target) existing[(r.Source, r.Name)] = r;
        var seen = new HashSet<(string, string)>();
        foreach (var d in desired)
        {
            var key = (d.Source, d.Name);
            seen.Add(key);
            if (existing.TryGetValue(key, out var row)) row.UpdateFrom(d);
            else target.Add(d);
        }
        if (desired.Count == 0)
        {
            var badgeKey = (badgeSource, badgeName);
            seen.Add(badgeKey);
            if (!existing.TryGetValue(badgeKey, out _))
                target.Add(FanRow.BadgeRow(badgeSource, badgeName, emptyBadge));
        }
        foreach (var key in existing.Keys.Where(k => !seen.Contains(k)).ToList())
            target.Remove(existing[key]);
    }

    /// <summary>Compact source tag for chart labels. Generic display rules only —
    /// source names arrive from the sensor layer at runtime, never baked in.</summary>
    private static string ShortSource(string source) =>
        source == "Motherboard" ? "MB" : source.Replace("GPU ", "GPU");
}
using System;
using System.Collections.Generic;
using System.Linq;
using System.Media;
using Rackster.App.Controls;
using Rackster.App.Models;

namespace Rackster.App.Services;

/// <summary>
/// Threshold alert engine: watches the hardware sensor stream (LHM) and fires
/// an on-screen toast + sound when a critical temperature is crossed.
/// Edge-triggered with hysteresis and a per-metric cooldown, so a sensor
/// hovering near its limit never machine-guns notifications.
///
/// v1 rules mirror the Thermal page's critical language (CPU 85°C, GPU core
/// 88°C) with early-warn hot spots/memory at 97°C. Everything matches sensor
/// Category/Source/Name PATTERNS - never specific hardware - so the app stays
/// system-agnostic (no sensor = no rule = silent, honest).
/// </summary>
public static class AlertService
{
    /// <summary>Alerts are edge-triggered: one toast per excursion above the
    /// threshold, re-armed once the metric cools below (threshold - hysteresis).
    /// The cooldown gates only RE-alerts after a re-arm, so a metric pinned hot
    /// never nags - one toast per excursion, by design (audit 2026-12-16 doc
    /// fix: the old "once per window" wording described behavior this code
    /// never had).</summary>
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    /// <summary>Re-arm once the metric drops this far below the threshold.</summary>
    private const double Hysteresis = 4.0;

    private sealed class MetricState
    {
        public bool Fired;
        public DateTime LastFire = DateTime.MinValue;
    }

    private static readonly Dictionary<string, MetricState> _states = new();

    private static bool _enabled = true;
    private static bool _sound = true;

    public static void Configure(bool enabled, bool sound)
    {
        _enabled = enabled;
        _sound = sound;
    }

    /// <summary>Evaluate one hardware snapshot (UI thread - called from the
    /// telemetry dispatch in MainViewModel.OnHardwareSnapshot).</summary>
    public static void EvaluateHardware(HardwareSnapshot snapshot)
    {
        if (!_enabled || snapshot is null) return;

        // CPU package temperature (hottest matching reading).
        double cpu = Hottest(snapshot, "CPU");
        if (cpu > 0)
            Check("cpu-temp", cpu, 85, "CPU OVERHEAT",
                $"CPU temperature {cpu:0}°C — above the 85°C critical threshold");

        // Every detected GPU: core / hot spot / memory temperature.
        foreach (string src in snapshot.Sensors
                     .Where(s => s.Category == "Temperature"
                                 && s.Source.StartsWith("GPU", StringComparison.Ordinal)
                                 && s.Value is > 0)
                     .Select(s => s.Source)
                     .Distinct())
        {
            double core = Find(snapshot, src, "Core");
            double hot = Find(snapshot, src, "Hot Spot");
            double mem = Find(snapshot, src, "Memory");

            if (core > 0)
                Check($"gpu-core:{src}", core, 88, $"{src} OVERHEAT",
                    $"{src} core temperature {core:0}°C — above the 88°C critical threshold");
            if (hot > 0)
                Check($"gpu-hot:{src}", hot, 97, $"{src} HOT SPOT",
                    $"{src} hot spot {hot:0}°C — thermal throttling imminent");
            if (mem > 0)
                Check($"gpu-mem:{src}", mem, 97, $"{src} MEMORY TEMP",
                    $"{src} memory temperature {mem:0}°C — above the safe limit");
        }
    }

    /// <summary>Hottest CPU temperature reading (threshold pseudo-sensors excluded).</summary>
    private static double Hottest(HardwareSnapshot s, string source) =>
        s.Sensors.Where(x => x.Category == "Temperature"
                             && x.Source == source
                             && !IsThreshold(x.Name)
                             && x.Value is > 0)
                 .Select(x => x.Value!.Value)
                 .DefaultIfEmpty(0)
                 .Max();

    /// <summary>Hottest reading of one GPU sensor by name part (Core / Hot Spot / Memory).</summary>
    private static double Find(HardwareSnapshot s, string source, string namePart) =>
        s.Sensors.Where(x => x.Category == "Temperature"
                             && x.Source == source
                             && x.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase)
                             && !IsThreshold(x.Name)
                             && x.Value is > 0)
                 .Select(x => x.Value!.Value)
                 .DefaultIfEmpty(0)
                 .Max();

    // Trip-point pseudo-sensors (warning/critical thresholds reported as
    // "sensors" by some LPC chips) are configuration, not readings. The
    // critical token was missing while the comment claimed it (audit
    // 2026-12-16): a "Core Critical" trip point could fire a false overheat.
    private static bool IsThreshold(string name) =>
        name.Contains("threshold", StringComparison.OrdinalIgnoreCase)
        || name.Contains("warning", StringComparison.OrdinalIgnoreCase)
        || name.Contains("critical", StringComparison.OrdinalIgnoreCase);

    private static void Check(string key, double value, double threshold, string title, string detail)
    {
        if (!_states.TryGetValue(key, out MetricState? st))
        {
            st = new MetricState();
            _states[key] = st;
        }

        if (value >= threshold)
        {
            // UtcNow, not local: a DST fall-back made Now - LastFire negative
            // and silently suppressed re-alerts for up to an hour (audit
            // 2026-12-16).
            if (!st.Fired && DateTime.UtcNow - st.LastFire >= Cooldown)
            {
                st.Fired = true;
                st.LastFire = DateTime.UtcNow;
                Fire(title, detail);
            }
        }
        else if (value < threshold - Hysteresis)
        {
            st.Fired = false;   // cooled down: re-arm for the next excursion
        }
    }

    /// <summary>Settings TEST button: proves the toast + sound pipeline end to end.</summary>
    public static void TestFire() =>
        Fire("TEST ALERT", "Alert pipeline is working — this is a sample toast.", critical: false);

    private static void Fire(string title, string detail, bool critical = true)
    {
        try
        {
            if (_sound)
            {
                try { SystemSounds.Exclamation.Play(); } catch { /* audio device absent */ }
            }
            AlertToastWindow.Show(title, detail, critical);
        }
        catch
        {
            // Alerts must never take the app down.
        }
    }
}
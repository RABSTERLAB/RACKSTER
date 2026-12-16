using System;
using System.Collections.Generic;
using System.Linq;

namespace Rackster.App.Services;

/// <summary>
/// Persisted free-form arrangement of the Overview page's cards. Each card is keyed by
/// a stable id and stored as [xNorm, y, wNorm, h]: horizontal position/width are
/// fractions of the canvas width — so arrangements remap proportionally across
/// monitors of different widths/aspect ratios — while y/h are absolute in the 940-unit
/// design height (the AdaptiveViewbox keeps the page 940 units tall). Cards missing
/// from the saved layout fall back to their defaults (defined in the 1520-unit
/// reference space). This is the single source of truth for card placement; the view
/// applies <see cref="Resolve"/> on load/resize and persists via <see cref="SaveRect"/>
/// after each drag/resize settles.
/// </summary>
public static class OverviewLayoutStore
{
    /// <summary>Reference width the defaults are defined in.</summary>
    public const double ReferenceWidth = 1520;

    /// <summary>Design height (constant — the AdaptiveViewbox keeps the page 940 units tall).</summary>
    public const double DesignHeight = 940;

    /// <summary>The shell's CARDS menu asked to show/hide an Overview card
    /// (cardId, visible). OverviewView subscribes, applies the visibility and
    /// persists it into SettingsStore.ClosedCards.</summary>
    public static event Action<string, bool>? CardVisibilityRequested;

    public static void RequestCardVisibility(string cardId, bool visible)
    {
        // Local copy + per-handler guard: a handler that unsubscribes
        // mid-invocation or throws must not break the caller (audit 2026-12-16).
        var handler = CardVisibilityRequested;
        if (handler is null) return;
        foreach (Action<string, bool> h in handler.GetInvocationList())
        {
            try { h(cardId, visible); } catch { }
        }
    }

    /// <summary>Default arrangement in reference-space pixels: top row MEM/CPU/NET
    /// gauges, full-width thermal band, bottom row GPU | DRAM | MATRIX (the
    /// arrangement settled on 2026-12-10, baked in as the factory default).</summary>
    public static readonly Dictionary<string, double[]> Defaults = new()
    {
        ["mem"]         = new double[] { 0,    0,   430, 300 },  // MEM.01  Memory Core gauge
        ["cpu"]         = new double[] { 445,  0,   630, 320 },  // SYS.01  CPU Core gauge (centre, larger)
        ["net"]         = new double[] { 1088, 0,   430, 300 },  // NET.01  Network Flow gauge
        ["thermal"]     = new double[] { 0,    328, 1520, 336 }, // THM.01  Thermal & Cooling (full-width tall band)
        ["gpu"]         = new double[] { 0,    672, 603, 264 },  // GPU.01 graphics cards (adaptive 1–4 sub-panels)
        ["dram"]        = new double[] { 610,  672, 444, 268 },  // DRAM ACTIVITY waveform
        ["matrix"]      = new double[] { 1061, 672, 459, 268 },  // SYS.02  Core Matrix heatmap (bottom row)
    };

    /// <summary>Resolve the arrangement to pixel rects for a canvas of the given width.</summary>
    public static Dictionary<string, double[]> Resolve(double canvasWidth)
    {
        if (canvasWidth <= 1) canvasWidth = ReferenceWidth;

        Dictionary<string, double[]>? saved = null;
        try { saved = SettingsStore.Load().OverviewLayout; } catch { saved = null; }

        var result = new Dictionary<string, double[]>();
        foreach (var kv in Defaults)
        {
            if (saved != null && saved.TryGetValue(kv.Key, out var s) && s is { Length: 4 })
                result[kv.Key] = new double[] { s[0] * canvasWidth, s[1], s[2] * canvasWidth, s[3] };
            else
                result[kv.Key] = new double[] { kv.Value[0] / ReferenceWidth * canvasWidth, kv.Value[1],
                                                kv.Value[2] / ReferenceWidth * canvasWidth, kv.Value[3] };
        }
        return result;
    }

    /// <summary>Persist one card's rect (px, at the current canvas width) — stored normalized.</summary>
    public static void SaveRect(string cardId, double canvasWidth, double x, double y, double w, double h)
    {
        // Sanity gate (audit 2026-12-16): a NaN/negative rect from a drag or
        // resize math bug would persist verbatim and poison the layout for
        // every later session. Invalid values are simply not saved.
        if (string.IsNullOrEmpty(cardId)) return;
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) ||
            !double.IsFinite(h) || !double.IsFinite(canvasWidth)) return;
        if (w <= 0 || h <= 0) return;
        try
        {
            var settings = SettingsStore.Load();
            var layout = settings.OverviewLayout ?? new Dictionary<string, double[]>();
            layout[cardId] = new double[]
            {
                canvasWidth > 1 ? x / canvasWidth : 0,
                y,
                canvasWidth > 1 ? w / canvasWidth : 0,
                h
            };
            settings.OverviewLayout = layout;
            SettingsStore.Save(settings);
        }
        catch
        {
            // Best-effort; the arrangement simply won't survive a restart.
        }
    }

    /// <summary>Forget the saved arrangement so the page returns to the defaults.</summary>
    public static void Reset()
    {
        try
        {
            var settings = SettingsStore.Load();
            settings.OverviewLayout = new Dictionary<string, double[]>();
            settings.CardVizStyles = new Dictionary<string, string>();
            SettingsStore.Save(settings);
            // Each notification in its own error boundary via a local copy: a
            // throwing subscriber must not swallow the other notification or
            // block the remaining handlers (audit 2026-12-16).
            Action? reload = ReloadRequested;
            if (reload is not null)
                foreach (Action h in reload.GetInvocationList())
                    try { h(); } catch { }
            Action? styles = StylesResetRequested;
            if (styles is not null)
                foreach (Action h in styles.GetInvocationList())
                    try { h(); } catch { }
        }
        catch
        {
            // Best-effort.
        }
    }

    /// <summary>Raised when the active arrangement changes from outside the page (a preset was
    /// applied, or the layout reset) so the Overview view re-applies it live.</summary>
    public static event Action? ReloadRequested;

    /// <summary>Raised only from <see cref="Reset"/> — the Overview view resets its
    /// in-memory visualization selections when the shell's header chip clears them.</summary>
    public static event Action? StylesResetRequested;

    /// <summary>Saved preset names, in creation order.</summary>
    public static List<string> PresetNames()
    {
        try { return SettingsStore.Load().LayoutPresets?.Keys.ToList() ?? new List<string>(); }
        catch { return new List<string>(); }
    }

    /// <summary>Snapshot the current arrangement under a preset name.</summary>
    public static void SavePreset(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var settings = SettingsStore.Load();
            var presets = settings.LayoutPresets ?? new Dictionary<string, Dictionary<string, double[]>>();
            var snapshot = new Dictionary<string, double[]>();
            // Capture every card's effective rect: the persisted one when the user moved it,
            // otherwise the default — so a preset is a complete, self-contained arrangement.
            var current = settings.OverviewLayout ?? new Dictionary<string, double[]>();
            foreach (var kv in Defaults)
            {
                if (current.TryGetValue(kv.Key, out var r) && r is { Length: 4 })
                    snapshot[kv.Key] = (double[])r.Clone();
                else
                    // Defaults are reference-space pixels: normalise x/w by the reference width,
                    // but y/h are already absolute design units (Resolve uses them verbatim).
                    snapshot[kv.Key] = new double[] { kv.Value[0] / ReferenceWidth, kv.Value[1],
                                                       kv.Value[2] / ReferenceWidth, kv.Value[3] };
            }
            presets[name.Trim()] = snapshot;
            settings.LayoutPresets = presets;
            SettingsStore.Save(settings);
        }
        catch
        {
            // Best-effort.
        }
    }

    /// <summary>Make a saved preset the active arrangement and ask the page to reload.</summary>
    public static void ApplyPreset(string name)
    {
        try
        {
            var settings = SettingsStore.Load();
            // Same normalization SavePreset keys by: a pasted name with
            // surrounding whitespace must still find its preset (audit
            // 2026-12-16 - save trimmed, apply/delete did not).
            name = name?.Trim() ?? "";
            if (name.Length == 0 || settings.LayoutPresets is null ||
                !settings.LayoutPresets.TryGetValue(name, out var layout)) return;
            settings.OverviewLayout = new Dictionary<string, double[]>();
            foreach (var kv in layout)
                if (kv.Value is { Length: 4 })
                    settings.OverviewLayout[kv.Key] = new double[] { kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3] };
            SettingsStore.Save(settings);
            ReloadRequested?.Invoke();
        }
        catch
        {
            // Best-effort.
        }
    }

    /// <summary>Delete a saved preset.</summary>
    public static void DeletePreset(string name)
    {
        try
        {
            var settings = SettingsStore.Load();
            name = name?.Trim() ?? "";
            if (name.Length > 0 && settings.LayoutPresets is not null && settings.LayoutPresets.Remove(name))
                SettingsStore.Save(settings);
        }
        catch
        {
            // Best-effort.
        }
    }

    /// <summary>Saved visualization style for a card, or null when the user hasn't chosen one.</summary>
    public static string? GetVizStyle(string cardId)
    {
        try { return SettingsStore.Load().CardVizStyles is { } m && m.TryGetValue(cardId, out var s) ? s : null; }
        catch { return null; }
    }

    /// <summary>Persist a card's visualization-style selection.</summary>
    public static void SaveVizStyle(string cardId, string styleId)
    {
        try
        {
            var settings = SettingsStore.Load();
            (settings.CardVizStyles ??= new Dictionary<string, string>())[cardId] = styleId;
            SettingsStore.Save(settings);
        }
        catch
        {
            // Best-effort.
        }
    }
}
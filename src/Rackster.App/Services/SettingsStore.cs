using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Rackster.App.Services;

public sealed class AppSettings
{
    public int RefreshMs { get; set; } = 1000;
    public bool ResolveDns { get; set; } = true;
    public bool TreeView { get; set; } = false;
    public string Skin { get; set; } = "midnight";
    public string? Accent { get; set; } = null;
    public string DisplayFace { get; set; } = "rajdhani";

    /// <summary>Per-role colour fine-tuning applied ON TOP of the active skin:
    /// role -> "#RRGGBB". A missing/empty role falls back to the skin default.
    /// Roles: Bg, Panel, Text, Muted, Accent, Amber, Danger. Gauges bind to these
    /// brushes, so an override recolours every gauge live. Persisted with the skin.</summary>
    public Dictionary<string, string> ColorOverrides { get; set; } = new();

    /// <summary>Free-form Overview card arrangement: cardId -> [x, y, width, height]
    /// in the page's 1520x940 design space (scaled by the zoom-to-fit Viewbox).
    /// Empty or missing entries fall back to the store's defaults.</summary>
    public Dictionary<string, double[]> OverviewLayout { get; set; } = new();

    /// <summary>Named saved Overview arrangements: preset name -> cardId->[x,y,w,h] snapshot.
    /// The active arrangement lives in OverviewLayout; presets are switches the user saves
    /// and returns to, so a favourite layout is never lost between launches.</summary>
    public Dictionary<string, Dictionary<string, double[]>> LayoutPresets { get; set; } = new();

    /// <summary>Per-card visualization style: cardId -> styleId (e.g. "cpu" -> "ring-donut").
    /// Missing entries fall back to each card's default style; RESET LAYOUT clears this.</summary>
    public Dictionary<string, string> CardVizStyles { get; set; } = new();

    /// <summary>Active global colour-theme preset id (ThemeService.ColorThemes). "custom"
    /// means the user picked accent/skin manually. The preset is NOT re-applied at startup —
    /// Skin/Accent below already carry its effect.</summary>
    public string ColorTheme { get; set; } = "emerald";

    /// <summary>Card frame mode: "grid" (telemetry borders) | "hud" (borderless) | "glass".</summary>
    public string CardFrame { get; set; } = "grid";

    /// <summary>Peak-hold markers on radial gauges and equalizer bars (sidebar toggle).</summary>
    public bool PeakHold { get; set; } = true;

    /// <summary>Adaptive alert glow: cards tint amber (>75%) / red (>88%, >85°C) under
    /// heavy load (sidebar toggle).</summary>
    public bool AlertGlow { get; set; } = false;

    /// <summary>Threshold alerts: toast + sound when a critical temperature is
    /// crossed (sidebar toggle).</summary>
    public bool AlertsEnabled { get; set; } = true;

    // Phase 6: LAN web dashboard (off by default; enabling binds the port and
    // shows the QR/URL in settings - the token regenerates on every start).
    public bool WebDashboardEnabled { get; set; } = false;
    public int WebDashboardPort { get; set; } = 8765;

    /// <summary>Card ids the user closed (✕ on the card header). Closed cards stay
    /// hidden across launches until restored from the shell's CARDS menu. The
    /// layout itself is untouched - reopening drops the card back where it was.</summary>
    public List<string> ClosedCards { get; set; } = new();
}

public static class SettingsStore
{
    private static string PathFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rackster", "settings.json");

    // Rackster settings are UI-thread state shared by the shell and Overview.
    // One live object prevents an unrelated save from reverting layout, card
    // visibility or visualization changes made by another part of the UI.
    private static AppSettings? _current;
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        if (_current is not null) return _current;
        try
        {
            if (File.Exists(PathFile))
                return _current = Deserialize(File.ReadAllText(PathFile)) ?? new AppSettings();
        }
        catch
        {
            // Corrupt or inaccessible settings fall back to defaults.
        }
        return _current = new AppSettings();
    }

    internal static AppSettings? Deserialize(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json);
        if (settings is null) return null;
        settings.RefreshMs = settings.RefreshMs is > 99 and <= 10000 ? settings.RefreshMs : 1000;
        settings.WebDashboardPort = settings.WebDashboardPort is > 0 and <= 65535 ? settings.WebDashboardPort : 8765;
        // Explicit JSON nulls must not violate the non-nullable annotations:
        // App.OnStartup passes Skin/DisplayFace/CardFrame straight into
        // ThemeService.Apply outside any try/catch, and a hand-edited or
        // foreign export can carry "Skin": null (audit 2026-12-16).
        var defaults = new AppSettings();
        if (string.IsNullOrWhiteSpace(settings.Skin)) settings.Skin = defaults.Skin;
        if (string.IsNullOrWhiteSpace(settings.DisplayFace)) settings.DisplayFace = defaults.DisplayFace;
        if (string.IsNullOrWhiteSpace(settings.ColorTheme)) settings.ColorTheme = defaults.ColorTheme;
        if (string.IsNullOrWhiteSpace(settings.CardFrame)) settings.CardFrame = defaults.CardFrame;
        settings.ColorOverrides ??= new();
        // ColorOverrides flow into ColorConverter at theme-apply time: an
        // unparseable hex would throw THERE, far from the file that caused it.
        // Drop invalid entries; empty values stay (they mean "fall back to the
        // skin default", per the property doc).
        foreach (var kv in settings.ColorOverrides.ToList())
            if (!IsHexColor(kv.Value ?? "")) settings.ColorOverrides.Remove(kv.Key);
        settings.CardVizStyles ??= new();
        settings.ClosedCards ??= new();
        settings.OverviewLayout ??= new();
        settings.LayoutPresets ??= new();

        CleanRects(settings.OverviewLayout);
        foreach (var preset in settings.LayoutPresets.ToArray())
        {
            if (preset.Value is null) settings.LayoutPresets.Remove(preset.Key);
            else CleanRects(preset.Value);
        }
        return settings;
    }

    /// <summary>#RGB / #RGBA / #RRGGBB / #RRGGBAA check for ColorOverrides sanitizing.</summary>
    private static bool IsHexColor(string s)
    {
        if (s.Length == 0) return true;   // empty = no override (legal)
        if (s[0] != '#') return false;
        int digits = s.Length - 1;
        if (digits != 3 && digits != 4 && digits != 6 && digits != 8) return false;
        for (int i = 1; i < s.Length; i++)
        {
            char c = s[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
        }
        return true;
    }

    private static void CleanRects(Dictionary<string, double[]> rects)
    {
        foreach (var entry in rects.ToArray())
        {
            if (entry.Value is not { Length: 4 } r || !r.All(double.IsFinite) ||
                r[0] < 0 || r[0] > 1 || r[1] < 0 || r[1] > OverviewLayoutStore.DesignHeight ||
                r[2] <= 0 || r[2] > 1.01 || r[3] <= 0 || r[3] > OverviewLayoutStore.DesignHeight)
                rects.Remove(entry.Key);
        }
    }

    public static void Save(AppSettings settings) => TrySave(settings);

    internal static bool TrySave(AppSettings settings)
    {
        string path = PathFile;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, WriteOptions));
            File.Move(temp, path, overwrite: true);
            _current = settings;
            return true;
        }
        catch
        {
            return false; // Existing settings file stays in place on a failed write.
        }
        finally
        {
            try { File.Delete(temp); } catch { /* best-effort cleanup */ }
        }
    }
}

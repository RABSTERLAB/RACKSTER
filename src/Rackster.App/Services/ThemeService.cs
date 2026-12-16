using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Services;

public sealed class SkinDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Color Bg { get; init; }
    public required Color Deep { get; init; }
    public required Color Panel { get; init; }
    public required Color PanelAlt { get; init; }
    public required Color Border { get; init; }
    public required Color BorderSoft { get; init; }
    public required Color Text { get; init; }
    public required Color Muted { get; init; }
    public required Color Subtle { get; init; }
    public required Color Accent { get; init; }
    public required Color Blue { get; init; }
    public required Color Amber { get; init; }
    public required Color Danger { get; init; }
    public bool IsLight { get; init; }
}

public static class ThemeService
{
    public static IReadOnlyList<SkinDefinition> Skins { get; } = new SkinDefinition[]
    {
        new SkinDefinition
        {
            // Tactical FUI cockpit: obsidian canvas, electric-cyan HUD, neon-magenta alerts.
            Id = "tactical", Name = "Tactical",
            Bg = C("#05070D"), Deep = C("#030509"), Panel = C("#090D16"), PanelAlt = C("#070A12"),
            Border = C("#0D3B46"), BorderSoft = C("#0A2A33"), Text = C("#F8FAFC"), Muted = C("#6E9BA6"),
            Subtle = C("#3A5A63"), Accent = C("#00F0FF"), Blue = C("#A855F7"), Amber = C("#FFB020"),
            Danger = C("#FF2A85")
        },
        new SkinDefinition
        {
            Id = "midnight", Name = "Midnight",
            Bg = C("#060B12"), Deep = C("#04070C"), Panel = C("#0A141D"), PanelAlt = C("#071018"),
            Border = C("#143038"), BorderSoft = C("#0D1F27"), Text = C("#E9F6F4"), Muted = C("#8FB4B6"),
            Subtle = C("#527176"), Accent = C("#35E0C8"), Blue = C("#4FA9FF"), Amber = C("#FFA245"),
            Danger = C("#FF6B6B")
        },
        new SkinDefinition
        {
            Id = "grafana", Name = "Grafana",
            Bg = C("#111217"), Deep = C("#0D0E12"), Panel = C("#181B20"), PanelAlt = C("#14161B"),
            Border = C("#262A31"), BorderSoft = C("#1C1F25"), Text = C("#E9E9EC"), Muted = C("#A2A6AE"),
            Subtle = C("#6F737C"), Accent = C("#FF9830"), Blue = C("#5794F2"), Amber = C("#FADE2B"),
            Danger = C("#F2495C")
        },
        new SkinDefinition
        {
            Id = "nebula", Name = "Nebula",
            Bg = C("#0B0716"), Deep = C("#070410"), Panel = C("#150E27"), PanelAlt = C("#100A1F"),
            Border = C("#2E1E4E"), BorderSoft = C("#201437"), Text = C("#F1EBFA"), Muted = C("#AC9BCB"),
            Subtle = C("#6F5E93"), Accent = C("#E454FF"), Blue = C("#7D9BFF"), Amber = C("#FFB86B"),
            Danger = C("#FF5470")
        },
        new SkinDefinition
        {
            Id = "phosphor", Name = "Phosphor",
            Bg = C("#040A06"), Deep = C("#020703"), Panel = C("#091509"), PanelAlt = C("#061009"),
            Border = C("#174229"), BorderSoft = C("#0E2718"), Text = C("#DBFFE8"), Muted = C("#83C39D"),
            Subtle = C("#4E7F63"), Accent = C("#3DFF8E"), Blue = C("#46C7FF"), Amber = C("#FFD24A"),
            Danger = C("#FF6B5E")
        },
        new SkinDefinition
        {
            Id = "ember", Name = "Ember",
            Bg = C("#0C0805"), Deep = C("#080503"), Panel = C("#161009"), PanelAlt = C("#110C06"),
            Border = C("#3B2B15"), BorderSoft = C("#251B0D"), Text = C("#FBEFDD"), Muted = C("#C4A87C"),
            Subtle = C("#7F694A"), Accent = C("#FFB000"), Blue = C("#6FB7FF"), Amber = C("#FF7A45"),
            Danger = C("#FF5C5C")
        },
        new SkinDefinition
        {
            Id = "arctic", Name = "Arctic",
            Bg = C("#EDF0F4"), Deep = C("#E3E8EE"), Panel = C("#FFFFFF"), PanelAlt = C("#F4F6F9"),
            Border = C("#D3DAE2"), BorderSoft = C("#E2E7ED"), Text = C("#131A22"), Muted = C("#5C6875"),
            Subtle = C("#8B97A4"), Accent = C("#0BA79E"), Blue = C("#2F7FE0"), Amber = C("#DD8A00"),
            Danger = C("#D94848"), IsLight = true
        }
    };

    /// <summary>Accent colours offered by the picker. Null means "skin default".</summary>
    public static IReadOnlyList<string?> Accents { get; } = new string?[]
    {
        null,
        "#2DE1C8", "#3EC7FF", "#5B8CFF", "#9E6BFF",
        "#F056C0", "#FF5C6E", "#FF9830", "#43E97B"
    };

    /// <summary>One global colour-theme preset: a curated (skin, accent, secondary) triple.
    /// "Custom Accent" carries nulls — it records the choice and leaves manual picking to
    /// the ACCENT dots / palette in the theme popup.</summary>
    public sealed record ColorThemePreset(
        string Id, string Name, string? SkinId, string? AccentHex, string? SecondaryHex);

    public static IReadOnlyList<ColorThemePreset> ColorThemes { get; } = new ColorThemePreset[]
    {
        new("emerald",     "Rackster Emerald", "phosphor", "#43E97B", "#35E0C8"),
        new("rog-crimson", "ROG Crimson",      "midnight", "#FF3B30", "#E8EDF2"),
        new("cyber-amber", "Cyber Amber",      "ember",    "#FFB020", "#FF7A45"),
        new("arctic-ice",  "Arctic Ice",       "arctic",   "#6FB2FF", "#A8D4FF"),
        new("synthwave",   "Synthwave",        "nebula",   "#FF2ED2", "#00F0FF"),
        new("ion-storm",   "Ion Storm",        "nebula",   "#B7FF39", "#9B79FF"),
        new("custom",      "Custom Accent",    null,       null,      null)
    };

    private static ResourceDictionary? _palette;

    private const string StandardUri = "pack://application:,,,/Rackster;component/Fonts/Rajdhani-SemiBold.ttf#Rajdhani SemiBold, Segoe UI Variable Display, Segoe UI";
    private const string OrbitalUri = "pack://application:,,,/Rackster;component/Fonts/Orbitron-Medium.ttf#Orbitron, Segoe UI Variable Display, Segoe UI";

    // XAML-declared faces from Theme.xaml. Code-constructed FontFamily objects silently
    // degrade pack URIs to system fallbacks, so the palette references the XAML-built
    // objects instead — cached once, before the palette shadows the resource keys.
    private static FontFamily? _faceStandard, _faceOrbital;

    private static void EnsureFaces()
    {
        if (_faceStandard is not null || Application.Current is null) return;
        _faceStandard = Application.Current.TryFindResource("DisplayFont") as FontFamily;
        _faceOrbital = Application.Current.TryFindResource("DisplayFontOrbital") as FontFamily;
    }

    /// <summary>XAML-built display face by id ("rajdhani"/"orbitron").</summary>
    public static FontFamily GetFace(string id)
    {
        EnsureFaces();
        return id == "orbitron"
            ? _faceOrbital ?? BuildFace(OrbitalUri)
            : _faceStandard ?? BuildFace(StandardUri);
    }

    private static FontFamily BuildFace(string uriWithFallbacks)
    {
        var converter = new FontFamilyConverter();
        // ConvertFromString returns null for an unresolvable URI - fail
        // loudly at the source instead of an NRE inside a resource write
        // (audit 2026-12-16).
        FontFamily? face = converter.ConvertFromString(uriWithFallbacks) as FontFamily;
        if (face is null) throw new InvalidOperationException("Could not build display font: " + uriWithFallbacks);
        return face;
    }

    public static SkinDefinition CurrentSkin { get; private set; } = Skins[0];
    public static bool CurrentIsLight => CurrentSkin.IsLight;
    public static string CurrentSkinId => CurrentSkin.Id;
    public static string? CurrentAccent { get; private set; }
    /// <summary>Secondary (chart/accent-2) hue — set by colour-theme presets; sticky across
    /// skin/accent/face re-applies so a preset's pair survives until another preset or an
    /// explicit "" reset replaces it.</summary>
    public static string? CurrentSecondary { get; private set; }
    public static string CurrentDisplayFace { get; private set; } = "rajdhani";

    public static Color ResolveAccent(SkinDefinition skin)
        => CurrentAccent is { } hex && skin.Id == CurrentSkinId && TryParse(hex, out var c) ? c : skin.Accent;

    /// <summary>Effective secondary (chart/accent-2) hue: the preset pair's secondary when
    /// set, otherwise the skin's own Blue.</summary>
    public static Color ResolveSecondary(SkinDefinition skin)
        => CurrentSecondary is { } hex && TryParse(hex, out var c) ? c : skin.Blue;

    /// <summary>Public hex→Color parse (swatch building); invalid hex yields gray.</summary>
    public static Color Parse(string hex) => TryParse(hex, out var c) ? c : Colors.Gray;

    public static void Apply(string? skinId, string? accentHex, string? displayFace = null, IReadOnlyDictionary<string, string>? colorOverrides = null, string? secondaryHex = null)
    {
        var skin = Skins.FirstOrDefault(s => s.Id == skinId) ?? Skins[0];
        string? accent = null;
        if (!string.IsNullOrWhiteSpace(accentHex) && TryParse(accentHex!, out _))
            accent = accentHex;
        // Sticky secondary + display face resolve into LOCALS and are committed
        // only after the palette proves buildable: a throwing BuildDictionary
        // used to leave face/secondary committed while skin/accent were not -
        // a half-applied theme (audit 2026-12-16). "" resets the secondary to
        // the skin default; null (the common case — re-applies) keeps current.
        string? pendingSecondary = CurrentSecondary;
        if (secondaryHex is not null)
        {
            if (string.IsNullOrWhiteSpace(secondaryHex)) pendingSecondary = null;
            else if (TryParse(secondaryHex, out _)) pendingSecondary = secondaryHex;
        }
        string pendingFace = CurrentDisplayFace;
        if (!string.IsNullOrWhiteSpace(displayFace))
        {
            string face = displayFace!.Trim().ToLowerInvariant();
            if (face is "rajdhani" or "orbitron") pendingFace = face;
        }

        // Build the palette first so theme state is only committed once resources are ready.
        var dict = BuildDictionary(skin, accent, pendingFace, colorOverrides, pendingSecondary);
        CurrentSecondary = pendingSecondary;
        CurrentDisplayFace = pendingFace;

        var app = Application.Current;
        if (app is null)
        {
            // Design-time / headless: no live resources to merge, but still record
            // the choice. Do NOT cache _palette here - nothing was merged, and a
            // later Apply with a live Application would take the in-place-update
            // branch and never merge the dictionaries at all.
            CurrentSkin = skin;
            CurrentAccent = accent;
            return;
        }

        CurrentSkin = skin;
        CurrentAccent = accent;

        if (_palette is null)
        {
            // APPEND, never insert at 0: merged dictionaries are searched so that
            // LATER entries take precedence, and Theme.xaml also defines DisplayFont
            // (the design-time fallback). A palette merged at index 0 would silently
            // lose the DisplayFont key to Theme.xaml — the face picker would update
            // the dictionary and the setting but never the rendered text.
            app.Resources.MergedDictionaries.Add(dict);
            _palette = dict;
        }
        else
        {
            // Update the SAME dictionary instance in place. Replacing the whole
            // dictionary object in MergedDictionaries can leave DynamicResource
            // expressions bound to the stale instance — a skin/face change would
            // then only take effect after a restart. Writing values into the
            // persistent palette notifies every consumer immediately.
            foreach (var key in dict.Keys)
                _palette[key] = dict[key];
        }
    }

    /// <summary>Card frame mode: "grid" | "hud" | "glass". Re-applies the four frame
    /// resource keys in place, so every card restyles live without a restart.</summary>
    public static string CurrentCardFrame { get; private set; } = "grid";

    public static void ApplyCardFrame(string mode)
    {
        CurrentCardFrame = mode is "hud" or "glass" ? mode : "grid";
        if (_palette is null) return;   // headless / pre-palette: recorded only
        WriteFrameKeys(_palette,
            _palette["PanelBrush"] as Brush, _palette["HudBorderBrush"] as Brush, CurrentCardFrame);
    }

    private static void WriteFrameKeys(ResourceDictionary d, Brush? panel, Brush? hudEdge, string mode)
    {
        switch (mode)
        {
            case "hud":
                // Borderless HUD: clean sensor-panel display — no fill, no edge, no chrome.
                d["CardSurfaceBrush"] = Brushes.Transparent;
                d["CardEdgeBrush"] = Brushes.Transparent;
                d["CardGlowOn"] = false;
                d["CardReticlesOn"] = false;
                break;
            case "glass":
                // Faux frosted glass. WPF cannot blur what sits behind a window without a
                // per-frame RenderTargetBitmap (far too heavy for seven live cards), so the
                // glass reads through translucency + a top sheen over a dark base instead.
                var glass = new LinearGradientBrush(
                    Color.FromArgb(30, 255, 255, 255),
                    Color.FromArgb(96, 7, 11, 19),
                    new Point(0, 0), new Point(0, 1));
                glass.Freeze();
                var glassEdge = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
                glassEdge.Freeze();
                d["CardSurfaceBrush"] = glass;
                d["CardEdgeBrush"] = glassEdge;
                d["CardGlowOn"] = true;
                d["CardReticlesOn"] = true;
                break;
            default:
                // Telemetry grid (the default): cards keep their panel surface + HUD edge.
                d["CardSurfaceBrush"] = panel ?? Brushes.Transparent;
                d["CardEdgeBrush"] = hudEdge ?? Brushes.Transparent;
                d["CardGlowOn"] = true;
                d["CardReticlesOn"] = true;
                break;
        }
    }

    private static ResourceDictionary BuildDictionary(SkinDefinition s, string? accentHex, string displayFace, IReadOnlyDictionary<string, string>? ov, string? secondary)
    {
        // Effective base colours = skin defaults with the user's per-role fine-tune
        // overrides (settings.ColorOverrides) applied on top. Gauges bind to these brushes,
        // so an override recolours every gauge live. The accent keeps its preset resolution
        // (accentHex), with a custom override winning if the user set one.
        Color accentBase = s.Accent;
        if (accentHex is not null && TryParse(accentHex, out var parsedAccent)) accentBase = parsedAccent;
        Color bg = Resolve(s.Bg, ov, "Bg");
        Color panel = Resolve(s.Panel, ov, "Panel");
        // PANEL drives every panel-like surface: when it is overridden, PanelAlt and Deep are
        // derived from it (darker shades) so gauge faces, recesses and cards all follow together.
        bool panelOv = ov is not null && ov.TryGetValue("Panel", out var panelHex) && TryParse(panelHex, out _);
        Color panelAlt = panelOv ? Darken(panel, 0.16) : s.PanelAlt;
        Color deep = panelOv ? Darken(panel, 0.42) : s.Deep;
        Color text = Resolve(s.Text, ov, "Text");
        Color accent = Resolve(accentBase, ov, "Accent");
        Color amber = Resolve(s.Amber, ov, "Amber");
        Color danger = Resolve(s.Danger, ov, "Danger");
        // Visibility lift: secondary text tiers read dim on dark canvases, so nudge them
        // toward the primary ink (hierarchy preserved). Applied AFTER any override so a
        // custom Muted/Subtle still gets the contrast floor. Light skins are untouched.
        Color mutedBase = Resolve(s.Muted, ov, "Muted");
        Color subtleBase = Resolve(s.Subtle, ov, "Subtle");
        Color muted = s.IsLight ? mutedBase : Mix(mutedBase, text, 0.22);
        Color subtle = s.IsLight ? subtleBase : Mix(subtleBase, text, 0.18);
        Color darkInk = C("#0B0F14");
        Color white = Colors.White;

        double lum = 0.2126 * Rel(accent.R) + 0.7152 * Rel(accent.G) + 0.0722 * Rel(accent.B);
        // Crossover where dark ink beats white on the accent fill: contrast(white)
        // = 1.05/(L+0.05), contrast(darkInk) = (L+0.05)/0.055 — they cross at L≈0.19.
        // Above that, dark text is dramatically more readable (e.g. #FF9830: 8.9:1
        // dark vs 2.1:1 white).
        Color onAccent = lum > 0.19 ? darkInk : white;

        var d = new ResourceDictionary();

        // Base colors
        Add(d, "BgColor", bg); Add(d, "DeepColor", deep);
        Add(d, "PanelColor", panel); Add(d, "PanelAltColor", panelAlt);
        Add(d, "BorderColor", s.Border); Add(d, "BorderSoftColor", s.BorderSoft);
        Add(d, "TextColor", text); Add(d, "MutedColor", muted); Add(d, "SubtleColor", subtle);
        // Secondary hue: a colour-theme preset's pair wins over the skin default.
        // (Parameter, not CurrentSecondary: the commit happens only after this
        // dictionary builds - audit 2026-12-16.)
        Color blue = secondary is { } secHex && TryParse(secHex, out var secColor) ? secColor : s.Blue;
        Add(d, "AccentColor", accent); Add(d, "BlueColor", blue);
        Add(d, "AmberColor", amber); Add(d, "DangerColor", danger);

        // Base brushes
        Add(d, "BgBrush", bg); Add(d, "DeepBrush", deep);
        Add(d, "PanelBrush", panel); Add(d, "PanelAltBrush", panelAlt);
        Add(d, "BorderBrush", s.Border); Add(d, "BorderSoftBrush", s.BorderSoft);
        Add(d, "TextBrush", text); Add(d, "MutedBrush", muted); Add(d, "SubtleBrush", subtle);
        Add(d, "AccentBrush", accent); Add(d, "BlueBrush", blue);
        Add(d, "AmberBrush", amber); Add(d, "DangerBrush", danger);

        // Derived tints. Highlights are panel-dominant tints so light text stays
        // readable on selection/hover — bright accent fills paired with light text
        // were rendering as invisible white-on-green. `track` doubles as the
        // core-matrix socket color and gauge track, so it stays dark-on-dark.
        Color accentSoft = Mix(accent, panel, 0.16);
        Color selection = Mix(panel, accent, s.IsLight ? 0.14 : 0.24);
        Color hover = Mix(panel, text, s.IsLight ? 0.06 : 0.08);
        Color pressed = Mix(panel, text, s.IsLight ? 0.10 : 0.14);
        Color navSelected = Mix(panel, accent, s.IsLight ? 0.12 : 0.20);
        Color navHover = Mix(panel, text, s.IsLight ? 0.05 : 0.06);
        Color track = Mix(panel, text, s.IsLight ? 0.12 : 0.14);
        Color thumb = Mix(text, panel, s.IsLight ? 0.30 : 0.26);
        Color thumbHover = Mix(text, panel, s.IsLight ? 0.42 : 0.38);
        Color tick = Mix(text, panel, 0.34);
        Color gridLine = Mix(text, panel, 0.10);
        Color hudBorder = Mix(text, panel, s.IsLight ? 0.14 : 0.17);
        Color hudRail = Mix(text, panel, 0.12);
        Color closeHover = Mix(danger, panel, 0.22);
        Color accentLight = Mix(accent, white, s.IsLight ? 0.15 : 0.30);

        AddBrush(d, "OnAccentBrush", onAccent);
        AddBrush(d, "AccentSoftBrush", accentSoft);
        AddBrush(d, "SelectionBrush", selection);
        AddBrush(d, "HoverBrush", hover);
        AddBrush(d, "PressedBrush", pressed);
        AddBrush(d, "NavSelectedBrush", navSelected);
        AddBrush(d, "NavHoverBrush", navHover);
        AddBrush(d, "TrackBrush", track);
        AddBrush(d, "ThumbBrush", thumb);
        AddBrush(d, "ThumbHoverBrush", thumbHover);
        AddBrush(d, "TickBrush", tick);
        AddBrush(d, "GridLineBrush", gridLine);
        AddBrush(d, "HudBorderBrush", hudBorder);
        AddBrush(d, "HudRailBrush", hudRail);
        AddBrush(d, "CloseHoverBrush", closeHover);

        // Canvas depth: a subtle vertical gradient instead of a flat fill, so recolouring the
        // background tints a gradient rather than flooding the whole canvas with one solid colour.
        bool bgOv = ov is not null && ov.TryGetValue("Bg", out var bgHex) && TryParse(bgHex, out _);
        Color bgDeep = bgOv ? Darken(bg, 0.34) : s.Deep;
        var windowBg = new LinearGradientBrush(bg, bgDeep, new Point(0, 0), new Point(0, 1));
        windowBg.Freeze();
        d["WindowBackgroundBrush"] = windowBg;

        var accentGradient = new LinearGradientBrush(accent, accentLight, new Point(0, 0), new Point(1, 0));
        accentGradient.Freeze();
        d["AccentGradientBrush"] = accentGradient;

        // Card-frame chrome (sidebar CARD FRAME switcher): grid = telemetry borders,
        // hud = borderless, glass = translucent sheen. Written on every palette build so
        // skin switches keep the active frame mode.
        WriteFrameKeys(d, d["PanelBrush"] as Brush, d["HudBorderBrush"] as Brush, CurrentCardFrame);

        // Selectable display face (theme popup → DISPLAY FACE). Consumers reference
        // DisplayFont via DynamicResource, so switching re-renders titles/KPIs live.
        d["DisplayFont"] = GetFace(displayFace);

        return d;
    }

    private static void Add(ResourceDictionary d, string colorKey, Color color)
    {
        d[colorKey] = color;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        d[colorKey.Replace("Color", "Brush")] = brush;
    }

    private static void AddBrush(ResourceDictionary d, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        d[key] = brush;
    }

    private static double Rel(byte v)
    {
        double s = v / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>Multiply a colour toward black — derives darker panel/recess/canvas shades from a
    /// user override so every derived surface stays in the same colour family.</summary>
    private static Color Darken(Color c, double t) => Color.FromRgb(
        (byte)Math.Round(c.R * (1 - t)),
        (byte)Math.Round(c.G * (1 - t)),
        (byte)Math.Round(c.B * (1 - t)));

    /// <summary>Resolves a role colour: the user's fine-tune override when present and a
    /// valid hex, otherwise the skin default. Keeps BuildDictionary declarative and makes
    /// every derived tint follow the override automatically.</summary>
    private static Color Resolve(Color fallback, IReadOnlyDictionary<string, string>? ov, string role)
    {
        if (ov is not null && ov.TryGetValue(role, out var hex) && TryParse(hex, out var c)) return c;
        return fallback;
    }

    private static Color C(string hex)
    {
        // ConvertFromString returns null for malformed hex - the old `!`
        // silenced the warning and the unboxing cast then threw an
        // uninformative NRE deep inside palette construction (audit
        // 2026-12-16). Fail loudly at the source instead.
        object? parsed = ColorConverter.ConvertFromString(hex);
        if (parsed is null) throw new InvalidOperationException("Invalid color hex: '" + hex + "'");
        return (Color)parsed;
    }

    private static bool TryParse(string hex, out Color color)
    {
        try
        {
            color = (Color)ColorConverter.ConvertFromString(hex);
            return true;
        }
        catch
        {
            color = default;
            return false;
        }
    }
}
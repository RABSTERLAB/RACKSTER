namespace Rackster.App.Services;

/// <summary>
/// Live global render flags owned by the sidebar toggles (PEAK HOLD / ALERT GLOW).
/// Values persist through AppSettings; drawn elements (gauge peak markers, equalizer
/// caps, card alert glows) subscribe to <see cref="Changed"/> and re-render. Static
/// on purpose: these are process-wide chrome flags, not page state.
/// </summary>
public static class VisualOptions
{
    private static bool _peakHold = true;
    private static bool _alertGlow;

    /// <summary>Peak-hold markers visible on radial gauges / equalizer bars.</summary>
    public static bool PeakHold
    {
        get => _peakHold;
        set { if (_peakHold == value) return; _peakHold = value; Changed?.Invoke(); }
    }

    /// <summary>Adaptive alert glow: cards tint amber/red under heavy load.</summary>
    public static bool AlertGlow
    {
        get => _alertGlow;
        set { if (_alertGlow == value) return; _alertGlow = value; Changed?.Invoke(); }
    }

    /// <summary>Raised after either flag changes; subscribers re-render.</summary>
    public static event Action? Changed;
}
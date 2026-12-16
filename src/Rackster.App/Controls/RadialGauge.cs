using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

public sealed partial class RadialGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RadialGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(RadialGauge),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(RadialGauge),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(RadialGauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x1E, 0x2A, 0x37)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowTicksProperty = DependencyProperty.Register(
        nameof(ShowTicks), typeof(bool), typeof(RadialGauge),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TickBrushProperty = DependencyProperty.Register(
        nameof(TickBrush), typeof(Brush), typeof(RadialGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowNeedleProperty = DependencyProperty.Register(
        nameof(ShowNeedle), typeof(bool), typeof(RadialGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty NeedleBrushProperty = DependencyProperty.Register(
        nameof(NeedleBrush), typeof(Brush), typeof(RadialGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowPeakProperty = DependencyProperty.Register(
        nameof(ShowPeak), typeof(bool), typeof(RadialGauge),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PeakBrushProperty = DependencyProperty.Register(
        nameof(PeakBrush), typeof(Brush), typeof(RadialGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>When true the lit band colors by the shared thermal ramp (blue →
    /// cyan → green → yellow → orange → red, the same LUT as the core-matrix
    /// styles) instead of the flat Stroke — the arc then lights up with activity.
    /// Opt-in so other RadialGauge users keep their current look.</summary>
    public static readonly DependencyProperty HeatScaleProperty = DependencyProperty.Register(
        nameof(HeatScale), typeof(bool), typeof(RadialGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush Track
    {
        get => (Brush)GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public bool ShowTicks
    {
        get => (bool)GetValue(ShowTicksProperty);
        set => SetValue(ShowTicksProperty, value);
    }

    public Brush? TickBrush
    {
        get => (Brush?)GetValue(TickBrushProperty);
        set => SetValue(TickBrushProperty, value);
    }

    public bool ShowNeedle
    {
        get => (bool)GetValue(ShowNeedleProperty);
        set => SetValue(ShowNeedleProperty, value);
    }

    public Brush? NeedleBrush
    {
        get => (Brush?)GetValue(NeedleBrushProperty);
        set => SetValue(NeedleBrushProperty, value);
    }

    public bool ShowPeak
    {
        get => (bool)GetValue(ShowPeakProperty);
        set => SetValue(ShowPeakProperty, value);
    }

    public Brush? PeakBrush
    {
        get => (Brush?)GetValue(PeakBrushProperty);
        set => SetValue(PeakBrushProperty, value);
    }

    public bool HeatScale
    {
        get => (bool)GetValue(HeatScaleProperty);
        set => SetValue(HeatScaleProperty, value);
    }

    /// <summary>Held peak for the peak-hold marker: ratchets on a new high and
    /// decays exponentially toward the live value in between.</summary>
    private double _peak;
    private long _lastPeakTime = Stopwatch.GetTimestamp();

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RadialGauge g || e.NewValue is not double nv || !double.IsFinite(nv)) return;
        g.DecayPeak(nv);
        // Peak-hold: ratchet the session maximum; a new high water mark never decays.
        if (nv > g._peak) g._peak = nv;
    }

    /// <summary>Exponential decay of the held peak toward the live value (τ ≈ 7 s),
    /// stepped by the Value updates themselves (telemetry ticks) — no timer. Elapsed-
    /// time based, so several calls within one tick cost nothing extra.</summary>
    private void DecayPeak(double value)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(_lastPeakTime, now).TotalSeconds;
        _lastPeakTime = now;
        if (_peak > value && elapsed > 0)
            _peak = value + (_peak - value) * Math.Exp(-elapsed / 7.0);
    }

    public RadialGauge()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        // The global PEAK HOLD toggle re-renders every gauge live. Subscribe on
        // attach / unsubscribe on detach: a static event with a capturing lambda
        // roots every instance, and chip containers are rebuilt every tick.
        Loaded += OnVisualOptionsAttached;
        Unloaded += OnVisualOptionsDetached;
    }

    private void OnVisualOptionsAttached(object sender, RoutedEventArgs e)
        => Services.VisualOptions.Changed += OnVisualOptionsChanged;

    private void OnVisualOptionsDetached(object sender, RoutedEventArgs e)
        => Services.VisualOptions.Changed -= OnVisualOptionsChanged;

    private void OnVisualOptionsChanged() => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 4 || height <= 4) return;

        var center = new Point(width / 2.0, height / 2.0);
        double outerR = Math.Min(width, height) / 2.0 - 4.0;
        if (outerR <= 8) return;

        const double Sweep = 270.0;
        const double StartAngle = 135.0;
        const double RedlineFrac = 0.86;

        Color accent = ColorOf(Stroke, Color.FromRgb(0x35, 0xE0, 0xC8));
        Color dangerColor = ResolveDanger();
        Color trackColor = ColorOf(Track, Color.FromRgb(0x2A, 0x36, 0x44));

        // Guard against NaN/Infinity from telemetry parsing: Math.Clamp does not normalise NaN,
        // and the needle path below uses `fraction` unconditionally in Cos/Sin.
        double fraction = 0.0;
        if (double.IsFinite(Value) && double.IsFinite(MaxValue) && MaxValue > 0)
            fraction = Math.Clamp(Value / MaxValue, 0.0, 1.0);

        if (Face != DialFace.Classic)
        {
            DrawNeonInstrument(drawingContext, center, outerR, fraction, accent, trackColor, dangerColor);
            return;
        }

        // --- Geometry -----------------------------------------------------
        double rSeg = outerR * 0.86;                       // segment band centre radius
        double tSeg = Clamp(outerR * 0.17, 6, 18);         // segment band thickness
        double rTickOuter = rSeg - tSeg / 2.0 - 2.5;       // tick ring sits inside the band
        double majorLen = outerR * 0.085;
        double minorLen = outerR * 0.045;

        // --- Faint full-sweep track ----------------------------------------
        var trackBand = new Pen(Brush(WithAlpha(trackColor, 0.30)), tSeg);
        drawingContext.DrawGeometry(null, trackBand, Arc(center, rSeg, StartAngle, StartAngle + Sweep));

        // --- Segmented LED tachometer band --------------------------------
        const int Segments = 40;
        const double GapFrac = 0.32;
        double slot = Sweep / Segments;
        double gap = slot * GapFrac;

        for (int i = 0; i < Segments; i++)
        {
            double a0 = StartAngle + i * slot + gap / 2.0;
            double a1 = StartAngle + (i + 1) * slot - gap / 2.0;
            double midFrac = (i + 0.5) / Segments;
            bool redline = midFrac >= RedlineFrac;
            bool lit = midFrac <= fraction + 1e-9;
            // HeatScale: the band IS the thermal ramp — each lit segment carries the
            // color of its position on the scale, so the arc heats up with load.
            Color baseColor = HeatScale ? Heat(midFrac) : (redline ? dangerColor : accent);

            if (lit)
            {
                // Heat glow behind the lit segment, stronger toward the tip.
                double proximity = fraction > 0 ? Math.Clamp((midFrac - (fraction - 0.30)) / 0.30, 0.0, 1.0) : 0.0;
                double glowAlpha = 0.13 + 0.13 * proximity;
                var glowPen = new Pen(Brush(WithAlpha(baseColor, glowAlpha)), tSeg + 5.0);
                drawingContext.DrawGeometry(null, glowPen, Arc(center, rSeg, a0, a1));

                var segPen = new Pen(Brush(baseColor), tSeg);
                drawingContext.DrawGeometry(null, segPen, Arc(center, rSeg, a0, a1));
            }
            else
            {
                // Unlit: faint. HeatScale tints the whole band along the ramp (the
                // cold spectrum waiting to light); otherwise the redline stays readable.
                double alpha = HeatScale ? 0.10 : (redline ? 0.24 : 0.10);
                var dimPen = new Pen(Brush(WithAlpha(baseColor, alpha)), tSeg);
                drawingContext.DrawGeometry(null, dimPen, Arc(center, rSeg, a0, a1));
            }
        }

        // --- Glowing value tip (hidden at negligible values so it never reads as a stray dot) ---
        if (fraction > 0.015)
        {
            double tipAngle = (StartAngle + Sweep * fraction) * Math.PI / 180.0;
            var tipPos = new Point(center.X + rSeg * Math.Cos(tipAngle), center.Y + rSeg * Math.Sin(tipAngle));
            Color tipColor = HeatScale ? Heat(fraction) : (fraction >= RedlineFrac ? dangerColor : accent);

            var haloBrush = new RadialGradientBrush(WithAlpha(tipColor, 0.45), Colors.Transparent);
            haloBrush.Freeze();
            double haloR = tSeg * 1.9;
            drawingContext.DrawEllipse(haloBrush, null, tipPos, haloR, haloR);

            var coreBrush = new SolidColorBrush(tipColor); coreBrush.Freeze();
            drawingContext.DrawEllipse(coreBrush, null, tipPos, tSeg * 0.62, tSeg * 0.62);

            var hotBrush = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)); hotBrush.Freeze();
            drawingContext.DrawEllipse(hotBrush, null, tipPos, tSeg * 0.26, tSeg * 0.26);
        }

        // --- Tick ring ------------------------------------------------------
        if (ShowTicks)
        {
            Color tickColor = TickBrush is SolidColorBrush tb ? tb.Color : Color.FromRgb(0x8A, 0x98, 0xA6);
            for (int k = 0; k <= 50; k++)
            {
                double f = k / 50.0;
                bool major = k % 5 == 0;
                double angle = (StartAngle + Sweep * f) * Math.PI / 180.0;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                double len = major ? majorLen : minorLen;
                var p1 = new Point(center.X + rTickOuter * cos, center.Y + rTickOuter * sin);
                var p2 = new Point(center.X + (rTickOuter - len) * cos, center.Y + (rTickOuter - len) * sin);
                var tickPen = new Pen(Brush(WithAlpha(tickColor, major ? 0.75 : 0.32)), major ? 1.7 : 1.0);
                drawingContext.DrawLine(tickPen, p1, p2);
            }
        }

        // --- Peak-hold marker (session max) --------------------------------
        if (ShowPeak && Services.VisualOptions.PeakHold && MaxValue > 0 && double.IsFinite(_peak) && _peak > 0)
        {
            double peakFrac = Math.Clamp(_peak / MaxValue, 0.0, 1.0);
            if (peakFrac > 0.01)
            {
                double peakAngle = (StartAngle + Sweep * peakFrac) * Math.PI / 180.0;
                double pcos = Math.Cos(peakAngle), psin = Math.Sin(peakAngle);
                Color peakColor = PeakBrush is SolidColorBrush pkb ? pkb.Color : Color.FromRgb(0xFF, 0xB7, 0x03);
                double rIn = rSeg - tSeg / 2.0 - 5.0;
                double rOut = rSeg + tSeg / 2.0 + 6.0;
                var pp1 = new Point(center.X + rIn * pcos, center.Y + rIn * psin);
                var pp2 = new Point(center.X + rOut * pcos, center.Y + rOut * psin);
                // Dark backing so the amber notch reads against the bright tip glow + lit segments.
                var darkPen = new Pen(Brush(Color.FromArgb(205, 8, 6, 2)), 6.5);
                darkPen.Freeze();
                drawingContext.DrawLine(darkPen, pp1, pp2);
                drawingContext.DrawEllipse(Brush(Color.FromArgb(205, 8, 6, 2)), null, pp2, 6.0, 6.0);
                var peakPen = new Pen(Brush(peakColor), 3.5);
                peakPen.Freeze();
                drawingContext.DrawLine(peakPen, pp1, pp2);
                drawingContext.DrawEllipse(Brush(peakColor), null, pp2, 4.5, 4.5);
            }
        }

        // --- Speedometer needle --------------------------------------------
        // Sweeps the 270° band only; the bottom 90° gap stays clear for the digital readout.
        if (ShowNeedle)
        {
            double needleAngle = StartAngle + Sweep * fraction;
            double needleLen = (rSeg - tSeg / 2.0) * 0.94;
            double hubR = Math.Max(6.0, outerR * 0.10);
            Color needleColor = NeedleBrush is SolidColorBrush nb ? nb.Color : accent;

            double rad = needleAngle * Math.PI / 180.0;
            double cos = Math.Cos(rad), sin = Math.Sin(rad);
            double px = -sin, py = cos; // perpendicular
            double baseHalf = Math.Max(3.0, hubR * 0.5);
            double tailLen = hubR * 1.5;

            var tip = new Point(center.X + needleLen * cos, center.Y + needleLen * sin);
            var tail = new Point(center.X - tailLen * cos, center.Y - tailLen * sin);
            var left = new Point(center.X + baseHalf * px, center.Y + baseHalf * py);
            var right = new Point(center.X - baseHalf * px, center.Y - baseHalf * py);

            var needle = new StreamGeometry();
            using (var ctx = needle.Open())
            {
                ctx.BeginFigure(tail, true, true);
                ctx.LineTo(left, true, false);
                ctx.LineTo(tip, true, false);
                ctx.LineTo(right, true, false);
            }
            needle.Freeze();

            // Soft glow under the needle so it reads on any skin.
            var glowGeo = new StreamGeometry();
            using (var ctx = glowGeo.Open())
            {
                ctx.BeginFigure(tail, true, true);
                ctx.LineTo(new Point(center.X + (baseHalf + 2) * px, center.Y + (baseHalf + 2) * py), true, false);
                ctx.LineTo(new Point(center.X + (needleLen + 2) * cos, center.Y + (needleLen + 2) * sin), true, false);
                ctx.LineTo(new Point(center.X - (baseHalf + 2) * px, center.Y - (baseHalf + 2) * py), true, false);
            }
            glowGeo.Freeze();
            drawingContext.DrawGeometry(Brush(WithAlpha(needleColor, 0.25)), null, glowGeo);
            drawingContext.DrawGeometry(Brush(needleColor), null, needle);

            // Hub.
            var hubColor = ColorOf(Track, Color.FromRgb(0x1E, 0x2A, 0x37));
            drawingContext.DrawEllipse(Brush(hubColor), null, center, hubR, hubR);
            drawingContext.DrawEllipse(null, new Pen(Brush(WithAlpha(needleColor, 0.9)), 1.6), center, hubR, hubR);
            drawingContext.DrawEllipse(Brush(needleColor), null, center, hubR * 0.32, hubR * 0.32);
        }
    }

    // ---- Heat signal: 64-step thermal LUT, identical hue math to HeatmapGrid
    // and CoreHoneycomb, so every matrix/arc style speaks one color language. ----
    private static readonly Color[] HeatLut = BuildHeatLut(64);

    private static Color[] BuildHeatLut(int steps)
    {
        // (load, hue) keys — strictly monotonic blue → red thermal ramp.
        (double At, double Hue)[] keys =
        {
            (0.0, 228), (0.22, 178), (0.42, 120), (0.62, 58), (0.82, 28), (1.0, 2)
        };
        var lut = new Color[steps];
        for (int i = 0; i < steps; i++)
        {
            double p = steps == 1 ? 0 : (double)i / (steps - 1);
            int k = 0;
            while (k < keys.Length - 2 && p > keys[k + 1].At) k++;
            (double A0, double H0) = keys[k];
            (double A1, double H1) = keys[k + 1];
            double t = A1 > A0 ? Math.Clamp((p - A0) / (A1 - A0), 0, 1) : 0;
            // Shortest-way hue interpolation (228° → 178° must not sweep the rainbow).
            double dh = H1 - H0;
            if (dh > 180) dh -= 360;
            if (dh < -180) dh += 360;
            double hue = (H0 + dh * t + 360) % 360;
            double sat = 0.85 + 0.15 * p;
            double lum = Math.Clamp(0.30 + 0.28 * p, 0.08, 0.92);
            lut[i] = Hsl(hue, sat, lum);
        }
        return lut;
    }

    private static Color Heat(double frac) =>
        HeatLut[Math.Clamp((int)Math.Round(Math.Clamp(frac, 0, 1) * (HeatLut.Length - 1)), 0, HeatLut.Length - 1)];

    /// <summary>HSL → RGB, identical math to HeatmapGrid's ramp.</summary>
    private static Color Hsl(double hue, double sat, double lum)
    {
        double h = ((hue % 360) + 360) % 360 / 60.0;
        double c = (1 - Math.Abs(2 * lum - 1)) * sat;
        double x = c * (1 - Math.Abs(h % 2 - 1));
        (double R, double G, double B) = h switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        double m = lum - c / 2;
        return Color.FromRgb(
            (byte)Math.Clamp((R + m) * 255, 0, 255),
            (byte)Math.Clamp((G + m) * 255, 0, 255),
            (byte)Math.Clamp((B + m) * 255, 0, 255));
    }

    private Color ResolveDanger()
    {
        if (TryFindResource("DangerBrush") is SolidColorBrush b) return b.Color;
        return Color.FromRgb(0xFF, 0x6B, 0x6B);
    }

    private static Color ColorOf(Brush? brush, Color fallback)
        => brush is SolidColorBrush sb ? sb.Color : fallback;

    private static Color WithAlpha(Color color, double alpha)
        => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), color.R, color.G, color.B);

    private static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static double Clamp(double v, double min, double max)
        => Math.Min(max, Math.Max(min, v));

    private static StreamGeometry Arc(Point center, double radius, double startDeg, double endDeg)
    {
        double startRad = startDeg * Math.PI / 180.0;
        double endRad = endDeg * Math.PI / 180.0;
        var start = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
        var end = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

        var geometry = new StreamGeometry();
        using (StreamGeometryContext ctx = geometry.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(radius, radius), 0, endDeg - startDeg > 180, SweepDirection.Clockwise, true, true);
        }
        geometry.Freeze();
        return geometry;
    }
}

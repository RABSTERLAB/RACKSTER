using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Stage C - automotive tachometer: a 240-degree sweep with ticks, a redline
/// zone, a needle and a digital readout under the hub. Value arrives in
/// 0..MaxValue (cards feed 0..100 load, or 0..NetworkArcScale throughput).
/// Arcs are segment-drawn (no ArcTo API surface) so they render identically
/// everywhere. Values arrive pre-scaled by the view-model - the control only draws.
/// </summary>
public sealed class TachCluster : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(TachCluster),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(TachCluster),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(TachCluster),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitTextProperty = DependencyProperty.Register(
        nameof(UnitText), typeof(string), typeof(TachCluster),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        nameof(LabelText), typeof(string), typeof(TachCluster),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(TachCluster),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(TachCluster),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(TachCluster),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(TachCluster),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DangerBrushProperty = DependencyProperty.Register(
        nameof(DangerBrush), typeof(Brush), typeof(TachCluster),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string UnitText { get => (string)GetValue(UnitTextProperty); set => SetValue(UnitTextProperty, value); }
    public string LabelText { get => (string)GetValue(LabelTextProperty); set => SetValue(LabelTextProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? MutedBrush { get => (Brush?)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? DangerBrush { get => (Brush?)GetValue(DangerBrushProperty); set => SetValue(DangerBrushProperty, value); }

    // Neutral fallbacks: a failed DynamicResource must never blank the gauge.
    private static readonly Brush FallbackAccent = Frozen(Color.FromRgb(255, 59, 48));
    private static readonly Brush FallbackText = Frozen(Color.FromRgb(214, 218, 224));
    private static readonly Brush FallbackMuted = Frozen(Color.FromRgb(126, 131, 140));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(70, 120, 124, 132));
    private static readonly Brush FallbackDanger = Frozen(Color.FromRgb(248, 81, 73));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Alpha variant of a solid brush (Pen has no Opacity); returns
    /// the original brush untouched when it is not a SolidColorBrush.</summary>
    private static Brush WithAlpha(Brush b, double alpha)
        => b is SolidColorBrush sc ? new SolidColorBrush(sc.Color) { Opacity = alpha } : b;

    private const double StartAngle = 150.0;   // degrees, y-down screen coords
    private const double Sweep = 240.0;        // 150 -> 390 (through the top)
    private const double RedlineFrom = 0.80;   // last 20% is the redline

    // Width-driven renderer: Auto-column slots (MEM/CPU style areas) pass an infinite
    // available width; without this the default zero desired width collapses the column
    // to nothing and the card renders blank for this style.
    protected override Size MeasureOverride(Size availableSize)
        => new Size(double.IsInfinity(availableSize.Width) ? 240.0 : availableSize.Width, 0);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 8 || h <= 8) return;

        var accent = AccentBrush ?? FallbackAccent;
        var text = TextBrush ?? FallbackText;
        var muted = MutedBrush ?? FallbackMuted;
        var track = TrackBrush ?? FallbackTrack;
        var danger = DangerBrush ?? FallbackDanger;

        double max = MaxValue;
        if (!double.IsFinite(max) || max <= 0) max = 100;
        double frac = double.IsFinite(Value) ? Math.Clamp(Value / max, 0, 1) : 0;

        // Geometry: reserve a top band for the label so the arc can never
        // cross the text; gauge sits below it, readout in the open bottom gap.
        double topBand = string.IsNullOrEmpty(LabelText) ? 0 : Math.Clamp(h * 0.09, 9, 16);
        double r = Math.Min(w * 0.40, (h - topBand) * 0.46);
        // Radius guard: on very short controls (h just above the 8px early-out,
        // h - topBand near zero) r collapses to <= 0 and the segment arcs would
        // be drawn inverted/degenerate. Bail out instead of drawing garbage.
        // (audit 2026-12-16)
        if (!double.IsFinite(r) || r <= 0) return;
        double cx = w / 2, cy = topBand + (h - topBand) * 0.50;
        double rw = Math.Max(3, r * 0.10);

        // Track + redline + progress (segment arcs). All arcs share the tick
        // convention: StartAngle (lower-left) increasing clockwise through top.
        ArcSegments(dc, new Pen(track, rw) { StartLineCap = PenLineCap.Flat },
            cx, cy, r, StartAngle, StartAngle + Sweep, 64);
        ArcSegments(dc, new Pen(danger, rw) { StartLineCap = PenLineCap.Flat },
            cx, cy, r, StartAngle + Sweep * RedlineFrom, StartAngle + Sweep, 14);
        if (frac > 0.001)
            ArcSegments(dc, new Pen(accent, rw) { StartLineCap = PenLineCap.Round },
                cx, cy, r, StartAngle, StartAngle + Sweep * frac, 64);

        // Ticks: minor every 2%, major every 10% with labels every 20%.
        var culture = CultureInfo.CurrentCulture;
        var mono = MonoFamily();
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tickType = new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        for (int p = 0; p <= 100; p += 2)
        {
            bool major = p % 10 == 0;
            double a = (StartAngle + Sweep * p / 100.0) * Math.PI / 180.0;
            double inner = r - rw * 0.75 - (major ? r * 0.13 : r * 0.06);
            double outer = r - rw * 0.75;
            var pen = major
                ? new Pen(muted, Math.Max(1.0, r * 0.016))
                : new Pen(WithAlpha(muted, 0.55), Math.Max(0.6, r * 0.008));
            pen.Freeze();
            dc.DrawLine(pen,
                new Point(cx + inner * Math.Cos(a), cy + inner * Math.Sin(a)),
                new Point(cx + outer * Math.Cos(a), cy + outer * Math.Sin(a)));
            if (p % 20 == 0)
            {
                // Labels show REAL scale values (fraction of MaxValue), not
                // sweep percentages - NET feeds MaxValue=NetworkArcScale (e.g.
                // 120 MB/s), where "0..100" tick labels would be a lie.
                double labelValue = p * max / 100.0;
                double lr = r - rw * 0.75 - r * 0.24;
                double size = Math.Clamp(r * 0.115, 6.5, 11);
                var ft = new FormattedText(labelValue.ToString("0.#", culture), culture, FlowDirection.LeftToRight,
                    tickType, size, muted, dip);
                dc.DrawText(ft, new Point(cx + lr * Math.Cos(a) - ft.Width / 2, cy + lr * Math.Sin(a) - ft.Height / 2));
            }
        }

        // Needle + hub.
        double na = (StartAngle + Sweep * frac) * Math.PI / 180.0;
        double tipR = r - rw * 0.9;
        double tailR = r * 0.14;
        var needlePen = new Pen(text, Math.Max(1.6, r * 0.030)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        needlePen.Freeze();
        dc.DrawLine(needlePen,
            new Point(cx - tailR * Math.Cos(na), cy - tailR * Math.Sin(na)),
            new Point(cx + tipR * Math.Cos(na), cy + tipR * Math.Sin(na)));
        dc.DrawEllipse(accent, null, new Point(cx, cy), Math.Max(3, r * 0.075), Math.Max(3, r * 0.075));
        // Centre dot uses the resolved text brush so it matches the needle under
        // themed/light palettes; FallbackText stays as the upstream ?? default.
        // (audit 2026-12-16)
        dc.DrawEllipse(text, null, new Point(cx, cy), Math.Max(1.2, r * 0.028), Math.Max(1.2, r * 0.028));

        // Label (top) + readout (under the hub).
        if (!string.IsNullOrEmpty(LabelText))
        {
            double size = Math.Clamp(r * 0.12, 7.5, 12);
            var ft = new FormattedText(LabelText, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                size, muted, dip);
            dc.DrawText(ft, new Point((w - ft.Width) / 2, Math.Max(1, (topBand - ft.Height) / 2 + 1)));
        }
        string vt = ValueText ?? "";
        string ut = UnitText ?? "";
        if (vt.Length > 0 || ut.Length > 0)
        {
            double size = Math.Clamp(r * 0.30, 10, 40);
            var numFt = new FormattedText(vt, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, text, dip);
            var unitFt = ut.Length > 0
                ? new FormattedText(ut, culture, FlowDirection.LeftToRight,
                    new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size * 0.45, accent, dip)
                : null;
            double gw = numFt.Width + (unitFt?.Width ?? 0) + (unitFt is not null ? 4 : 0);
            double gx = cx - gw / 2;
            double gy = Math.Min(h - numFt.Height - 2, cy + r * 0.42);
            dc.DrawText(numFt, new Point(gx, gy));
            if (unitFt is not null) dc.DrawText(unitFt, new Point(gx + numFt.Width + 4, gy + numFt.Baseline - unitFt.Baseline));
        }
    }

    /// <summary>Draw an arc as line segments: angles in degrees, y-down screen
    /// coordinates (150deg = lower-left, 270deg = top, clockwise on screen).</summary>
    private static void ArcSegments(DrawingContext dc, Pen pen, double cx, double cy, double r,
        double fromDeg, double toDeg, int segments)
    {
        if (toDeg - fromDeg <= 0.01) return;
        var prev = PointOn(cx, cy, r, fromDeg);
        for (int i = 1; i <= segments; i++)
        {
            double a = fromDeg + (toDeg - fromDeg) * i / segments;
            var next = PointOn(cx, cy, r, a);
            dc.DrawLine(pen, prev, next);
            prev = next;
        }
        pen.Freeze();
    }

    private static Point PointOn(double cx, double cy, double r, double deg)
    {
        double a = deg * Math.PI / 180.0;
        return new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
    }

    private FontFamily MonoFamily()
    {
        try
        {
            if (FindResource("MonoFont") is FontFamily f) return f;
        }
        catch (ResourceReferenceKeyNotFoundException) { }
        return new FontFamily("Consolas, Segoe UI");
    }
}
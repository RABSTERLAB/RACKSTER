using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Stage C - hex-matrix: a horizontal run of flat-top hexagon cells lighting
/// up with the value (filled = accent with a soft halo, empty = faint track
/// outline). Readout under the row. Value arrives 0..MaxValue (cards feed
/// 0..100 load or 0..NetworkArcScale throughput). The control only draws.
/// </summary>
public sealed class HexMatrix : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(HexMatrix),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(HexMatrix),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(HexMatrix),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitTextProperty = DependencyProperty.Register(
        nameof(UnitText), typeof(string), typeof(HexMatrix),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        nameof(LabelText), typeof(string), typeof(HexMatrix),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CellCountProperty = DependencyProperty.Register(
        nameof(CellCount), typeof(int), typeof(HexMatrix),
        new FrameworkPropertyMetadata(14, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(HexMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(HexMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(HexMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MutedBrushProperty = DependencyProperty.Register(
        nameof(MutedBrush), typeof(Brush), typeof(HexMatrix),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string UnitText { get => (string)GetValue(UnitTextProperty); set => SetValue(UnitTextProperty, value); }
    public string LabelText { get => (string)GetValue(LabelTextProperty); set => SetValue(LabelTextProperty, value); }
    public int CellCount { get => (int)GetValue(CellCountProperty); set => SetValue(CellCountProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? MutedBrush { get => (Brush?)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    private static readonly Brush FallbackAccent = Frozen(Color.FromRgb(255, 59, 48));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(70, 120, 124, 132));
    private static readonly Brush FallbackText = Frozen(Color.FromRgb(214, 218, 224));
    private static readonly Brush FallbackMuted = Frozen(Color.FromRgb(126, 131, 140));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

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
        var track = TrackBrush ?? FallbackTrack;
        var text = TextBrush ?? FallbackText;
        var muted = MutedBrush ?? FallbackMuted;

        int n = Math.Clamp(CellCount, 3, 40);
        double max = MaxValue;
        if (!double.IsFinite(max) || max <= 0) max = 100;
        double frac = double.IsFinite(Value) ? Math.Clamp(Value / max, 0, 1) : 0;
        int filled = (int)Math.Round(frac * n);

        double topInset = string.IsNullOrEmpty(LabelText) ? 2 : Math.Clamp(h * 0.13, 9, 16);
        double bottomInset = (string.IsNullOrEmpty(ValueText) && string.IsNullOrEmpty(UnitText)) ? 2 : Math.Clamp(h * 0.30, 18, 52);
        double bandH = h - topInset - bottomInset;

        // Straight row: pitch must exceed the hexagon width (2s) or adjacent
        // cells overlap - flat-top hexagons only tile at 1.5s in a STAGGERED
        // honeycomb, not in a single meter row.
        double pitchRatio = 2.2;
        double s = Math.Min(w / (pitchRatio * (n - 1) + 2), bandH * 0.62);
        s = Math.Max(3, s);
        double rowW = pitchRatio * s * (n - 1) + 2 * s;
        double ox = (w - rowW) / 2.0 + s;
        double oy = topInset + bandH / 2.0;

        Brush? halo = accent is SolidColorBrush sc ? new SolidColorBrush(sc.Color) { Opacity = 0.16 } : null;

        for (int i = 0; i < n; i++)
        {
            double cx = ox + i * pitchRatio * s;
            var geo = HexGeometry(cx, oy, s * 0.94);
            bool lit = i < filled;
            if (lit)
            {
                if (halo is not null)
                    dc.DrawGeometry(halo, null, HexGeometry(cx, oy, s * 1.05));
                dc.DrawGeometry(accent, null, geo);
            }
            else
            {
                var outlinePen = new Pen(track, Math.Max(1, s * 0.07));
                outlinePen.Freeze();
                dc.DrawGeometry(null, outlinePen, geo);
            }
        }

        var mono = MonoFamily();
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var culture = CultureInfo.CurrentCulture;

        // Readout under the hex row.
        string vt = ValueText ?? "", ut = UnitText ?? "";
        if (vt.Length > 0 || ut.Length > 0)
        {
            double size = Math.Clamp(bottomInset * 0.52, 11, 34);
            var numFt = new FormattedText(vt, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, text, dip);
            var unitFt = ut.Length > 0
                ? new FormattedText(ut, culture, FlowDirection.LeftToRight,
                    new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size * 0.45, accent, dip)
                : null;
            double gw = numFt.Width + (unitFt?.Width ?? 0) + (unitFt is not null ? 4 : 0);
            double gx = (w - gw) / 2;
            double gy = oy + s * 1.25;
            gy = Math.Min(gy, h - numFt.Height - 2);
            dc.DrawText(numFt, new Point(gx, gy));
            if (unitFt is not null) dc.DrawText(unitFt, new Point(gx + numFt.Width + 4, gy + numFt.Baseline - unitFt.Baseline));
        }

        // Label kicker on top.
        if (!string.IsNullOrEmpty(LabelText))
        {
            double size = Math.Clamp(h * 0.10, 7.5, 11);
            var ft = new FormattedText(LabelText, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, muted, dip);
            dc.DrawText(ft, new Point((w - ft.Width) / 2, 2));
        }
    }

    /// <summary>Flat-top hexagon geometry around (cx, cy) with circumradius r.</summary>
    private static StreamGeometry HexGeometry(double cx, double cy, double r)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int k = 0; k < 6; k++)
            {
                double a = Math.PI / 180.0 * (60.0 * k);
                var p = new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
                if (k == 0) ctx.BeginFigure(p, true, true);
                else ctx.LineTo(p, true, false);
            }
        }
        geo.Freeze();
        return geo;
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
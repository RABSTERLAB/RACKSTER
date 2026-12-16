using System;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Stage C - mirrored wave: the value history drawn twice around a central
/// axis (up and down), like an audio editor's symmetric waveform. Trace plus
/// soft fill toward the axis, live dot at the newest sample. MaxValue=0
/// auto-scales to the observed peak. Values arrive pre-scaled by the view-model.
/// </summary>
public sealed class MirroredWave : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(MirroredWave),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(MirroredWave),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        nameof(LabelText), typeof(string), typeof(MirroredWave),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(MirroredWave),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(MirroredWave),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(MirroredWave),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(MirroredWave),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string LabelText { get => (string)GetValue(LabelTextProperty); set => SetValue(LabelTextProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? FillBrush { get => (Brush?)GetValue(FillBrushProperty); set => SetValue(FillBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    private static readonly Brush FallbackAccent = Frozen(Color.FromRgb(255, 59, 48));
    private static readonly Brush FallbackFill = Frozen(Color.FromArgb(38, 255, 59, 48));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(80, 120, 124, 132));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(126, 131, 140));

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
        var values = Values;
        if (values is not { Length: >= 2 }) return;

        var accent = AccentBrush ?? FallbackAccent;
        var fill = FillBrush ?? FallbackFill;
        var track = TrackBrush ?? FallbackTrack;
        var label = LabelBrush ?? FallbackLabel;

        double inset = Math.Max(3, w * 0.02);
        double x0 = inset, x1 = w - inset;
        double mid = h / 2 + (string.IsNullOrEmpty(LabelText) ? 0 : h * 0.06);
        double amp = h * (string.IsNullOrEmpty(LabelText) ? 0.42 : 0.36);

        double max = MaxValue;
        if (!double.IsFinite(max) || max <= 0)
        {
            max = 0;
            foreach (double v in values) if (double.IsFinite(v) && v > max) max = v;
            if (max <= 0) max = 1;
        }

        // Axis line.
        var axisPen = new Pen(track, 1);
        axisPen.Freeze();
        dc.DrawLine(axisPen, new Point(x0, mid), new Point(x1, mid));

        // Build the sampled points once (NaN-safe), then fill + glow + core both ways.
        var pts = new Point[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            double v = double.IsFinite(values[i]) ? values[i] : 0;
            double x = x0 + (x1 - x0) * i / (values.Length - 1);
            double y = mid - Math.Clamp(v / max, 0, 1) * amp;
            pts[i] = new Point(x, y);
        }

        DrawBand(dc, pts, mid, fill, accent, true);
        DrawBand(dc, pts, mid, fill, accent, false);

        // Live dot at the newest sample (both traces).
        var last = pts[^1];
        dc.DrawEllipse(accent, null, last, 2.2, 2.2);
        dc.DrawEllipse(accent, null, new Point(last.X, mid + (mid - last.Y)), 2.2, 2.2);

        // Label top-left.
        if (!string.IsNullOrEmpty(LabelText))
        {
            var mono = MonoFamily();
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double size = Math.Clamp(h * 0.10, 7.5, 11);
            var ft = new System.Windows.Media.FormattedText(LabelText,
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                size, label, dip);
            dc.DrawText(ft, new Point(inset, 2));
        }
    }

    private static void DrawBand(DrawingContext dc, Point[] pts, double mid, Brush fill, Brush accent, bool upper)
    {
        // Soft fill between trace and axis.
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(pts[0].X, mid), true, true);
            foreach (Point p in pts)
            {
                double y = upper ? p.Y : 2 * mid - p.Y;
                ctx.LineTo(new Point(p.X, y), true, false);
            }
            ctx.LineTo(new Point(pts[^1].X, mid), true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(fill, null, geo);

        // Glow pass (only when the accent is a solid brush we can clone safely).
        var trace = new StreamGeometry();
        using (var ctx = trace.Open())
        {
            for (int i = 0; i < pts.Length; i++)
            {
                double y = upper ? pts[i].Y : 2 * mid - pts[i].Y;
                if (i == 0) ctx.BeginFigure(new Point(pts[i].X, y), false, false);
                else ctx.LineTo(new Point(pts[i].X, y), true, false);
            }
        }
        trace.Freeze();

        if (accent is SolidColorBrush sc)
        {
            var glowPen = new Pen(new SolidColorBrush(sc.Color) { Opacity = 0.20 }, 3.6)
            { LineJoin = PenLineJoin.Round };
            glowPen.Freeze();
            dc.DrawGeometry(null, glowPen, trace);
        }
        var corePen = new Pen(accent, 1.5) { LineJoin = PenLineJoin.Round };
        corePen.Freeze();
        dc.DrawGeometry(null, corePen, trace);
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
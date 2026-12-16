using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Stage C - oscilloscope CRT: a phosphor trace on a dark face with graticule,
/// scanlines, a glowing end-dot and corner readouts. The trace is drawn in
/// three passes (wide halo / mid / bright core) for the phosphor look.
/// MaxValue=0 auto-scales to the observed peak. Values arrive pre-scaled by
/// the view-model; the control only draws.
/// </summary>
public sealed class OscilloscopeCrt : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        nameof(LabelText), typeof(string), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TraceBrushProperty = DependencyProperty.Register(
        nameof(TraceBrush), typeof(Brush), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(OscilloscopeCrt),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string LabelText { get => (string)GetValue(LabelTextProperty); set => SetValue(LabelTextProperty, value); }
    public Brush? TraceBrush { get => (Brush?)GetValue(TraceBrushProperty); set => SetValue(TraceBrushProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    private static readonly Brush FallbackTrace = Frozen(Color.FromRgb(255, 59, 48));
    private static readonly Brush FallbackGrid = Frozen(Color.FromArgb(46, 130, 140, 152));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(126, 131, 140));
    private static readonly Brush FallbackFace = Frozen(Color.FromRgb(5, 8, 11));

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

        var trace = TraceBrush ?? FallbackTrace;
        var grid = GridBrush ?? FallbackGrid;
        var label = LabelBrush ?? FallbackLabel;
        var face = FallbackFace;

        // Face.
        var faceRect = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(face, null, faceRect, Math.Min(10, h * 0.12), Math.Min(10, h * 0.12));

        var gridPen = new Pen(grid, 0.75);
        gridPen.Freeze();
        double pad = Math.Max(4, w * 0.03);
        // Reserve a top band for the corner readouts so the trace can never
        // collide with the label/value text.
        double topBand = Math.Max(pad, h * 0.16);
        var plot = new Rect(pad, topBand, w - 2 * pad, h - topBand - pad);

        // Graticule: verticals every 10%, horizontals every 25%.
        dc.PushClip(new RectangleGeometry(plot));
        for (int i = 1; i < 10; i++)
        {
            double x = plot.Left + plot.Width * i / 10.0;
            dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        for (int i = 1; i < 4; i++)
        {
            double y = plot.Top + plot.Height * i / 4.0;
            dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }

        // Trace (three-pass phosphor glow).
        var values = Values;
        if (values is { Length: >= 2 })
        {
            double max = MaxValue;
            if (!double.IsFinite(max) || max <= 0)
            {
                max = 0;
                foreach (double v in values) if (double.IsFinite(v) && v > max) max = v;
                if (max <= 0) max = 1;
            }

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int i = 0; i < values.Length; i++)
                {
                    double v = double.IsFinite(values[i]) ? values[i] : 0;
                    double x = plot.Left + plot.Width * i / (values.Length - 1);
                    double y = plot.Bottom - Math.Clamp(v / max, 0, 1) * plot.Height;
                    if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }
            geo.Freeze();

            if (trace is SolidColorBrush sc)
            {
                var halo = new Pen(new SolidColorBrush(sc.Color) { Opacity = 0.10 }, 4.5) { LineJoin = PenLineJoin.Round };
                halo.Freeze();
                dc.DrawGeometry(null, halo, geo);
                var mid = new Pen(new SolidColorBrush(sc.Color) { Opacity = 0.30 }, 2.4) { LineJoin = PenLineJoin.Round };
                mid.Freeze();
                dc.DrawGeometry(null, mid, geo);
            }
            var core = new Pen(trace, 1.3) { LineJoin = PenLineJoin.Round };
            core.Freeze();
            dc.DrawGeometry(null, core, geo);

            // Live end-dot with halo.
            double lastV = double.IsFinite(values[^1]) ? values[^1] : 0;
            var end = new Point(plot.Right, plot.Bottom - Math.Clamp(lastV / max, 0, 1) * plot.Height);
            if (trace is SolidColorBrush sc2)
            {
                var haloBrush = new SolidColorBrush(sc2.Color) { Opacity = 0.25 };
                dc.DrawEllipse(haloBrush, null, end, 5, 5);
            }
            dc.DrawEllipse(trace, null, end, 2.0, 2.0);
        }

        // Scanlines (subtle dark rows every 3px, clipped to the face).
        dc.Pop();
        dc.PushClip(new RectangleGeometry(faceRect));
        var scanPen = new Pen(Frozen(Color.FromArgb(26, 0, 0, 0)), 1);
        scanPen.Freeze();
        for (double y = 1.5; y < h; y += 3)
            dc.DrawLine(scanPen, new Point(0, y), new Point(w, y));

        // Frame + readouts.
        dc.Pop();
        var framePen = new Pen(grid, 1);
        framePen.Freeze();
        dc.DrawRoundedRectangle(null, framePen, faceRect, Math.Min(10, h * 0.12), Math.Min(10, h * 0.12));

        var mono = MonoFamily();
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var culture = CultureInfo.CurrentCulture;
        double size = Math.Clamp(h * 0.13, 7.5, 12);
        var type = new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        if (!string.IsNullOrEmpty(LabelText))
        {
            var ft = new FormattedText(LabelText, culture, FlowDirection.LeftToRight, type, size, label, dip);
            dc.DrawText(ft, new Point(pad + 2, pad + 1));
        }
        if (!string.IsNullOrEmpty(ValueText))
        {
            var ft = new FormattedText(ValueText, culture, FlowDirection.LeftToRight, type, size, trace, dip);
            dc.DrawText(ft, new Point(w - pad - 2 - ft.Width, pad + 1));
        }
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
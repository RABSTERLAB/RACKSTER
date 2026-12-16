using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Donut chart with up to five themed segments and an optional center
/// caption. Values arrive pre-scaled; the ring normalizes to their total. When
/// nothing is measurable the track ring still draws — never a blank hole.</summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(DonutChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    // DP names MUST match the CLR property names exactly — the XAML resource
    // system resolves DynamicResource targets by name.
    public static readonly DependencyProperty SegmentBrush0Property = SegmentBrushProperty(nameof(SegmentBrush0));
    public static readonly DependencyProperty SegmentBrush1Property = SegmentBrushProperty(nameof(SegmentBrush1));
    public static readonly DependencyProperty SegmentBrush2Property = SegmentBrushProperty(nameof(SegmentBrush2));
    public static readonly DependencyProperty SegmentBrush3Property = SegmentBrushProperty(nameof(SegmentBrush3));
    public static readonly DependencyProperty SegmentBrush4Property = SegmentBrushProperty(nameof(SegmentBrush4));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GaugeValueProperty = DependencyProperty.Register(
        nameof(GaugeValue), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessRatioProperty = DependencyProperty.Register(
        nameof(ThicknessRatio), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(0.26, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterTextProperty = DependencyProperty.Register(
        nameof(CenterText), typeof(string), typeof(DonutChart),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterSubTextProperty = DependencyProperty.Register(
        nameof(CenterSubText), typeof(string), typeof(DonutChart),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterBrushProperty = DependencyProperty.Register(
        nameof(CenterBrush), typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterSubBrushProperty = DependencyProperty.Register(
        nameof(CenterSubBrush), typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty SegmentBrushProperty(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush? SegmentBrush0 { get => (Brush?)GetValue(SegmentBrush0Property); set => SetValue(SegmentBrush0Property, value); }
    public Brush? SegmentBrush1 { get => (Brush?)GetValue(SegmentBrush1Property); set => SetValue(SegmentBrush1Property, value); }
    public Brush? SegmentBrush2 { get => (Brush?)GetValue(SegmentBrush2Property); set => SetValue(SegmentBrush2Property, value); }
    public Brush? SegmentBrush3 { get => (Brush?)GetValue(SegmentBrush3Property); set => SetValue(SegmentBrush3Property, value); }
    public Brush? SegmentBrush4 { get => (Brush?)GetValue(SegmentBrush4Property); set => SetValue(SegmentBrush4Property, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public double GaugeValue { get => (double)GetValue(GaugeValueProperty); set => SetValue(GaugeValueProperty, value); }
    public double ThicknessRatio { get => (double)GetValue(ThicknessRatioProperty); set => SetValue(ThicknessRatioProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public string CenterText { get => (string)GetValue(CenterTextProperty); set => SetValue(CenterTextProperty, value); }
    public string CenterSubText { get => (string)GetValue(CenterSubTextProperty); set => SetValue(CenterSubTextProperty, value); }
    public Brush? CenterBrush { get => (Brush?)GetValue(CenterBrushProperty); set => SetValue(CenterBrushProperty, value); }
    public Brush? CenterSubBrush { get => (Brush?)GetValue(CenterSubBrushProperty); set => SetValue(CenterSubBrushProperty, value); }

    private Brush? SegmentBrushAt(int i) => i switch
    {
        0 => SegmentBrush0,
        1 => SegmentBrush1,
        2 => SegmentBrush2,
        3 => SegmentBrush3,
        _ => SegmentBrush4
    };

    // Failed DynamicResource -> null brush -> silent render hole. Frozen fallbacks
    // keep the chart alive even before theme resources resolve.
    private static readonly Brush FallbackCenter = Frozen(Color.FromRgb(226, 232, 240));
    private static readonly Brush FallbackSub = Frozen(Color.FromRgb(126, 146, 176));
    private static readonly Brush[] FallbackSegments =
    {
        Frozen(Color.FromRgb(69, 214, 195)),
        Frozen(Color.FromRgb(96, 165, 250)),
        Frozen(Color.FromRgb(245, 158, 11)),
        Frozen(Color.FromRgb(168, 85, 247)),
        Frozen(Color.FromRgb(126, 146, 176)),
    };

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        double size = Math.Min(width, height);
        if (size <= 8) return;

        double cx = width / 2;
        double cy = height / 2;
        double outerR = size / 2 - 1;
        // Math.Clamp does not sanitize NaN (both comparisons false -> NaN back
        // out), and a NaN inner radius throws from the geometry builders.
        double ratio = double.IsFinite(ThicknessRatio) ? Math.Clamp(ThicknessRatio, 0.08, 0.6) : 0.26;
        double innerR = outerR * (1 - ratio);

        var values = Values;
        double total = 0;
        if (values is not null)
            foreach (var v in values)
                if (double.IsFinite(v) && v > 0) total += v;

        // Track ring behind the segments (359.9° — a full 360° arc is degenerate).
        if (TrackBrush is not null)
            dc.DrawGeometry(TrackBrush, null, RingSegment(cx, cy, outerR, innerR, 0, 359.9));

        if (MaxValue > 0)
        {
            // Gauge mode: GaugeValue (a scalar DP — binds safely inside data
            // templates) fills a fraction of the full ring. One reading, one arc.
            double gv = GaugeValue;
            if (double.IsFinite(gv) && gv > 0)
            {
                double sweep = 360.0 * Math.Clamp(gv / MaxValue, 0, 1);
                double gap = sweep > 3 ? Math.Min(1.2, sweep * 0.05) : 0;
                Brush? gBrush = SegmentBrushAt(0) ?? FallbackSegments[0];
                dc.DrawGeometry(gBrush, null, RingSegment(cx, cy, outerR, innerR, -90 + gap / 2, Math.Max(sweep - gap, 0.4)));
            }
        }
        else if (total > 0 && values is not null)
        {
            double angle = -90;
            // Documented contract is up to FIVE segments: SegmentBrushAt maps every
            // index >= 4 to SegmentBrush4, so a longer Values array would draw
            // duplicate segments all in the fifth brush. Clamp the loop.
            // (audit 2026-12-16)
            for (int i = 0; i < values.Length && i < 5; i++)
            {
                double v = values[i];
                if (!double.IsFinite(v) || v <= 0) continue;
                double sweep = 360.0 * v / total;
                double gap = Math.Min(1.2, sweep * 0.08);
                Brush? brush = SegmentBrushAt(i) ?? FallbackSegments[Math.Min(i, FallbackSegments.Length - 1)];
                dc.DrawGeometry(brush, null, RingSegment(cx, cy, outerR, innerR, angle + gap / 2, Math.Max(sweep - gap, 0.4)));
                angle += sweep;
            }
        }

        DrawCenter(dc, cx, cy);
    }

    private void DrawCenter(DrawingContext dc, double cx, double cy)
    {
        string main = CenterText ?? "";
        string sub = CenterSubText ?? "";
        if (main.Length == 0 && sub.Length == 0) return;

        double size = Math.Min(ActualWidth, ActualHeight);
        FontFamily mono = MonoFamily();
        var culture = CultureInfo.CurrentCulture;

        FormattedText? mainFt = null;
        FormattedText? subFt = null;
        if (main.Length > 0)
            mainFt = new FormattedText(main, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                Math.Clamp(size * 0.17, 9, 26), CenterBrush ?? FallbackCenter);
        if (sub.Length > 0)
            subFt = new FormattedText(sub, culture, FlowDirection.LeftToRight,
                new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                Math.Clamp(size * 0.085, 6.5, 10), CenterSubBrush ?? FallbackSub);

        double totalH = (mainFt?.Height ?? 0) + (mainFt is not null && subFt is not null ? 2 : 0) + (subFt?.Height ?? 0);
        double y = cy - totalH / 2;
        if (mainFt is not null)
        {
            dc.DrawText(mainFt, new Point(cx - mainFt.Width / 2, y));
            y += mainFt.Height + 2;
        }
        if (subFt is not null)
            dc.DrawText(subFt, new Point(cx - subFt.Width / 2, y));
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

    /// <summary>One donut segment as a closed path: outer arc out, inner arc back.</summary>
    private static Geometry RingSegment(double cx, double cy, double outerR, double innerR, double startDeg, double sweepDeg)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            Point o0 = PointOn(cx, cy, outerR, startDeg);
            Point o1 = PointOn(cx, cy, outerR, startDeg + sweepDeg);
            Point i1 = PointOn(cx, cy, innerR, startDeg + sweepDeg);
            Point i0 = PointOn(cx, cy, innerR, startDeg);
            bool large = sweepDeg > 180;

            ctx.BeginFigure(o0, true, true);
            ctx.ArcTo(o1, new Size(outerR, outerR), 0, large, SweepDirection.Clockwise, true, false);
            ctx.LineTo(i1, true, false);
            ctx.ArcTo(i0, new Size(innerR, innerR), 0, large, SweepDirection.Counterclockwise, true, false);
            ctx.Close();
        }
        g.Freeze();
        return g;
    }

    private static Point PointOn(double cx, double cy, double r, double deg)
    {
        double rad = deg * Math.PI / 180.0;
        return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
    }
}
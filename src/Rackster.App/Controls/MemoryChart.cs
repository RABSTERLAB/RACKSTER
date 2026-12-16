using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

public sealed class MemoryChart : FrameworkElement
{
    public static readonly DependencyProperty UsedValuesProperty = DependencyProperty.Register(
        nameof(UsedValues), typeof(double[]), typeof(MemoryChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CommitValuesProperty = DependencyProperty.Register(
        nameof(CommitValues), typeof(double[]), typeof(MemoryChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(MemoryChart),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UsedBrushProperty = DependencyProperty.Register(
        nameof(UsedBrush), typeof(Brush), typeof(MemoryChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(69, 214, 195)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CommitBrushProperty = DependencyProperty.Register(
        nameof(CommitBrush), typeof(Brush), typeof(MemoryChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(90, 169, 255)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(MemoryChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(55, 120, 135, 150)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] UsedValues { get => (double[])GetValue(UsedValuesProperty); set => SetValue(UsedValuesProperty, value); }
    public double[] CommitValues { get => (double[])GetValue(CommitValuesProperty); set => SetValue(CommitValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public Brush UsedBrush { get => (Brush)GetValue(UsedBrushProperty); set => SetValue(UsedBrushProperty, value); }
    public Brush CommitBrush { get => (Brush)GetValue(CommitBrushProperty); set => SetValue(CommitBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    // A failed DynamicResource can resolve to null; Pen's constructor would then throw inside
    // the render pass. These frozen fallbacks keep the control from crashing the whole window.
    private static readonly SolidColorBrush FallbackGrid = Frozen(Color.FromArgb(55, 120, 135, 150));
    private static readonly SolidColorBrush FallbackUsed = Frozen(Color.FromRgb(69, 214, 195));
    private static readonly SolidColorBrush FallbackCommit = Frozen(Color.FromRgb(90, 169, 255));

    private static SolidColorBrush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 2 || height <= 2) return;

        var gridPen = new Pen(GridBrush ?? FallbackGrid, 1);
        gridPen.Freeze();
        for (int i = 1; i <= 3; i++)
        {
            double y = height * i / 4.0;
            dc.DrawLine(gridPen, new Point(0, y), new Point(width, y));
        }

        double max = MaxValue > 0 ? MaxValue : 100;
        DrawSeries(dc, UsedValues, max, width, height, true, UsedBrush ?? FallbackUsed);
        DrawSeries(dc, CommitValues, max, width, height, false, CommitBrush ?? FallbackCommit);
    }

    private static void DrawSeries(DrawingContext dc, double[] values, double max, double width, double height, bool filled, Brush lineBrush)
    {
        if (values is null || values.Length < 2) return;

        var points = new Point[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            double x = width * i / (values.Length - 1);
            // Non-finite samples (NaN from failed reads) survive Math.Clamp as
            // NaN and corrupt the geometry/Point arrays - sanitize to baseline.
            // (audit 2026-12-16)
            double v = double.IsFinite(values[i]) ? values[i] : 0.0;
            double y = height - Math.Clamp(v / max, 0, 1) * height;
            points[i] = new Point(x, y);
        }

        if (filled)
        {
            // Area fade under the used series: line colour at 22% down to transparent.
            var baseColor = lineBrush is SolidColorBrush sb ? sb.Color : Colors.Teal;
            Color top = Color.FromArgb(56, baseColor.R, baseColor.G, baseColor.B);
            Color bottom = Color.FromArgb(8, baseColor.R, baseColor.G, baseColor.B);
            var fill = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
            fill.Freeze();

            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(0, height), true, true);
                foreach (var p in points) ctx.LineTo(p, true, false);
                ctx.LineTo(new Point(width, height), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(fill, null, area);
        }

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Length; i++) ctx.LineTo(points[i], true, false);
        }
        line.Freeze();

        var pen = new Pen(lineBrush, filled ? 1.8 : 1.2)
        {
            LineJoin = PenLineJoin.Round,
            DashStyle = filled ? DashStyles.Solid : DashStyles.Dash
        };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}

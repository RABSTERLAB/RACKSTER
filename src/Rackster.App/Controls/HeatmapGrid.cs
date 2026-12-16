using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using Rackster.App.Util;

namespace Rackster.App.Controls;

/// <summary>Time × core heatmap: each row is one history tick (newest at the
/// bottom), each column one logical core, cell color follows the same load
/// ramp as the core matrix (blue → cyan → green → yellow → orange → red).
/// Real readings only. The ramp is a frozen 64-step LUT, so painting thousands
/// of cells per tick is a shared-brush lookup with no allocation churn.</summary>
public sealed class HeatmapGrid : FrameworkElement
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(double[][]), typeof(HeatmapGrid),
        new FrameworkPropertyMetadata(Array.Empty<double[]>(), FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((HeatmapGrid)d).RefreshHint()));
    public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(
        nameof(Depth), typeof(int), typeof(HeatmapGrid),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(HeatmapGrid),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(HeatmapGrid),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LatestBrushProperty = DependencyProperty.Register(
        nameof(LatestBrush), typeof(Brush), typeof(HeatmapGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? LatestBrush { get => (Brush?)GetValue(LatestBrushProperty); set => SetValue(LatestBrushProperty, value); }

    public double[][] Rows { get => (double[][])GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public int Depth { get => (int)GetValue(DepthProperty); set => SetValue(DepthProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    /// <summary>64-step load ramp LUT — same hue language as the core matrix.</summary>
    private static readonly Brush[] Ramp = BuildRamp(64);

    private static Brush[] BuildRamp(int steps)
    {
        // (load, hue) keys — strictly monotonic blue → red thermal ramp.
        (double At, double Hue)[] keys =
        {
            (0.0, 228), (0.22, 178), (0.42, 120), (0.62, 58), (0.82, 28), (1.0, 2)
        };

        var ramp = new Brush[steps];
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

            var b = new SolidColorBrush(Hsl(hue, sat, lum));
            b.Freeze();
            ramp[i] = b;
        }
        return ramp;
    }

    /// <summary>HSL → RGB, identical math to the core matrix ramp so heatmap
    /// cells and core bars render the same color at the same load.</summary>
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

    private Point? _pointer;

    private readonly record struct Plot(int Depth, int Columns, double Height, double GapX, double GapY, double CellW, double CellH)
    {
        public Rect Cell(int agesBack, int column) => new(column * (CellW + GapX),
            Math.Max(0, Height - CellH - agesBack * (CellH + GapY)), CellW, CellH);

        public (int Age, int Column)? Hit(Point p)
        {
            if (Columns < 1 || p.X < 0 || p.Y < 0 || p.Y >= Height) return null;
            int column = (int)(p.X / (CellW + GapX));
            int age = (int)((Height - p.Y) / (CellH + GapY));
            return column >= 0 && column < Columns && age < Depth && Cell(age, column).Contains(p)
                ? (age, column) : null;
        }
    }

    private Plot Layout(double[][] rows)
    {
        double width = ActualWidth, height = ActualHeight;
        int depth = Math.Max(1, Depth);
        // cols comes from the widest row that actually carries data, not just
        // the trailing row: a null/short LAST row must not blank or truncate
        // the whole grid (the render loop already tolerates null/short rows).
        // (audit 2026-12-16)
        int cols = 0;
        for (int i = rows.Length - 1; i >= 0; i--)
        {
            var row = rows[i];
            if (row is not null && row.Length > cols) cols = row.Length;
        }
        if (width <= 4 || height <= 4 || cols == 0) return default;
        double gap = double.IsFinite(Gap) ? Math.Max(0, Gap) : 0;
        double gapX = Math.Min(gap, width / cols * 0.33);
        double plotHeight = height - (LatestBrush is null ? 0 : 4);
        if (plotHeight <= 1) return default;
        double gapY = Math.Min(gap, plotHeight / depth * 0.33);
        return new(depth, cols, plotHeight, gapX, gapY,
            (width - gapX * (cols - 1)) / cols, (plotHeight - gapY * (depth - 1)) / depth);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (LatestBrush is null) return; // Other heatmaps keep their current no-hover behavior.
        _pointer = e.GetPosition(this);
        RefreshHint();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pointer is null) return;
        _pointer = null;
        RefreshHint();
        InvalidateVisual();
    }

    private void RefreshHint()
    {
        if (_pointer is not Point p || Rows is not { Length: > 0 } rows ||
            Layout(rows).Hit(p) is not { } hit || hit.Age >= rows.Length ||
            rows[rows.Length - 1 - hit.Age] is not { } row || hit.Column >= row.Length)
        {
            ToolTip = null;
            return;
        }
        double value = row[hit.Column];
        string reading = CoreTelemetryHistory.HasReading(value) ? $"{value:0.0}%" : "no reading";
        string when = hit.Age == 0 ? "latest sample" : $"{hit.Age} samples back";
        ToolTip = $"Logical CPU {hit.Column} · {reading} · {when}";
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Rows is not { Length: > 0 } rows) return;
        var plot = Layout(rows);
        if (plot.Columns < 1) return;
        if (LatestBrush is not null)
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        double max = double.IsFinite(MaxValue) && MaxValue > 0 ? MaxValue : 100;
        int n = rows.Length;
        for (int r = Math.Max(0, n - plot.Depth); r < n; r++)
        {
            var row = rows[r];
            if (row is null) continue;
            for (int c = 0; c < plot.Columns && c < row.Length; c++)
            {
                double v = row[c];
                if (!double.IsFinite(v) || v < 0) continue; // blank is not idle
                int idx = (int)(Math.Clamp(v / max, 0, 1) * (Ramp.Length - 1));
                dc.DrawRectangle(Ramp[idx], null, plot.Cell(n - 1 - r, c));
            }
        }

        if (LatestBrush is { } active)
        {
            dc.PushOpacity(0.35);
            dc.DrawRectangle(active, null, new Rect(0, plot.Height + 1, ActualWidth, 3));
            dc.Pop();
            dc.DrawRectangle(active, null, new Rect(0, plot.Height + 2, ActualWidth, 1));
            if (_pointer is Point p && plot.Hit(p) is { } hit && hit.Age < n)
                dc.DrawRectangle(null, new Pen(active, 1.5), plot.Cell(hit.Age, hit.Column));
        }
    }
}
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Shared trace drawing: a gap stays a gap, and the newest sample is
/// anchored to the right. Instrument mode adds a soft neon bloom and live dot
/// without shader effects, animation timers, or per-sample visual elements.</summary>
internal static class TelemetryTrace
{
    internal static Rect Plot(double width, double height, bool instrument)
    {
        double x = instrument ? Math.Min(6, width / 4) : 0;
        double y = instrument ? Math.Min(6, height / 4) : 0;
        return new Rect(x, y, width - 2 * x, height - 2 * y);
    }

    internal static double Maximum(double[]? values)
    {
        double max = 0;
        if (values is not null)
            foreach (double value in values)
                if (double.IsFinite(value) && value > max) max = value;
        return max;
    }

    internal static void DrawGrid(DrawingContext dc, Rect plot, Brush brush, bool instrument)
    {
        var grid = MakePen(brush, 0.8);
        for (int i = 1; i <= 3; i++)
        {
            double y = plot.Top + plot.Height * i / 4.0;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        if (!instrument) return;

        dc.PushOpacity(0.53);
        for (int i = 0; i <= 8; i++)
        {
            double x = plot.Left + plot.Width * i / 8.0;
            dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        dc.Pop();
    }

    internal static void Draw(DrawingContext dc, Rect plot, double[] values, int window, double max,
        Brush stroke, Brush? fill, bool instrument)
    {
        // Unvalidated max (0 or non-finite from an all-zero/NaN series) would make
        // value/max NaN and poison every coordinate in the StreamGeometry. Draw
        // nothing rather than NaN geometry. (audit 2026-12-16)
        if (!double.IsFinite(max) || max <= 0) return;

        var line = new StreamGeometry();
        StreamGeometry? area = fill is null ? null : new StreamGeometry();
        Point? latest = null;
        using (var l = line.Open())
        using (var a = area?.Open())
        {
            bool activeRun = false;
            Point last = default;
            for (int i = 0; i < values.Length; i++)
            {
                double value = values[i];
                if (!double.IsFinite(value) || value < 0)
                {
                    if (activeRun) a?.LineTo(new Point(last.X, plot.Bottom), false, false);
                    activeRun = false;
                    continue;
                }

                double x = plot.Right - (values.Length - 1.0 - i) * plot.Width / Math.Max(1, window - 1);
                double y = plot.Bottom - Math.Clamp(value / max, 0, 1) * plot.Height;
                Point point = new(x, y);
                if (!activeRun)
                {
                    l.BeginFigure(point, false, false);
                    a?.BeginFigure(new Point(x, plot.Bottom), true, true);
                    a?.LineTo(point, false, false);
                    activeRun = true;
                }
                else
                {
                    l.LineTo(point, true, true);
                    a?.LineTo(point, false, true);
                }
                last = point;
                if (i == values.Length - 1) latest = point;
            }
            if (activeRun) a?.LineTo(new Point(last.X, plot.Bottom), false, false);
        }

        if (area is not null)
        {
            area.Freeze();
            if (instrument && stroke is SolidColorBrush solid)
            {
                var fade = new LinearGradientBrush(
                    Color.FromArgb(88, solid.Color.R, solid.Color.G, solid.Color.B),
                    Color.FromArgb(5, solid.Color.R, solid.Color.G, solid.Color.B), 90);
                fade.Freeze();
                dc.DrawGeometry(fade, null, area);
            }
            else dc.DrawGeometry(fill, null, area);
        }
        line.Freeze();
        if (instrument)
        {
            dc.PushOpacity(0.23);
            dc.DrawGeometry(null, MakePen(stroke, 5.5), line);
            dc.Pop();
        }
        dc.DrawGeometry(null, MakePen(stroke, instrument ? 2.0 : 1.6), line);

        if (instrument && latest is Point p)
        {
            dc.PushOpacity(0.25);
            dc.DrawEllipse(stroke, null, p, 5.5, 5.5);
            dc.Pop();
            dc.DrawEllipse(stroke, null, p, 2.9, 2.9);
            dc.DrawEllipse(Brushes.White, null, p, 1.05, 1.05);
        }
    }

    private static Pen MakePen(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round };
        if (pen.CanFreeze) pen.Freeze();
        return pen;
    }
}


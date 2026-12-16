using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Per-core load profile ("core terrain"): one smooth glowing ridge
/// spanning all logical cores — x = core index, y = load — over faint gridlines
/// and a per-core baseline tick rhythm, with a dashed AVG line and a marker on
/// the hottest core so the distribution reads at a glance. At true idle it rests
/// as a dim baseline ridge with a small IDLE caption — never an empty void.
/// Values arrive pre-scaled (%, MHz); MaxValue &lt;= 0 means "no scale set" and
/// the ridge rests at the baseline.</summary>
public sealed class CoreTerrain : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(CoreTerrain),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(CoreTerrain),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(CoreTerrain),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(CoreTerrain),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(CoreTerrain),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    // Neutral grays for failed DynamicResource lookups — the terrain stays legible
    // before theme resources resolve, without inventing theme colors.
    private static readonly Brush FallbackAccent = Frozen(Color.FromRgb(67, 233, 123));
    private static readonly Brush FallbackGrid = Frozen(Color.FromArgb(30, 148, 163, 184));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(122, 135, 148));

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static readonly Typeface LabelType = new(
        new FontFamily("Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    // pixelsPerDip comes from the live visual tree: hardcoding 96.0 mis-places
    // label metrics on scaled displays (audit DPI finding). Identical at 100%.
    private FormattedText Label(string text, double size, Brush brush) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelType, size, brush,
        VisualTreeHelper.GetDpi(this).DpiScaleX * 96.0);

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 4 || height <= 4) return;

        var values = Values;
        int n = values?.Length ?? 0;
        if (n == 0) return;

        var accent = AccentBrush ?? FallbackAccent;
        var grid = GridBrush ?? FallbackGrid;
        var label = LabelBrush ?? FallbackLabel;

        // Derive the terrain palette from the accent's solid color (theme accents
        // are always solid fills): glowing ridge + gradient area wash. A non-solid
        // accent falls back to flat paint — never inventing a hue of its own.
        Color ridgeColor = Color.FromRgb(148, 163, 184);
        Brush fillBrush = accent;
        Brush? glowBrush = null;
        if (accent is SolidColorBrush solid)
        {
            Color c = solid.Color;
            ridgeColor = c;
            var grad = new LinearGradientBrush(
                Color.FromArgb((byte)(c.A * 0.34), c.R, c.G, c.B),
                Color.FromArgb(0, c.R, c.G, c.B),
                new Point(0.5, 0), new Point(0.5, 1));
            grad.Freeze();
            fillBrush = grad;
            glowBrush = Frozen(Color.FromArgb((byte)(c.A * 0.22), c.R, c.G, c.B));
        }
        var ridgeSolid = Frozen(ridgeColor);

        // Headroom scales with available height: a fixed 14px collapses plotH to
        // the 2px floor on short controls (heights 5..16) and pushes every sample
        // at/below the bottom edge. (audit 2026-12-16)
        double padTop = Math.Min(14.0, height * 0.35);   // headroom for the peak label
        double plotH = Math.Max(2.0, height - padTop);
        double slot = width / n;
        double max = MaxValue;

        // Sample points: x = slot center, y = load height.
        var pts = new Point[n];
        double sum = 0, peakV = 0;
        int peakIdx = -1;
        for (int i = 0; i < n; i++)
        {
            double v = values![i];
            if (!double.IsFinite(v) || v < 0) v = 0;
            double frac = max > 0 ? Math.Clamp(v / max, 0, 1) : 0;
            pts[i] = new Point(i * slot + slot / 2.0, padTop + (1.0 - frac) * (plotH - 2.0));
            sum += v;
            if (v > peakV) { peakV = v; peakIdx = i; }
        }
        double avg = sum / n;
        double avgFrac = max > 0 ? Math.Clamp(avg / max, 0, 1) : 0;
        double peakFrac = max > 0 ? Math.Clamp(peakV / max, 0, 1) : 0;

        // Faint horizontal gridlines (25/50/75%) give the band structure.
        var gridPen = new Pen(grid, 1.0);
        for (double g = 0.25; g <= 0.75 + 1e-6; g += 0.25)
        {
            double gy = Math.Round(padTop + (1.0 - g) * (plotH - 2.0)) + 0.5;
            dc.DrawLine(gridPen, new Point(0, gy), new Point(width, gy));
        }

        // Per-core baseline tick rhythm — the "N cores" texture even at idle.
        for (int i = 0; i < n; i++)
        {
            double tx = Math.Round(i * slot + slot / 2.0) + 0.5;
            dc.DrawLine(gridPen, new Point(tx, height - 3.5), new Point(tx, height - 0.5));
        }

        if (n == 1)
        {
            // Single-core machine: one glowing dot instead of a ridge.
            if (glowBrush is not null)
                dc.DrawGeometry(glowBrush, null, new EllipseGeometry(pts[0], 6.0, 6.0));
            dc.DrawGeometry(ridgeSolid, null, new EllipseGeometry(pts[0], 3.0, 3.0));
        }
        else
        {
            // Gradient area wash under the ridge, then glow pass, then crisp ridge.
            dc.DrawGeometry(fillBrush, null, BuildRidge(pts, height, closedToBaseline: true));
            if (glowBrush is not null)
                dc.DrawGeometry(null, new Pen(glowBrush, 5.0) { LineJoin = PenLineJoin.Round },
                                BuildRidge(pts, height, closedToBaseline: false));
            dc.DrawGeometry(null, new Pen(ridgeSolid, 1.8) { LineJoin = PenLineJoin.Round },
                            BuildRidge(pts, height, closedToBaseline: false));
        }

        // Dashed AVG line + right-end label (hidden when the average is negligible).
        if (avgFrac > 0.005)
        {
            double ay = Math.Round(padTop + (1.0 - avgFrac) * (plotH - 2.0)) + 0.5;
            var dashPen = new Pen(label, 1.0) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
            dc.DrawLine(dashPen, new Point(0, ay), new Point(width, ay));
            var ft = Label($"AVG {avg:0.0}%", 8.5, label);
            dc.DrawText(ft, new Point(width - ft.Width - 2, Math.Max(0, ay - ft.Height - 2)));
        }

        if (peakFrac > 0.005 && peakIdx >= 0)
        {
            // Hottest-core marker: dot on the ridge + label, flipped below when
            // the peak is too high for the headroom above.
            Point pp = pts[peakIdx];
            dc.DrawGeometry(ridgeSolid, null, new EllipseGeometry(pp, 2.6, 2.6));
            var pft = Label($"C{peakIdx} · {peakV:0.0}%", 8.5, ridgeSolid);
            double lx = Math.Clamp(pp.X - pft.Width / 2, 2, Math.Max(2, width - pft.Width - 2));
            double ly = pp.Y - pft.Height - 5;
            if (ly < 0.5) ly = pp.Y + 6;
            dc.DrawText(pft, new Point(lx, ly));
        }
        else if (n > 1)
        {
            // True idle: an honest caption instead of an empty-looking band.
            var it = Label("ALL CORES IDLE", 8.5, label);
            dc.DrawText(it, new Point((width - it.Width) / 2.0, height * 0.40));
        }
    }

    /// <summary>Smooth ridge through the sample points (Catmull-Rom → cubic Bézier).
    /// When <paramref name="closedToBaseline"/> the figure drops to the baseline at
    /// both ends so it can be used as a fill area.</summary>
    private static PathGeometry BuildRidge(Point[] pts, double baselineY, bool closedToBaseline)
    {
        var pg = new PathGeometry();
        var fig = new PathFigure();
        if (closedToBaseline)
        {
            fig.StartPoint = new Point(pts[0].X, baselineY);
            fig.Segments.Add(new LineSegment(pts[0], true));
            fig.IsClosed = true;
        }
        else
        {
            fig.StartPoint = pts[0];
            fig.IsClosed = false;
        }
        for (int i = 0; i < pts.Length - 1; i++)
        {
            Point p0 = pts[Math.Max(0, i - 1)];
            Point p1 = pts[i];
            Point p2 = pts[i + 1];
            Point p3 = pts[Math.Min(pts.Length - 1, i + 2)];
            var c1 = new Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0);
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0);
            fig.Segments.Add(new BezierSegment(c1, c2, p2, true));
        }
        if (closedToBaseline)
            fig.Segments.Add(new LineSegment(new Point(pts[pts.Length - 1].X, baselineY), true));
        pg.Figures.Add(fig);
        pg.Freeze();
        return pg;
    }
}
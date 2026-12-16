using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Honeycomb CPU lattice: one hexagonal cell per logical core in an
/// interlocked grid. Activity reads as a heat signal — each cell blooms in the
/// thermal ramp color for its load (blue → cyan → green → yellow → orange → red,
/// the same LUT as the heatmap so every matrix style speaks one color language)
/// and every lattice-intersection node flares with the average heat of the three
/// cells around it. The grid structure stays visible at idle (cool blue cells,
/// dim nodes, honest IDLE caption). The layout auto-fits the card aspect; values
/// arrive pre-scaled (%, MHz); MaxValue &lt;= 0 means "no scale set" and every
/// cell rests cool.</summary>
public sealed class CoreHoneycomb : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(CoreHoneycomb),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(CoreHoneycomb),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(CoreHoneycomb),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(CoreHoneycomb),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    // Neutral grays for failed DynamicResource lookups — legible before theme
    // resources resolve, without inventing theme colors.
    private static readonly Brush FallbackGrid = Frozen(Color.FromArgb(30, 148, 163, 184));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(122, 135, 148));

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    // ---- Heat signal: a 64-step thermal LUT with the identical hue math as
    // HeatmapGrid, so the same load renders the same color across every matrix
    // style (blue → cyan → green → yellow → orange → red). ----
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

    /// <summary>Mix toward white — keeps labels legible over the dark canvas
    /// even when the peak heat color is mid-ramp.</summary>
    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(c.R + (255 - c.R) * amount, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * amount, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * amount, 0, 255));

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

    // Pointy-top hexagon vertex offsets (unit radius): top, then clockwise.
    private static readonly double[] Vx = { 0.0, 0.8660254, 0.8660254, 0.0, -0.8660254, -0.8660254 };
    private static readonly double[] Vy = { -1.0, -0.5, 0.5, 1.0, 0.5, -0.5 };

    private static readonly Typeface LabelType = new(
        new FontFamily("Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private static FormattedText Label(string text, double size, Brush brush) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelType, size, brush, 96.0);

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 8 || height <= 8) return;

        var values = Values;
        int n = values?.Length ?? 0;
        if (n == 0) return;

        var grid = GridBrush ?? FallbackGrid;
        var label = LabelBrush ?? FallbackLabel;

        // ---- Layout: pick the row count that yields the largest hexagons. ----
        int bestR = 1, bestC = 1;
        double bestS = 0;
        for (int rr = 1; rr <= 5; rr++)
        {
            int cc = (int)Math.Ceiling(n / (double)rr);
            double halfStep = rr > 1 ? 0.5 : 0.0;   // interlocked rows extend half a hex
            double ss = Math.Min(width / (Math.Sqrt(3.0) * (cc + halfStep)),
                                 height / (1.5 * (rr - 1) + 2));
            if (ss > bestS) { bestS = ss; bestR = rr; bestC = cc; }
        }
        double s = bestS;
        int r = bestR, c = bestC;
        if (!(s > 2.0)) return;

        int baseRows = n / r;
        int rem = n % r;
        double latW = Math.Sqrt(3.0) * s * (bestC + (r > 1 ? 0.5 : 0.0));
        double latH = s * (1.5 * (r - 1) + 2.0);
        double ox = (width - latW) / 2.0;
        double oy = (height - latH) / 2.0;

        // ---- Cell centers + load fractions. ----
        var centers = new Point[n];
        var fracs = new double[n];
        double peakV = 0;
        int peakIdx = -1;
        double max = MaxValue;
        int idx = 0;
        for (int row = 0; row < r && idx < n; row++)
        {
            int rowCount = baseRows + (row < rem ? 1 : 0);
            for (int col = 0; col < rowCount && idx < n; col++, idx++)
            {
                double cx = ox + Math.Sqrt(3.0) * s * (col + 0.5 + (row % 2) * 0.5);
                double cy = oy + s + 1.5 * s * row;
                centers[idx] = new Point(cx, cy);
                double v = values![idx];
                if (!double.IsFinite(v) || v < 0) v = 0;
                fracs[idx] = max > 0 ? Math.Clamp(v / max, 0, 1) : 0;
                if (v > peakV) { peakV = v; peakIdx = idx; }
            }
        }
        double peakFrac = max > 0 ? Math.Clamp(peakV / max, 0, 1) : 0;

        // ---- Vertices (deduplicated) + edges (deduplicated). ----
        var cellVertexKeys = new (int, int)[n * 6];
        var vertexMap = new Dictionary<(int, int), Point>();
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < 6; k++)
            {
                double px = centers[i].X + Vx[k] * s;
                double py = centers[i].Y + Vy[k] * s;
                var key = ((int)Math.Round(px * 2.0), (int)Math.Round(py * 2.0));
                if (!vertexMap.ContainsKey(key)) vertexMap[key] = new Point(px, py);
                cellVertexKeys[i * 6 + k] = key;
            }
        }
        var edgeSet = new HashSet<((int, int), (int, int))>();
        var edges = new List<((int, int) A, (int, int) B)>();
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < 6; k++)
            {
                (int, int) a = cellVertexKeys[i * 6 + k];
                (int, int) b = cellVertexKeys[i * 6 + (k + 1) % 6];
                var e = a.CompareTo(b) < 0 ? (a, b) : (b, a);
                if (edgeSet.Add(e)) edges.Add((a, b));
            }
        }

        // ---- Intersection-node activity: average of the cells around each vertex
        // (a shared vertex sits exactly s from the three surrounding cell centers). ----
        double reach2 = (s * 1.05) * (s * 1.05);
        var vNode = new Dictionary<(int, int), double>(vertexMap.Count);
        foreach (var kv in vertexMap)
        {
            double acc = 0;
            int cnt = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = centers[i].X - kv.Value.X;
                double dy = centers[i].Y - kv.Value.Y;
                if (dx * dx + dy * dy <= reach2) { acc += fracs[i]; cnt++; }
            }
            vNode[kv.Key] = cnt > 0 ? acc / cnt : 0;
        }

        // ---- Bucketed heat brushes (load → thermal color + alpha), per render. ----
        const int B = 20;
        var glow = new Brush[B + 1];
        var dot = new Brush[B + 1];
        for (int bi = 0; bi <= B; bi++)
        {
            double f = bi / (double)B;
            Color hc = Heat(f);
            double ga = 0.12 + f * 0.66;
            var rg = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5,
            };
            rg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * ga), hc.R, hc.G, hc.B), 0.0));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * ga * 0.40), hc.R, hc.G, hc.B), 0.65));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0, hc.R, hc.G, hc.B), 1.0));
            rg.Freeze();
            glow[bi] = rg;
            double da = 0.14 + f * 0.80;
            dot[bi] = Frozen(Color.FromArgb((byte)(255 * da), hc.R, hc.G, hc.B));
        }

        // ---- 1. Cell glow fills. ----
        for (int i = 0; i < n; i++)
        {
            int bucket = (int)Math.Round(fracs[i] * B);
            dc.DrawGeometry(glow[bucket], null, HexPath(centers[i], s));
        }

        // ---- 2. Lattice edges (deduplicated single pass — no double-drawn seams). ----
        var edgeGeo = new PathGeometry();
        foreach (var (a, b) in edges)
        {
            var fig = new PathFigure { StartPoint = vertexMap[a], IsClosed = false };
            fig.Segments.Add(new LineSegment(vertexMap[b], true));
            edgeGeo.Figures.Add(fig);
        }
        edgeGeo.Freeze();
        dc.DrawGeometry(null, new Pen(grid, 1.0), edgeGeo);

        // ---- 3. Intersection nodes. ----
        foreach (var kv in vertexMap)
        {
            double f = vNode[kv.Key];
            int bucket = (int)Math.Round(f * B);
            double rad = 1.0 + f * 1.8;
            dc.DrawEllipse(dot[bucket], null, kv.Value, rad, rad);
        }

        // ---- 4. Hottest-core marker, or the honest idle caption. ----
        if (peakFrac > 0.005 && peakIdx >= 0)
        {
            Point pp = centers[peakIdx];
            var peakHeat = Frozen(Heat(peakFrac));
            var peakLabel = Frozen(Lighten(Heat(peakFrac), 0.35));
            dc.DrawEllipse(peakHeat, null, pp, 2.4, 2.4);
            var pft = Label($"C{peakIdx} · {peakV:0.0}%", 8.5, peakLabel);
            double lx = Math.Clamp(pp.X - pft.Width / 2, 2, Math.Max(2, width - pft.Width - 2));
            double ly = pp.Y - s - pft.Height - 3;
            if (ly < 0.5) ly = pp.Y + s * 0.4;
            dc.DrawText(pft, new Point(lx, ly));
        }
        else
        {
            // MaxValue <= 0 means "no scale set": every fraction is forced to 0,
            // so claiming "ALL CORES IDLE" would be a positive claim about an
            // unknown state - show the distinct NO SCALE caption instead.
            // (audit 2026-12-16)
            var it = Label(max > 0 ? "ALL CORES IDLE" : "NO SCALE", 8.5, label);
            dc.DrawText(it, new Point((width - it.Width) / 2.0, height * 0.40));
        }
    }

    private static PathGeometry HexPath(Point c, double s)
    {
        var fig = new PathFigure { StartPoint = new Point(c.X, c.Y - s), IsClosed = true };
        for (int k = 1; k < 6; k++)
            fig.Segments.Add(new LineSegment(new Point(c.X + Vx[k] * s, c.Y + Vy[k] * s), true));
        var pg = new PathGeometry();
        pg.Figures.Add(fig);
        pg.Freeze();
        return pg;
    }
}
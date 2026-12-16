using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Rackster.App.Util;

namespace Rackster.App.Controls;

/// <summary>One fixed-position meter per logical processor. A single drawing
/// surface avoids a template, visual tree and animation clock per processor.</summary>
public sealed class CoreDeck : FrameworkElement
{
    private static readonly Typeface Digits = new("Cascadia Mono, Consolas");
    private static readonly Typeface DigitsBold = new(Digits.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private DeckLayout _layout;
    private (int Count, double Width, double Height) _layoutKey;
    private static readonly Brush SurfaceFallback = Brushes.Transparent;
    private int _hovered = -1;
    private int _peakIndex = -1;

    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(CoreDeck),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => ((CoreDeck)d).SampleChanged()));
    public static readonly DependencyProperty HistoryProperty = DependencyProperty.Register(
        nameof(History), typeof(double[][]), typeof(CoreDeck),
        new FrameworkPropertyMetadata(Array.Empty<double[]>(), (d, _) => ((CoreDeck)d).UpdateHint()));

    private static DependencyProperty Paint(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(CoreDeck),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TileBrushProperty = Paint(nameof(TileBrush));
    public static readonly DependencyProperty EdgeBrushProperty = Paint(nameof(EdgeBrush));
    public static readonly DependencyProperty TrackBrushProperty = Paint(nameof(TrackBrush));
    public static readonly DependencyProperty AccentBrushProperty = Paint(nameof(AccentBrush));
    public static readonly DependencyProperty WarnBrushProperty = Paint(nameof(WarnBrush));
    public static readonly DependencyProperty DangerBrushProperty = Paint(nameof(DangerBrush));
    public static readonly DependencyProperty InkBrushProperty = Paint(nameof(InkBrush));
    public static readonly DependencyProperty LabelBrushProperty = Paint(nameof(LabelBrush));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double[][] History { get => (double[][])GetValue(HistoryProperty); set => SetValue(HistoryProperty, value); }
    public Brush? TileBrush { get => (Brush?)GetValue(TileBrushProperty); set => SetValue(TileBrushProperty, value); }
    public Brush? EdgeBrush { get => (Brush?)GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? WarnBrush { get => (Brush?)GetValue(WarnBrushProperty); set => SetValue(WarnBrushProperty, value); }
    public Brush? DangerBrush { get => (Brush?)GetValue(DangerBrushProperty); set => SetValue(DangerBrushProperty, value); }
    public Brush? InkBrush { get => (Brush?)GetValue(InkBrushProperty); set => SetValue(InkBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    internal static DeckLayout Fit(int count, double width, double height)
    {
        if (count <= 0 || !double.IsFinite(width) || !double.IsFinite(height) || width < 2 || height < 2)
            return default;
        // Leave room for names and numbers where physically possible. On very
        // dense or short cards keep the colored bars and exact hover readings.
        int best = 1;
        double bestScore = double.NegativeInfinity;
        for (int cols = 1; cols <= count; cols++)
        {
            int rows = (count - 1) / cols + 1;
            double cw = width / cols, ch = height / rows;
            double slack = (cols * (double)rows - count) / (cols * (double)rows);
            double score = Math.Min(cw / 58, ch / 34) -
                0.13 * slack - 0.04 * Math.Abs(Math.Log(cw / ch / 1.85));
            if (score > bestScore) { best = cols; bestScore = score; }
        }
        int bestRows = (count - 1) / best + 1;
        return new(best, bestRows, width / best, height / bestRows);
    }

    internal readonly record struct DeckLayout(int Columns, int Rows, double StepX, double StepY)
    {
        private double Gap => Math.Min(4, Math.Min(StepX, StepY) * 0.14);
        public Rect Cell(int index) => new((index % Columns) * StepX + Gap / 2,
            (index / Columns) * StepY + Gap / 2, StepX - Gap, StepY - Gap);

        public int At(Point point, int count)
        {
            if (Columns < 1 || point.X < 0 || point.Y < 0 ||
                point.X >= Columns * StepX || point.Y >= Rows * StepY) return -1;
            int index = (int)(point.Y / StepY) * Columns + (int)(point.X / StepX);
            return index < count && Cell(index).Contains(point) ? index : -1;
        }
    }

    private DeckLayout CurrentLayout(int count)
    {
        var key = (count, ActualWidth, ActualHeight);
        if (_layoutKey != key)
        {
            _layoutKey = key;
            _layout = Fit(count, ActualWidth, ActualHeight);
        }
        return _layout;
    }

    private void SampleChanged()
    {
        double best = -1;
        _peakIndex = -1;
        var values = Values ?? [];
        for (int i = 0; i < values.Length; i++)
            if (CoreTelemetryHistory.HasReading(values[i]) && values[i] > best)
            { best = values[i]; _peakIndex = i; }
        if (_hovered >= values.Length) _hovered = -1;
        UpdateHint();
    }

    private void UpdateHint()
    {
        var values = Values ?? [];
        if (_hovered < 0 || _hovered >= values.Length) { ToolTip = null; return; }
        double current = values[_hovered];
        string title = $"Logical CPU {_hovered}";
        if (!CoreTelemetryHistory.HasReading(current)) { ToolTip = title + " · no reading"; return; }
        double high = current;
        if (History is { } rows)
            foreach (var row in rows)
                if (row is not null && _hovered < row.Length && CoreTelemetryHistory.HasReading(row[_hovered]))
                    high = Math.Max(high, row[_hovered]);
        ToolTip = $"{title} · {current:0.0}% now · {high:0.0}% recent peak";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int count = Values?.Length ?? 0;
        // Use the exact same geometry as rendering, including the tile gutters.
        int next = CurrentLayout(count).At(e.GetPosition(this), count);
        if (_hovered == next) return;
        _hovered = next;
        UpdateHint();
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hovered < 0) return;
        _hovered = -1;
        UpdateHint();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Values ?? [];
        var fit = CurrentLayout(values.Length);
        if (fit.Columns < 1) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var tile = TileBrush ?? SurfaceFallback;
        var accent = AccentBrush ?? Brushes.MediumTurquoise;
        var warn = WarnBrush ?? Brushes.Orange;
        var danger = DangerBrush ?? Brushes.OrangeRed;
        var ink = InkBrush ?? Brushes.White;
        var label = LabelBrush ?? ink;
        var track = TrackBrush ?? Brushes.DimGray;
        var edge = new Pen(EdgeBrush ?? track, 0.8);
        var selected = new Pen(accent, 1.25);
        var warning = new Pen(warn, 1.25);
        var red = new Pen(danger, 1.25);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < values.Length; i++)
        {
            Rect cell = fit.Cell(i);
            double n = values[i];
            bool valid = CoreTelemetryHistory.HasReading(n);
            Brush signal = n > 88 ? danger : n > 75 ? warn : accent;
            bool priority = i == _peakIndex && n > 10 || i == _hovered;
            Pen outline = !priority ? edge : n > 88 ? red : n > 75 ? warning : selected;
            double corner = Math.Min(4, Math.Min(cell.Width, cell.Height) / 4);
            dc.DrawRoundedRectangle(tile, outline, cell, corner, corner);
            if (valid && n > 0)
            {
                dc.PushOpacity(priority ? 0.20 : 0.06 + n * 0.001);
                dc.DrawRoundedRectangle(signal, null, cell, corner, corner);
                dc.Pop();
            }

            double inset = Math.Min(5, cell.Width * 0.10);
            double railWidth = Math.Max(0, cell.Width - 2 * inset);
            double railHeight = Math.Min(4, cell.Height * 0.23);
            double railY = cell.Bottom - railHeight - Math.Min(5, cell.Height * 0.15);
            Rect rail = new(cell.Left + inset, railY, railWidth, railHeight);
            dc.DrawRoundedRectangle(track, null, rail, 1.4, 1.4);
            if (valid && n > 0)
            {
                dc.PushOpacity(0.24);
                dc.DrawRoundedRectangle(signal, null, new Rect(rail.X, rail.Y - Math.Min(2, railHeight),
                    rail.Width * n / 100, rail.Height + Math.Min(2, railHeight)), 1.5, 1.5);
                dc.Pop();
                dc.DrawRoundedRectangle(signal, null, new Rect(rail.X, rail.Y, rail.Width * n / 100, railHeight), 1.4, 1.4);
            }

            if (cell.Width < 21 || cell.Height < 15) continue;
            double size = Math.Clamp(cell.Height * 0.32, 7.5, 12.5);
            string reading = valid ? $"{n:0}%" : "—";
            string name = $"C{i:00}";
            var valueText = Type(reading, priority ? ink : (valid ? ink : label), size, dpi, true);
            var idText = Type(name, label, size * 0.83, dpi, false);
            double right = cell.Right - inset - valueText.Width;
            double left = cell.Left + inset;
            if (left + valueText.Width > cell.Right - inset)
                continue;
            double y = cell.Top + Math.Max(0, (rail.Top - cell.Top - valueText.Height) / 2);
            if (left + idText.Width + 3 < right)
            {
                dc.DrawText(idText, new Point(left, y + (valueText.Height - idText.Height) / 2));
                dc.DrawText(valueText, new Point(right, y));
            }
            else if (cell.Height >= 24 && railWidth >= 25)
            {
                // Dense systems still get the processor ID, not just a wall of
                // anonymous percentages. Put it above the reading while it fits.
                var tinyName = Type(name, label, 6.9, dpi, false);
                var compactValue = Type(reading, valid ? ink : label, 8.5, dpi, true);
                double top = cell.Top + Math.Max(0, (rail.Top - cell.Top - tinyName.Height - compactValue.Height) / 2);
                dc.DrawText(tinyName, new Point(left + (railWidth - tinyName.Width) / 2, top));
                dc.DrawText(compactValue, new Point(left + (railWidth - compactValue.Width) / 2, top + tinyName.Height - 0.5));
            }
            else
            {
                dc.DrawText(valueText, new Point(left + (railWidth - valueText.Width) / 2, y));
            }
        }
    }

    private static FormattedText Type(string text, Brush brush, double size, double dpi, bool strong) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            strong ? DigitsBold : Digits,
            size, brush, dpi);
}


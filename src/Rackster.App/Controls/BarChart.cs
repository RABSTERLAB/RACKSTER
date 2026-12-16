using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Vertical bar chart: one bar per value with an optional caption above
/// and label below. Auto-scales to the data maximum unless MaxValue is set.
/// Values arrive pre-scaled by the view-model (%, MB/s, RPM) — the chart only
/// draws. Every brush is a plain DP so skins can feed it DynamicResources.</summary>
public sealed class BarChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(BarChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelsProperty = DependencyProperty.Register(
        nameof(Labels), typeof(string[]), typeof(BarChart),
        new FrameworkPropertyMetadata(Array.Empty<string>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(BarChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat), typeof(string), typeof(BarChart),
        new FrameworkPropertyMetadata("0.#", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShowValuesProperty = DependencyProperty.Register(
        nameof(ShowValues), typeof(bool), typeof(BarChart),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(BarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(BarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(BarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValueBrushProperty = DependencyProperty.Register(
        nameof(ValueBrush), typeof(Brush), typeof(BarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(BarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public string[] Labels { get => (string[])GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string ValueFormat { get => (string)GetValue(ValueFormatProperty); set => SetValue(ValueFormatProperty, value); }
    public bool ShowValues { get => (bool)GetValue(ShowValuesProperty); set => SetValue(ShowValuesProperty, value); }
    public Brush? BarBrush { get => (Brush?)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public Brush? ValueBrush { get => (Brush?)GetValue(ValueBrushProperty); set => SetValue(ValueBrushProperty, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    // Failed DynamicResource -> null brush -> silent render hole. Frozen fallbacks
    // keep the chart alive even before theme resources resolve.
    private static readonly Brush FallbackBar = Frozen(Color.FromRgb(69, 214, 195));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(40, 120, 135, 150));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(126, 146, 176));
    private static readonly Brush FallbackValue = Frozen(Color.FromRgb(226, 232, 240));
    private static readonly Brush FallbackGrid = Frozen(Color.FromArgb(55, 120, 135, 150));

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
        if (width <= 4 || height <= 4) return;

        var values = Values;
        if (values is not { Length: > 0 }) return;
        int n = values.Length;

        var labels = Labels;
        bool hasLabels = labels is { Length: > 0 };
        double topPad = ShowValues ? 17 : 3;
        double bottomPad = hasLabels ? 17 : 3;
        double plotH = height - topPad - bottomPad;
        if (plotH <= 4) return;

        double max = MaxValue;
        if (!double.IsFinite(max) || max <= 0)
        {
            max = values.Where(double.IsFinite).DefaultIfEmpty(0).Max();
            if (!double.IsFinite(max) || max <= 0) max = 1;
        }

        double slot = width / n;
        if (slot <= 2) return;
        double barW = Math.Min(slot * 0.63, 47);
        double pixelScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // No full-width baseline: the track columns already give the bars their
        // floor, and the extra axis line read as a stray stroke cutting through
        // the bar row.

        var barBrush = BarBrush ?? FallbackBar;
        var labelBrush = LabelBrush ?? FallbackLabel;
        var valueBrush = ValueBrush ?? FallbackValue;
        FontFamily mono = MonoFamily();
        var labelTypeface = new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var valueTypeface = new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var culture = CultureInfo.CurrentCulture;

        for (int i = 0; i < n; i++)
        {
            double x = i * slot + (slot - barW) / 2;

            if (TrackBrush is not null)
                dc.DrawGeometry(TrackBrush, null, RoundedTopRect(x, topPad, barW, plotH, 2));

            double v = values[i];
            if (!double.IsFinite(v) || v < 0) v = 0;
            double frac = Math.Clamp(v / max, 0, 1);
            double barH = frac * plotH;
            if (barH > 0.75)
                dc.DrawGeometry(barBrush, null, RoundedTopRect(x, topPad + plotH - barH, barW, barH, Math.Min(3, Math.Min(barW / 2, barH))));

            if (ShowValues && slot >= 22)
            {
                var ft = new FormattedText(v.ToString(ValueFormat, culture), culture, FlowDirection.LeftToRight,
                    valueTypeface, 10, valueBrush, pixelScale);
                if (ft.Width <= slot - 2)
                    dc.DrawText(ft, new Point(i * slot + (slot - ft.Width) / 2,
                        Math.Max(0, topPad + plotH - barH - ft.Height - 2)));
            }

            if (hasLabels && slot >= 22 && i < labels!.Length && labels[i] is { Length: > 0 } text)
            {
                // Let WPF ellipsize once, rather than creating another layout
                // object per character for long process or device names.
                var ft = new FormattedText(text, culture, FlowDirection.LeftToRight,
                    labelTypeface, 9, labelBrush, pixelScale)
                {
                    MaxTextWidth = slot - 4,
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center
                };
                dc.DrawText(ft, new Point(i * slot + 2, topPad + plotH + 2));
            }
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

    /// <summary>Rectangle with rounded top corners (flat on the baseline).</summary>
    private static Geometry RoundedTopRect(double x, double y, double w, double h, double r)
    {
        if (r <= 0.01)
        {
            var rect = new RectangleGeometry(new Rect(x, y, w, h));
            rect.Freeze();
            return rect;
        }
        r = Math.Min(r, Math.Min(w / 2, h));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            // isFilled MUST be true — a false-filled figure is never painted by
            // DrawGeometry(brush, …), which silently emptied every bar.
            ctx.BeginFigure(new Point(x, y + h), true, false);
            ctx.LineTo(new Point(x, y + r), true, false);
            ctx.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(x + w - r, y), true, false);
            ctx.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(x + w, y + h), true, false);
            ctx.Close();
        }
        g.Freeze();
        return g;
    }
}
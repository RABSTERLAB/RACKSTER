using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Oversized HUD numeric readout: corner brackets frame a big
/// auto-fitted number with a bottom-aligned unit, a small kicker label sits on
/// top, and an optional micro-sparkline rides the bottom strip. Values arrive
/// pre-scaled by the view-model — the control only draws. Every brush is a
/// plain DP so skins can feed it DynamicResources.</summary>
public sealed class MinimalDigital : FrameworkElement
{
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(MinimalDigital),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitTextProperty = DependencyProperty.Register(
        nameof(UnitText), typeof(string), typeof(MinimalDigital),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        nameof(LabelText), typeof(string), typeof(MinimalDigital),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitBrushProperty = DependencyProperty.Register(
        nameof(UnitBrush), typeof(Brush), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        nameof(LabelBrush), typeof(Brush), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(MinimalDigital),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string UnitText { get => (string)GetValue(UnitTextProperty); set => SetValue(UnitTextProperty, value); }
    public string LabelText { get => (string)GetValue(LabelTextProperty); set => SetValue(LabelTextProperty, value); }
    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? UnitBrush { get => (Brush?)GetValue(UnitBrushProperty); set => SetValue(UnitBrushProperty, value); }
    public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    // Failed DynamicResource -> null brush -> silent render hole. Neutral gray
    // fallbacks keep the readout alive even before theme resources resolve.
    private static readonly Brush FallbackText = Frozen(Color.FromRgb(214, 218, 224));
    private static readonly Brush FallbackUnit = Frozen(Color.FromRgb(150, 155, 163));
    private static readonly Brush FallbackLabel = Frozen(Color.FromRgb(126, 131, 140));
    private static readonly Brush FallbackAccent = Frozen(Color.FromRgb(138, 144, 154));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(60, 120, 124, 132));

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    // Width-driven renderer: Auto-column slots (MEM/CPU style areas) pass an infinite
    // available width; without this the default zero desired width collapses the column
    // to nothing and the card renders blank for this style.
    protected override Size MeasureOverride(Size availableSize)
        => new Size(double.IsInfinity(availableSize.Width) ? 240.0 : availableSize.Width, 0);

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 8 || height <= 8) return;

        double minDim = Math.Min(width, height);
        double inset = Math.Clamp(minDim * 0.03, 2, 4);
        double arm = Math.Clamp(minDim * 0.14, 5, 20);      // bracket arm ~12-16% of min dim
        double bracketW = Math.Clamp(minDim * 0.014, 1.5, 2);

        var accent = AccentBrush ?? FallbackAccent;
        var textBrush = TextBrush ?? FallbackText;
        var unitBrush = UnitBrush ?? FallbackUnit;
        var labelBrush = LabelBrush ?? FallbackLabel;
        var trackBrush = TrackBrush ?? FallbackTrack;

        // Corner brackets: L-strokes in all four corners.
        var bracketPen = new Pen(accent, bracketW);
        bracketPen.Freeze();
        DrawCornerBracket(dc, bracketPen, inset, inset, arm, true, true);
        DrawCornerBracket(dc, bracketPen, width - inset, inset, arm, false, true);
        DrawCornerBracket(dc, bracketPen, inset, height - inset, arm, true, false);
        DrawCornerBracket(dc, bracketPen, width - inset, height - inset, arm, false, false);

        var culture = CultureInfo.CurrentCulture;
        FontFamily mono = MonoFamily();
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Kicker label on top (never smaller than 8px, shrunk if it overflows).
        double contentTop = inset + 1;
        string label = LabelText ?? "";
        if (label.Length > 0)
        {
            double labelSize = Math.Clamp(minDim * 0.09, 8, 15);
            var labelType = new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            double labelAvail = width - 2 * (inset + arm + 2);
            var labelFt = MakeText(label, culture, labelType, labelSize, labelBrush, pixelsPerDip);
            if (labelFt.Width > labelAvail && labelAvail > 4)
            {
                labelSize *= Math.Max(0.4, labelAvail / labelFt.Width);
                labelFt = MakeText(label, culture, labelType, labelSize, labelBrush, pixelsPerDip);
            }
            dc.DrawText(labelFt, new Point((width - labelFt.Width) / 2, contentTop));
            contentTop += labelFt.Height + Math.Max(2, minDim * 0.02);
        }

        // Bottom micro-sparkline strip (~18% of height) when there is data.
        var values = Values;
        bool hasSpark = values is { Length: >= 2 };
        double stripH = hasSpark ? Math.Min(height * 0.18, height - contentTop - inset - 2) : 0;
        if (hasSpark && stripH < 4) { hasSpark = false; stripH = 0; }
        double sparkBottom = height - inset - 1;

        if (hasSpark)
        {
            double max = MaxValue;
            if (!double.IsFinite(max) || max <= 0)
            {
                max = 0;
                foreach (double v in values!)
                    if (double.IsFinite(v) && v > max) max = v;
                if (max <= 0) max = 1;
            }

            double x0 = inset + 2;
            double x1 = width - inset - 2;
            double plotH = Math.Max(2, stripH - 2);

            var baselinePen = new Pen(trackBrush, 1);
            baselinePen.Freeze();
            dc.DrawLine(baselinePen, new Point(x0, sparkBottom), new Point(x1, sparkBottom));

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                for (int i = 0; i < values!.Length; i++)
                {
                    double v = double.IsFinite(values[i]) ? values[i] : 0;   // NaN would poison the geometry
                    double x = x0 + (x1 - x0) * i / (values.Length - 1);
                    double y = sparkBottom - Math.Clamp(v / max, 0, 1) * plotH;
                    if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }
            line.Freeze();
            var sparkPen = new Pen(accent, 1.5) { LineJoin = PenLineJoin.Round };
            sparkPen.Freeze();
            dc.DrawGeometry(null, sparkPen, line);
        }

        // Middle band: auto-fit the oversized number, unit right of it and
        // bottom-aligned to the number's baseline.
        double bandTop = contentTop;
        double bandBottom = hasSpark ? sparkBottom - stripH - 2 : height - inset;
        double bandH = bandBottom - bandTop;
        if (bandH <= 4) return;

        string valueText = ValueText ?? "";
        string unitText = UnitText ?? "";
        if (valueText.Length == 0 && unitText.Length == 0) return;

        double contentLeft = inset + arm + 3;
        double availW = Math.Max(4, width - 2 * contentLeft);
        var numType = new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var unitType = new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        if (valueText.Length > 0)
        {
            // Start at ~44% of the card height, shrink until number+unit fit.
            double size = Math.Clamp(height * 0.44, 9, 400);
            FormattedText numFt = MakeText(valueText, culture, numType, size, textBrush, pixelsPerDip);
            FormattedText unitFt = unitText.Length > 0
                ? MakeText(unitText, culture, unitType, size * 0.5, unitBrush, pixelsPerDip)
                : null!;
            int guard = 0;
            while (guard++ < 60 && size > 6 &&
                   (numFt.Width + (unitFt?.Width ?? 0) + (unitFt is not null ? 5 : 0) > availW || numFt.Height > bandH))
            {
                size *= 0.9;
                numFt = MakeText(valueText, culture, numType, size, textBrush, pixelsPerDip);
                unitFt = unitText.Length > 0
                    ? MakeText(unitText, culture, unitType, size * 0.5, unitBrush, pixelsPerDip)
                    : null!;
            }

            double groupW = numFt.Width + (unitFt?.Width ?? 0) + (unitFt is not null ? 5 : 0);
            double x = contentLeft + Math.Max(0, (availW - groupW) / 2);
            double y = bandTop + Math.Max(0, (bandH - numFt.Height) / 2);
            dc.DrawText(numFt, new Point(x, y));

            if (unitFt is not null && unitText.Length > 0)
            {
                // Bottom-align the unit to the number's baseline.
                double uy = y + numFt.Baseline - unitFt.Baseline;
                dc.DrawText(unitFt, new Point(x + numFt.Width + 5, uy));
            }
        }
        else if (unitText.Length > 0)
        {
            // Unit-only fallback: center it in the band at a modest size.
            double size = Math.Clamp(Math.Min(bandH * 0.6, width * 0.2), 8, 60);
            var unitFt = MakeText(unitText, culture, unitType, size, unitBrush, pixelsPerDip);
            dc.DrawText(unitFt, new Point(
                contentLeft + Math.Max(0, (availW - unitFt.Width) / 2),
                bandTop + Math.Max(0, (bandH - unitFt.Height) / 2)));
        }
    }

    private static FormattedText MakeText(string text, CultureInfo culture, Typeface type, double size, Brush brush, double pixelsPerDip) =>
        new FormattedText(text, culture, FlowDirection.LeftToRight, type, size, brush, pixelsPerDip);

    /// <summary>One L-shaped corner bracket: a horizontal and a vertical stroke meeting at (x, y).</summary>
    private static void DrawCornerBracket(DrawingContext dc, Pen pen, double x, double y, double arm, bool toRight, bool toDown)
    {
        double hx = toRight ? x + arm : x - arm;
        double vy = toDown ? y + arm : y - arm;
        dc.DrawLine(pen, new Point(x, y), new Point(hx, y));
        dc.DrawLine(pen, new Point(x, y), new Point(x, vy));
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
using System;
using System.Windows;
using System.Windows.Media;
using Orient = System.Windows.Controls.Orientation;

namespace Rackster.App.Controls;

/// <summary>LED-style segmented power bar in the spirit of a retro VU meter:
/// a row (or column) of small rounded segments over a dim track, with an
/// optional peak-hold notch and a slightly brighter cap on the last lit
/// segment. Values arrive pre-scaled by the view-model — the control only
/// draws. Every brush is a plain DP so skins can feed it DynamicResources.</summary>
public sealed class SegmentedBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SegmentCountProperty = DependencyProperty.Register(
        nameof(SegmentCount), typeof(int), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(24, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orient), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(Orient.Horizontal, FrameworkPropertyMetadataOptions.AffectsRender));
    // NaN (or any negative value) means "draw no peak marker".
    public static readonly DependencyProperty PeakValueProperty = DependencyProperty.Register(
        nameof(PeakValue), typeof(double), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PeakBrushProperty = DependencyProperty.Register(
        nameof(PeakBrush), typeof(Brush), typeof(SegmentedBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public int SegmentCount { get => (int)GetValue(SegmentCountProperty); set => SetValue(SegmentCountProperty, value); }
    public Orient Orientation { get => (Orient)GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public double PeakValue { get => (double)GetValue(PeakValueProperty); set => SetValue(PeakValueProperty, value); }
    public Brush? FillBrush { get => (Brush?)GetValue(FillBrushProperty); set => SetValue(FillBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? PeakBrush { get => (Brush?)GetValue(PeakBrushProperty); set => SetValue(PeakBrushProperty, value); }

    public SegmentedBar()
    {
        // The global PEAK HOLD toggle re-renders every bar live. Subscribe on
        // attach / unsubscribe on detach: the static event would otherwise root
        // every instance for the process lifetime.
        Loaded += OnVisualOptionsAttached;
        Unloaded += OnVisualOptionsDetached;
    }

    private void OnVisualOptionsAttached(object sender, RoutedEventArgs e)
        => Services.VisualOptions.Changed += OnVisualOptionsChanged;

    private void OnVisualOptionsDetached(object sender, RoutedEventArgs e)
        => Services.VisualOptions.Changed -= OnVisualOptionsChanged;

    private void OnVisualOptionsChanged() => InvalidateVisual();

    // Failed DynamicResource -> null brush -> silent render hole. Neutral gray
    // fallbacks keep the bar alive even before theme resources resolve.
    private static readonly Brush FallbackFill = Frozen(Color.FromRgb(168, 170, 174));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(48, 120, 122, 128));
    private static readonly Brush FallbackPeak = Frozen(Color.FromRgb(208, 210, 214));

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
        if (width <= 0.5 || height <= 0.5) return;

        bool horizontal = Orientation != Orient.Vertical;
        double length = horizontal ? width : height;   // along the bar
        double thick = horizontal ? height : width;    // across the bar

        int n = Math.Clamp(SegmentCount, 4, 96);
        double gap = Math.Clamp(length * 0.012, 0.5, 3.0);
        double seg = (length - gap * (n - 1)) / n;
        if (seg < 0.75)
        {
            // Tiny card with many segments: drop the gaps rather than vanish.
            gap = 0;
            seg = length / n;
        }
        if (seg < 0.4 || thick < 1) return;

        double radius = Math.Min(2.5, Math.Min(seg, thick) / 2);

        double max = MaxValue;
        double value = Value;
        // MaxValue <= 0 (or a non-finite reading) -> everything reads as track.
        int active = 0;
        if (value > 0 && double.IsFinite(value) && double.IsFinite(max) && max > 0)
            active = Math.Clamp((int)Math.Round(value / max * n), 1, n);

        var fill = FillBrush ?? FallbackFill;
        var track = TrackBrush ?? FallbackTrack;

        for (int i = 0; i < n; i++)
        {
            bool lit = i < active;
            // Horizontal fills left-to-right; vertical fills bottom-to-top (VU style).
            double x = horizontal ? i * (seg + gap) : 0;
            double y = horizontal ? 0 : height - (i + 1) * seg - i * gap;
            var rect = new Rect(x, y, horizontal ? seg : thick, horizontal ? thick : seg);
            var geo = new RectangleGeometry(rect, radius, radius);
            geo.Freeze();
            dc.DrawGeometry(lit ? fill : track, null, geo);
        }

        // Subtle glow: re-draw the last lit segment with a brightened cap.
        if (active > 0)
        {
            int last = active - 1;
            double x = horizontal ? last * (seg + gap) : 0;
            double y = horizontal ? 0 : height - (last + 1) * seg - last * gap;
            var rect = new Rect(x, y, horizontal ? seg : thick, horizontal ? thick : seg);
            var geo = new RectangleGeometry(rect, radius, radius);
            geo.Freeze();
            dc.DrawGeometry(Brighten(fill), null, geo);
        }

        // Peak notch: thin perpendicular line spanning the bar thickness at the
        // PeakValue fraction. Only drawn for a finite 0..MaxValue reading.
        double peak = PeakValue;
        if (Services.VisualOptions.PeakHold && double.IsFinite(peak) && peak >= 0 && double.IsFinite(max) && max > 0 && peak <= max)
        {
            double pos = Math.Clamp(peak / max * length, 0, length);
            var pen = new Pen(PeakBrush ?? FallbackPeak, 2);
            pen.Freeze();
            if (horizontal)
                dc.DrawLine(pen, new Point(pos, 0), new Point(pos, thick));
            else
                dc.DrawLine(pen, new Point(0, height - pos), new Point(thick, height - pos));
        }
    }

    /// <summary>Lighten a solid brush 35% toward white; anything else passes through.</summary>
    private static Brush Brighten(Brush brush)
    {
        if (brush is SolidColorBrush scb)
        {
            Color c = scb.Color;
            byte r = (byte)(c.R + (255 - c.R) * 0.35);
            byte g = (byte)(c.G + (255 - c.G) * 0.35);
            byte b = (byte)(c.B + (255 - c.B) * 0.35);
            var lit = new SolidColorBrush(Color.FromArgb(c.A, r, g, b));
            lit.Freeze();
            return lit;
        }
        return brush;
    }
}
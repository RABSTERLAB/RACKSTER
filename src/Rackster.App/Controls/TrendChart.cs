using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Two-series line chart over one shared scale — send-vs-receive style
/// traces. Auto-scales to the largest value across both series unless MaxValue
/// is set; the first series can carry a soft fill, the second stays a line.</summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty Series1Property = DependencyProperty.Register(
        nameof(Series1), typeof(double[]), typeof(TrendChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty Series2Property = DependencyProperty.Register(
        nameof(Series2), typeof(double[]), typeof(TrendChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty Stroke1Property = DependencyProperty.Register(
        nameof(Stroke1), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty Stroke2Property = DependencyProperty.Register(
        nameof(Stroke2), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty Fill1Property = DependencyProperty.Register(
        nameof(Fill1), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(TrendChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Series1 { get => (double[])GetValue(Series1Property); set => SetValue(Series1Property, value); }
    public double[] Series2 { get => (double[])GetValue(Series2Property); set => SetValue(Series2Property, value); }
    public Brush? Stroke1 { get => (Brush?)GetValue(Stroke1Property); set => SetValue(Stroke1Property, value); }
    public Brush? Stroke2 { get => (Brush?)GetValue(Stroke2Property); set => SetValue(Stroke2Property, value); }
    public Brush? Fill1 { get => (Brush?)GetValue(Fill1Property); set => SetValue(Fill1Property, value); }
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }

    // Failed DynamicResource -> null brush -> silent render hole. Frozen fallbacks
    // keep the chart alive even before theme resources resolve.
    private static readonly Brush FallbackStroke1 = Frozen(Color.FromRgb(69, 214, 195));
    private static readonly Brush FallbackStroke2 = Frozen(Color.FromRgb(96, 165, 250));
    private static readonly Brush FallbackGrid = Frozen(Color.FromArgb(55, 120, 135, 150));

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 4 || ActualHeight <= 4) return;
        Rect plot = TelemetryTrace.Plot(ActualWidth, ActualHeight, true);
        TelemetryTrace.DrawGrid(dc, plot, GridBrush ?? FallbackGrid, true);
        var first = Series1;
        var second = Series2;
        int length = Math.Max(first?.Length ?? 0, second?.Length ?? 0);
        if (length == 0) return;

        double max = double.IsFinite(MaxValue) && MaxValue > 0 ? MaxValue :
            Math.Max(TelemetryTrace.Maximum(first), TelemetryTrace.Maximum(second));
        max = Math.Max(1e-9, max);
        if (first is { Length: > 0 })
            TelemetryTrace.Draw(dc, plot, first, length, max, Stroke1 ?? FallbackStroke1, Fill1, true);
        if (second is { Length: > 0 })
            TelemetryTrace.Draw(dc, plot, second, length, max, Stroke2 ?? FallbackStroke2, null, true);
    }
}
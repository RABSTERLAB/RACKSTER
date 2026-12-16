using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(Sparkline),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(69, 214, 195)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(55, 120, 135, 150)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty InstrumentTraceProperty = DependencyProperty.Register(
        nameof(InstrumentTrace), typeof(bool), typeof(Sparkline),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool InstrumentTrace { get => (bool)GetValue(InstrumentTraceProperty); set => SetValue(InstrumentTraceProperty, value); }

    public double[] Values
    {
        get => (double[])GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    // Failed DynamicResource → null brush → Pen ctor throws in the render pass. Frozen fallbacks.
    private static readonly SolidColorBrush FallbackGrid = Frozen(Color.FromArgb(55, 120, 135, 150));
    private static readonly SolidColorBrush FallbackStroke = Frozen(Color.FromRgb(69, 214, 195));

    private static SolidColorBrush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 4 || ActualHeight <= 4) return;
        bool instrument = InstrumentTrace && ActualHeight >= 22;
        Rect plot = TelemetryTrace.Plot(ActualWidth, ActualHeight, instrument);
        TelemetryTrace.DrawGrid(dc, plot, GridBrush ?? FallbackGrid, instrument);
        if (Values is not { Length: > 0 } values) return;

        double max = double.IsFinite(MaxValue) && MaxValue > 0 ? MaxValue : TelemetryTrace.Maximum(values);
        TelemetryTrace.Draw(dc, plot, values, values.Length, Math.Max(1e-9, max),
            Stroke ?? FallbackStroke, Fill, instrument);
    }
}

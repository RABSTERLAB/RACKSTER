using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Rackster.App.Controls;

/// <summary>Volume-bar power indicator: a vertical shaft of LED-style segments
/// that light up to the live wattage — green at the bottom, yellow through the
/// elevated band, red above critical. The lit level eases with mechanical
/// inertia (the timer stops once it settles). Gated rows are hidden by the
/// view; a badge pill takes their place. Readings only, never control.</summary>
public sealed class ElevatorShaft : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(string), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata("nominal", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AmberBrushProperty = DependencyProperty.Register(
        nameof(AmberBrush), typeof(Brush), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty DangerBrushProperty = DependencyProperty.Register(
        nameof(DangerBrush), typeof(Brush), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ElevatedAtProperty = DependencyProperty.Register(
        nameof(ElevatedAt), typeof(double), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CriticalAtProperty = DependencyProperty.Register(
        nameof(CriticalAt), typeof(double), typeof(ElevatorShaft),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string Level { get => (string)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush? AmberBrush { get => (Brush?)GetValue(AmberBrushProperty); set => SetValue(AmberBrushProperty, value); }
    public Brush? DangerBrush { get => (Brush?)GetValue(DangerBrushProperty); set => SetValue(DangerBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public double ElevatedAt { get => (double)GetValue(ElevatedAtProperty); set => SetValue(ElevatedAtProperty, value); }
    public double CriticalAt { get => (double)GetValue(CriticalAtProperty); set => SetValue(CriticalAtProperty, value); }

    private double _display;
    private readonly DispatcherTimer? _timer;

    public ElevatorShaft()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += OnTick;
        Loaded += (_, _) => EnsureTimer();
        Unloaded += (_, _) => _timer?.Stop();
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var shaft = (ElevatorShaft)d;
        shaft.EnsureTimer();
        shaft.InvalidateVisual();
    }

    private void EnsureTimer()
    {
        if (_timer is not null && !_timer.IsEnabled) _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        double diff = Value - _display;
        if (Math.Abs(diff) < 0.05)
        {
            _display = Value;
            _timer?.Stop();
        }
        else
        {
            _display += diff * 0.22;   // elevator inertia
        }
        InvalidateVisual();
    }

    // Frozen fallbacks for failed DynamicResource lookups.
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(60, 120, 135, 150));
    private static readonly Brush FallbackAmber = Frozen(Color.FromRgb(255, 183, 3));
    private static readonly Brush FallbackDanger = Frozen(Color.FromRgb(255, 59, 92));
    private static readonly Brush FallbackText = Frozen(Color.FromRgb(226, 232, 240));
    private static readonly Brush Green = Frozen(Color.FromRgb(61, 220, 132));

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 10 || h <= 10) return;

        double trackX = 10;
        double trackW = 34;
        double trackTop = 12;
        double trackBottom = h - 14;
        double trackH = trackBottom - trackTop;
        if (trackH <= 12) return;

        double max = MaxValue > 0 ? MaxValue : 1;
        var crit = DangerBrush ?? FallbackDanger;
        var hot = AmberBrush ?? FallbackAmber;
        var text = TextBrush ?? FallbackText;

        // Shaft track
        dc.DrawRoundedRectangle(TrackBrush ?? FallbackTrack, null, new Rect(trackX, trackTop, trackW, trackH), 7, 7);

        // Floor ticks + scale labels at 0 / 25 / 50 / 75 / 100 % of full scale
        var tickPen = new Pen(WithAlpha(text, 70), 1);
        tickPen.Freeze();
        var labelBrush = WithAlpha(text, 115);
        FontFamily mono = MonoFamily();
        var culture = CultureInfo.CurrentCulture;
        var labelType = new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        for (int i = 0; i <= 4; i++)
        {
            double frac = i / 4.0;
            double y = trackTop + (1 - frac) * trackH;
            dc.DrawLine(tickPen, new Point(trackX + 5, y), new Point(trackX + trackW - 5, y));
            var ft = new FormattedText(Math.Round(max * frac).ToString("0", culture), culture,
                FlowDirection.LeftToRight, labelType, 7, labelBrush);
            dc.DrawText(ft, new Point(trackX + trackW + 6, y - ft.Height / 2));
        }

        // Volume-bar segments: green at the bottom, yellow through the elevated
        // band, red above critical — lit up to the eased display value.
        double p = Math.Clamp(_display / max, 0, 1);
        double elevFrac = ElevatedAt > 0 ? Math.Clamp(ElevatedAt / max, 0.05, 0.98) : 0.6;
        double critFrac = CriticalAt > 0 ? Math.Clamp(CriticalAt / max, elevFrac + 0.02, 1.0) : Math.Min(1.0, elevFrac + 0.2);

        // Segment density adapts to the shaft height so short shafts stay readable.
        int segments = trackH >= 180 ? 22 : trackH >= 110 ? 14 : 8;
        const double SegGap = 2;
        double segH = (trackH - SegGap * (segments - 1)) / segments;
        for (int i = 0; i < segments; i++)
        {
            double segFrac = (i + 0.5) / segments;
            if (segFrac > p) break;
            double sy = trackBottom - (i + 1) * segH - i * SegGap;
            // Nominal segments follow the app accent (the user: the rails must react
            // to theme/accent changes); elevated/critical keep amber/danger.
            Brush segBrush = segFrac >= critFrac ? crit : segFrac >= elevFrac ? hot : (AccentBrush ?? Green);
            dc.DrawRoundedRectangle(segBrush, null, new Rect(trackX + 3, sy, trackW - 6, segH), 2, 2);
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

    private static Brush WithAlpha(Brush brush, byte alpha)
    {
        if (brush is SolidColorBrush scb)
        {
            Color c = scb.Color;
            c.A = alpha;
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        return brush;
    }
}
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Rackster.App.Controls;

/// <summary>Analog dial gauge in the spirit of a classic automotive coolant
/// temperature gauge: bezel, C–H scale, sparse tick marks that turn amber/red
/// inside the row's elevated/critical zones, and a red needle that eases to
/// the live value with mechanical inertia. Every surface is a themeable brush
/// so the dial adopts the active skin.</summary>
public sealed class AnalogTempGauge : FrameworkElement
{
    private const double StartDeg = 150;   // C — bottom-left
    private const double SweepDeg = 240;   // … through the top … to H — bottom-right

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(string), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata("nominal", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ElevatedAtProperty = DependencyProperty.Register(
        nameof(ElevatedAt), typeof(double), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CriticalAtProperty = DependencyProperty.Register(
        nameof(CriticalAt), typeof(double), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FaceBrushProperty = DependencyProperty.Register(
        nameof(FaceBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BezelBrushProperty = DependencyProperty.Register(
        nameof(BezelBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TickBrushProperty = DependencyProperty.Register(
        nameof(TickBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HotBrushProperty = DependencyProperty.Register(
        nameof(HotBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CriticalBrushProperty = DependencyProperty.Register(
        nameof(CriticalBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(AnalogTempGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public string Level { get => (string)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public double ElevatedAt { get => (double)GetValue(ElevatedAtProperty); set => SetValue(ElevatedAtProperty, value); }
    public double CriticalAt { get => (double)GetValue(CriticalAtProperty); set => SetValue(CriticalAtProperty, value); }
    public Brush? FaceBrush { get => (Brush?)GetValue(FaceBrushProperty); set => SetValue(FaceBrushProperty, value); }
    public Brush? BezelBrush { get => (Brush?)GetValue(BezelBrushProperty); set => SetValue(BezelBrushProperty, value); }
    public Brush? TickBrush { get => (Brush?)GetValue(TickBrushProperty); set => SetValue(TickBrushProperty, value); }
    public Brush? HotBrush { get => (Brush?)GetValue(HotBrushProperty); set => SetValue(HotBrushProperty, value); }
    public Brush? CriticalBrush { get => (Brush?)GetValue(CriticalBrushProperty); set => SetValue(CriticalBrushProperty, value); }
    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? AccentBrush { get => (Brush?)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    private double _display;
    private readonly DispatcherTimer? _timer;

    public AnalogTempGauge()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += OnTick;
        Loaded += (_, _) => UpdateAnimation();
        Unloaded += (_, _) => StopAndSync();
        IsVisibleChanged += (_, _) => UpdateAnimation();
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var gauge = (AnalogTempGauge)d;
        gauge.UpdateAnimation();
        gauge.InvalidateVisual();
    }

    private void UpdateAnimation()
    {
        // Hidden variants still receive binding updates. Do not spend render
        // ticks animating an off-screen gauge or chasing non-finite telemetry.
        if (!IsLoaded || !IsVisible || !double.IsFinite(Value) ||
            !double.IsFinite(_display) || Math.Abs(Value - _display) < 0.05)
        {
            StopAndSync();
            return;
        }
        if (_timer is not null && !_timer.IsEnabled) _timer.Start();
    }

    private void StopAndSync()
    {
        _timer?.Stop();
        _display = double.IsFinite(Value) ? Value : 0;
        InvalidateVisual();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!double.IsFinite(Value) || !double.IsFinite(_display))
        {
            _display = double.IsFinite(Value) ? Value : 0;
            _timer?.Stop();
            InvalidateVisual();
            return;
        }
        double diff = Value - _display;
        if (Math.Abs(diff) < 0.05)
        {
            _display = Value;
            _timer?.Stop();
        }
        else
        {
            _display += diff * 0.18;   // needle inertia
        }
        InvalidateVisual();
    }

    // Frozen fallbacks for failed DynamicResource lookups.
    private static readonly Brush FallbackFace = Frozen(Color.FromRgb(24, 29, 39));
    private static readonly Brush FallbackBezel = Frozen(Color.FromRgb(62, 74, 94));
    private static readonly Brush FallbackTick = Frozen(Color.FromRgb(126, 146, 176));
    private static readonly Brush FallbackHot = Frozen(Color.FromRgb(255, 183, 3));
    private static readonly Brush FallbackCrit = Frozen(Color.FromRgb(255, 59, 92));
    private static readonly Brush FallbackText = Frozen(Color.FromRgb(226, 232, 240));

    private static Brush Frozen(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 14) return;
        double cx = ActualWidth / 2;
        double cy = ActualHeight / 2;
        double R = size / 2 - 1;

        var face = FaceBrush ?? FallbackFace;
        var bezel = BezelBrush ?? FallbackBezel;
        var tickBrush = TickBrush ?? FallbackTick;
        var hot = HotBrush ?? FallbackHot;
        var crit = CriticalBrush ?? FallbackCrit;
        var text = TextBrush ?? FallbackText;
        // Needle identity follows the app accent (the user: the dial must react to
        // theme/accent changes); critical level keeps the danger red.
        var accent = AccentBrush ?? crit;

        // Bezel ring + dial face
        dc.DrawEllipse(face, new Pen(bezel, Math.Max(3, R * 0.07)), new Point(cx, cy), R - 1, R - 1);

        // Inner rim
        var rimPen = new Pen(WithAlpha(tickBrush, 55), 1);
        rimPen.Freeze();
        dc.DrawEllipse(null, rimPen, new Point(cx, cy), R * 0.84, R * 0.84);

        double max = MaxValue > 0 ? MaxValue : 100;
        double elevFrac = ElevatedAt > 0 ? Math.Clamp(ElevatedAt / max, 0.05, 0.98) : 0.75;
        double critFrac = CriticalAt > 0 ? Math.Clamp(CriticalAt / max, elevFrac + 0.02, 1.0) : Math.Min(1.0, elevFrac + 0.15);

        // Zone bands near the rim: amber = elevated band, red = critical band
        DrawArc(dc, hot, cx, cy, R * 0.90, FracToDeg(elevFrac), FracToDeg(critFrac) - FracToDeg(elevFrac), 2.5);
        DrawArc(dc, crit, cx, cy, R * 0.90, FracToDeg(critFrac), FracToDeg(1.0) - FracToDeg(critFrac), 2.5);

        // Ticks: nine majors; zone-colored; the mid tick longer and white (the reference's "50")
        var culture = CultureInfo.CurrentCulture;
        FontFamily mono = MonoFamily();
        var tickType = new Typeface(mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        for (int i = 0; i <= 8; i++)
        {
            double frac = i / 8.0;
            double deg = FracToDeg(frac);
            Brush tc = frac >= critFrac ? crit : frac >= elevFrac ? hot : tickBrush;
            if (i == 4) tc = text;
            double len = i == 4 ? R * 0.15 : R * 0.10;
            var tp = new Pen(tc, i == 4 ? 2.0 : 1.4);
            tp.Freeze();
            dc.DrawLine(tp, PointOn(cx, cy, R * 0.78 - len, deg), PointOn(cx, cy, R * 0.78, deg));

            if (i == 0 || i == 8)
            {
                var chFt = new FormattedText(i == 0 ? "C" : "H", culture, FlowDirection.LeftToRight,
                    tickType, 8.5, tickBrush);
                Point cp = PointOn(cx, cy, R * 0.58, deg + (i == 0 ? -7 : 7));
                dc.DrawText(chFt, new Point(cp.X - chFt.Width / 2, cp.Y - chFt.Height / 2));
            }
            else if (i == 4)
            {
                var midFt = new FormattedText(Math.Round(max * 0.5).ToString("0", culture), culture,
                    FlowDirection.LeftToRight, tickType, 8, text);
                Point mp = PointOn(cx, cy, R * 0.58, deg);
                dc.DrawText(midFt, new Point(mp.X - midFt.Width / 2, mp.Y - midFt.Height / 2));
            }
        }

        // Red needle eases to the live value (NaN guard: a non-finite value would
        // poison the geometry coordinates and throw inside OnRender).
        double p = double.IsFinite(_display) ? Math.Clamp(_display / max, 0, 1) : 0;
        double rad = FracToDeg(p) * Math.PI / 180;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double tipX = cx + R * 0.70 * cos, tipY = cy + R * 0.70 * sin;
        double tailX = cx - R * 0.12 * cos, tailY = cy - R * 0.12 * sin;
        double perpX = -sin * 2.6, perpY = cos * 2.6;
        var needle = new StreamGeometry();
        using (var nctx = needle.Open())
        {
            nctx.BeginFigure(new Point(tipX, tipY), true, true);
            nctx.LineTo(new Point(tailX + perpX, tailY + perpY), true, false);
            nctx.LineTo(new Point(tailX - perpX, tailY - perpY), true, false);
            nctx.Close();
        }
        needle.Freeze();
        dc.DrawGeometry(Level == "critical" ? crit : accent, null, needle);

        // Hub
        double hubR = Math.Max(3, R * 0.06);
        dc.DrawEllipse(face, new Pen(Level == "critical" ? crit : accent, 1.5), new Point(cx, cy), hubR, hubR);

        // Value + unit in the lower dial
        Brush valueBrush = Level == "critical" ? crit : Level == "elevated" ? hot : text;
        var valFt = new FormattedText(ValueText, culture, FlowDirection.LeftToRight,
            new Typeface(mono, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 15, valueBrush);
        dc.DrawText(valFt, new Point(cx - valFt.Width / 2, cy + R * 0.28));
        if (!string.IsNullOrEmpty(Unit))
        {
            var unitFt = new FormattedText(Unit, culture, FlowDirection.LeftToRight, tickType, 8, tickBrush);
            dc.DrawText(unitFt, new Point(cx - unitFt.Width / 2, cy + R * 0.28 + valFt.Height + 1));
        }
    }

    private double FracToDeg(double frac) => StartDeg + frac * SweepDeg;

    private static Point PointOn(double cx, double cy, double r, double deg)
    {
        double rad = deg * Math.PI / 180;
        return new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
    }

    private static void DrawArc(DrawingContext dc, Brush brush, double cx, double cy, double r, double startDeg, double sweepDeg, double thickness)
    {
        if (sweepDeg <= 0.2 || r <= 1) return;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(PointOn(cx, cy, r, startDeg), false, false);
            ctx.ArcTo(PointOn(cx, cy, r, startDeg + sweepDeg), new Size(r, r), 0,
                sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geo);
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
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

public enum DialFace { Classic, Neon }

public sealed partial class RadialGauge
{
    public static readonly DependencyProperty FaceProperty = DependencyProperty.Register(
        nameof(Face), typeof(DialFace), typeof(RadialGauge),
        new FrameworkPropertyMetadata(DialFace.Classic, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PercentScaleProperty = DependencyProperty.Register(
        nameof(PercentScale), typeof(bool), typeof(RadialGauge),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HasReadingProperty = DependencyProperty.Register(
        nameof(HasReading), typeof(bool), typeof(RadialGauge),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public DialFace Face { get => (DialFace)GetValue(FaceProperty); set => SetValue(FaceProperty, value); }
    public bool PercentScale { get => (bool)GetValue(PercentScaleProperty); set => SetValue(PercentScaleProperty, value); }
    public bool HasReading { get => (bool)GetValue(HasReadingProperty); set => SetValue(HasReadingProperty, value); }

    private const int NeonBars = 36;
    private const double TravelStart = 135;
    private const double TravelSweep = 270;
    private static readonly Typeface DialTypeface = new("Cascadia Mono, Consolas");
    private FaceKey _faceKey;
    private DrawingGroup? _backing;
    private Geometry[] _neonBars = [];
    private Pen[] _neonPens = [];
    private Pen[] _bloomPens = [];
    private int _faceBarCount;
    private double _travelRadius;
    private double _band;

    private readonly record struct FaceKey(Point Center, double Radius,
        Color Accent, Color Track, Color Ink, Color Danger, bool Ticks, bool Scale, bool Spectrum, double Dpi);

    private void DrawNeonInstrument(DrawingContext dc, Point center, double radius, double fraction,
        Color accent, Color track, Color danger)
    {
        Color ink = ColorOf(TickBrush, Color.FromRgb(149, 170, 188));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var key = new FaceKey(center, radius, accent, track, ink, danger, ShowTicks, PercentScale, HeatScale, dpi);
        if (_backing is null || _faceKey != key) BuildFace(key);
        dc.DrawDrawing(_backing!);

        if (!HasReading || !double.IsFinite(Value) || !double.IsFinite(MaxValue) || MaxValue <= 0) return;
        double lit = fraction * _faceBarCount;
        int full = Math.Clamp((int)lit, 0, _faceBarCount);
        for (int i = 0; i < full; i++)
        {
            dc.DrawGeometry(null, _bloomPens[i], _neonBars[i]);
            dc.DrawGeometry(null, _neonPens[i], _neonBars[i]);
        }

        double partial = lit - full;
        if (full < _faceBarCount && partial > 0.14)
        {
            var part = TravelSegment(center, _travelRadius, (full + 0.12) / _faceBarCount,
                (full + Math.Min(0.87, partial)) / _faceBarCount);
            dc.DrawGeometry(null, _bloomPens[full], part);
            dc.DrawGeometry(null, _neonPens[full], part);
        }

        Point tip = TravelPoint(center, _travelRadius, fraction);
        if (fraction > 0.006)
        {
            Color tipColor = SignalColor(key, fraction);
            var halo = new RadialGradientBrush(WithAlpha(tipColor, 0.66), WithAlpha(tipColor, 0));
            halo.Freeze();
            dc.DrawEllipse(halo, null, tip, _band * 1.65, _band * 1.65);
            dc.DrawEllipse(Brush(tipColor), null, tip, _band * 0.51, _band * 0.51);
            dc.DrawEllipse(Brushes.White, null, tip, _band * 0.19, _band * 0.19);
        }

        if (ShowPeak && Services.VisualOptions.PeakHold && double.IsFinite(_peak) && _peak > 0)
        {
            double peak = Math.Clamp(_peak / MaxValue, 0, 1);
            if (peak > 0.012 && Math.Abs(peak - fraction) > 0.018)
            {
                Color peakColor = ColorOf(PeakBrush, Color.FromRgb(255, 189, 64));
                Point a = TravelPoint(center, _travelRadius - _band * 0.58, peak);
                Point b = TravelPoint(center, _travelRadius + _band * 0.76, peak);
                dc.DrawLine(PenOf(WithAlpha(peakColor, 0.25), 5), a, b);
                dc.DrawLine(PenOf(peakColor, 1.6), a, b);
            }
        }

        if (ShowNeedle)
        {
            Color needle = ColorOf(NeedleBrush, accent);
            Point end = TravelPoint(center, _travelRadius * 0.71, fraction);
            Point tail = center - (end - center) * 0.15;
            dc.DrawLine(PenOf(WithAlpha(accent, 0.31), 8.5), tail, end);
            dc.DrawLine(PenOf(needle, 2.5), tail, end);
            dc.DrawEllipse(Brush(track), PenOf(accent, 1.9), center, 7, 7);
            dc.DrawEllipse(Brush(needle), null, center, 2.5, 2.5);
        }
    }

    private void BuildFace(FaceKey key)
    {
        _faceKey = key;
        Point c = key.Center;
        double r = key.Radius;
        _travelRadius = r * 0.80;
        _band = Math.Clamp(r * 0.11, 5.0, 13.0);
        _faceBarCount = NeonBars;
        _neonBars = new Geometry[_faceBarCount];
        _neonPens = new Pen[_faceBarCount];
        _bloomPens = new Pen[_faceBarCount];

        var group = new DrawingGroup();
        using (DrawingContext dc = group.Open())
        {
            var well = new RadialGradientBrush(
                WithAlpha(key.Accent, 0.235), WithAlpha(key.Accent, 0.018))
            {
                GradientOrigin = new Point(0.5, 0.20),
                Center = new Point(0.5, 0.5), RadiusX = 0.56, RadiusY = 0.56
            };
            well.Freeze();
            dc.DrawEllipse(well, PenOf(WithAlpha(key.Ink, 0.30), 0.85), c, r * 0.96, r * 0.96);
            var bezel = Arc(c, r * 0.945, TravelStart, TravelStart + TravelSweep);
            dc.DrawGeometry(null, PenOf(WithAlpha(key.Accent, 0.20), 4), bezel);
            dc.DrawGeometry(null, PenOf(WithAlpha(key.Accent, 0.68), 1.25), bezel);
            dc.DrawGeometry(null, PenOf(WithAlpha(key.Accent, 0.32), 1), Arc(c, r * 0.58, 135, 405));
            dc.DrawGeometry(null, PenOf(WithAlpha(key.Accent, 0.20), 1), Arc(c, r * 0.91, 68, 112));

            for (int i = 0; i < _faceBarCount; i++)
            {
                var step = TravelSegment(c, _travelRadius, (i + 0.12) / _faceBarCount, (i + 0.87) / _faceBarCount);
                Color signal = SignalColor(key, (i + 0.5) / _faceBarCount);
                _neonBars[i] = step;
                _neonPens[i] = PenOf(signal, _band);
                _bloomPens[i] = PenOf(WithAlpha(signal, 0.30), _band * 1.52);
                dc.DrawGeometry(null, PenOf(WithAlpha(key.Track, 0.62), _band + 1), step);
                dc.DrawGeometry(null, PenOf(WithAlpha(signal, key.Spectrum && i >= 31 ? 0.41 : 0.24), _band), step);
            }

            if (key.Ticks)
            {
                Pen minor = PenOf(WithAlpha(key.Ink, 0.48), 0.75);
                Pen major = PenOf(WithAlpha(key.Ink, 0.95), 1.35);
                Brush labelBrush = Brush(WithAlpha(key.Ink, 0.97));
                for (int i = 0; i <= 40; i++)
                {
                    bool fifth = i % 10 == 0;
                    double f = i / 40.0;
                    Point from = TravelPoint(c, r * 0.714, f);
                    Point to = TravelPoint(c, r * (fifth ? 0.639 : 0.680), f);
                    dc.DrawLine(fifth ? major : minor, from, to);
                    if (!fifth || !key.Scale || r < 60) continue;
                    var text = new FormattedText((i * 2.5).ToString("0", CultureInfo.CurrentCulture),
                        CultureInfo.CurrentCulture, FlowDirection.LeftToRight, DialTypeface, r * 0.104,
                        labelBrush, key.Dpi);
                    Point p = TravelPoint(c, r * 0.562, f);
                    dc.DrawText(text, new Point(p.X - text.Width / 2, p.Y - text.Height / 2));
                }
            }
        }
        group.Freeze();
        _backing = group;
    }

    private static Color SignalColor(FaceKey key, double fraction)
    {
        if (!key.Spectrum) return key.Accent;
        if (fraction >= 0.86) return Blend(key.Danger, Heat(fraction), 0.23);
        return Blend(key.Accent, Heat(fraction), 0.32 + fraction * 0.57);
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R * (1 - t) + b.R * t),
        (byte)Math.Round(a.G * (1 - t) + b.G * t),
        (byte)Math.Round(a.B * (1 - t) + b.B * t));

    private static Pen PenOf(Color color, double width)
    {
        var pen = new Pen(Brush(color), width);
        pen.Freeze();
        return pen;
    }

    private static Point TravelPoint(Point c, double radius, double fraction) =>
        Polar(c, radius, TravelStart + TravelSweep * fraction);

    private static Geometry TravelSegment(Point c, double radius, double start, double end) =>
        Arc(c, radius, TravelStart + TravelSweep * start, TravelStart + TravelSweep * end);

    private static Point Polar(Point c, double r, double degrees)
    {
        double a = degrees * Math.PI / 180.0;
        return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }
}


using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rackster.App.Controls;

/// <summary>
/// Rotating turbine/fan rotor gauge. Blades spin at a visual rate proportional to
/// the live RPM (scaled and clamped so real fan speeds read as motion, not strobe).
/// RPM text is overlaid by the parent; this control draws the rotor only.
/// </summary>
public sealed class FanGauge : FrameworkElement
{
    public static readonly DependencyProperty RpmProperty = DependencyProperty.Register(
        nameof(Rpm), typeof(double), typeof(FanGauge),
        new FrameworkPropertyMetadata(0.0,
            FrameworkPropertyMetadataOptions.AffectsRender,
            OnRpmPropertyChanged));

    private static void OnRpmPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FanGauge gauge)
            gauge.UpdateSpin();
    }

    public static readonly DependencyProperty BladeBrushProperty = DependencyProperty.Register(
        nameof(BladeBrush), typeof(Brush), typeof(FanGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
        nameof(RingBrush), typeof(Brush), typeof(FanGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HubBrushProperty = DependencyProperty.Register(
        nameof(HubBrush), typeof(Brush), typeof(FanGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly RotateTransform _rotate = new();
    private double _secondsPerRev;

    public double Rpm
    {
        get => (double)GetValue(RpmProperty);
        set => SetValue(RpmProperty, value);
    }

    public Brush? BladeBrush
    {
        get => (Brush?)GetValue(BladeBrushProperty);
        set => SetValue(BladeBrushProperty, value);
    }

    public Brush? RingBrush
    {
        get => (Brush?)GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public Brush? HubBrush
    {
        get => (Brush?)GetValue(HubBrushProperty);
        set => SetValue(HubBrushProperty, value);
    }

    public FanGauge()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        RenderTransform = _rotate;
        Loaded += (_, _) => UpdateSpin();
        Unloaded += (_, _) => StopSpin();
        IsVisibleChanged += (_, _) => UpdateSpin();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        // The rotor is drawn around the element's centre, so the spin axis must match it.
        // Left at the default (0,0) the whole fan orbits around its top-left corner instead
        // of spinning in place — the "off-axis" wobble.
        _rotate.CenterX = ActualWidth / 2.0;
        _rotate.CenterY = ActualHeight / 2.0;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 8) return;

        var center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
        double radius = size / 2.0 - 2.0;

        Color bladeColor = (BladeBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x35, 0xE0, 0xC8);
        Color ringColor = (RingBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x2A, 0x4A, 0x52);
        Color hubColor = (HubBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x0A, 0x14, 0x1D);

        // Accent backlight hugs the turbine rather than lighting up the label.
        var glow = new RadialGradientBrush(WithAlpha(bladeColor, 0.34), WithAlpha(bladeColor, 0));
        glow.Freeze();
        dc.DrawEllipse(glow, null, center, radius * 1.10, radius * 1.10);

        // Outer shroud ring (the fan frame).
        var ringPen = new Pen(Frozen(ringColor), Math.Max(1.5, radius * 0.07));
        dc.DrawEllipse(null, ringPen, center, radius * 0.95, radius * 0.95);

        // Seven swept petals: wide FILLED blades with a strong tangential lean,
        // like a real axial fan. Filled silhouettes still read as a fan at tile
        // scale - the old thin arc strokes blurred into a featureless circle -
        // and the filled blades make the RPM spin animation unmistakable.
        const int bladeCount = 7;
        double sector = 360.0 / bladeCount;
        double hubR = radius * 0.24;
        double rIn = hubR * 0.98;            // roots tuck under the hub disc
        double rOut = radius * 0.86;
        double rimSpan = sector * 0.60;      // blade width at the rim
        double sweep = sector * 0.58;        // tangential lean of the leading edge

        var bladeFill = Frozen(WithAlpha(bladeColor, 0.92));
        var bladeFillAlt = Frozen(WithAlpha(bladeColor, 0.78));
        for (int i = 0; i < bladeCount; i++)
        {
            double th = i * sector - 90.0;   // first blade points up
            Point rootLead = Polar(center, rIn, th);
            Point tipLead = Polar(center, rOut, th + sweep);
            Point tipTrail = Polar(center, rOut, th + sweep + rimSpan);
            Point rootTrail = Polar(center, rIn, th + rimSpan * 0.62);
            Point cpLead = Polar(center, (rIn + rOut) * 0.55, th + sweep * 0.80);
            Point cpTrail = Polar(center, (rIn + rOut) * 0.42, th + sweep + rimSpan * 0.75);

            var fig = new StreamGeometry();
            using (StreamGeometryContext ctx = fig.Open())
            {
                ctx.BeginFigure(rootLead, true, true);
                ctx.QuadraticBezierTo(cpLead, tipLead, true, true);            // curved leading edge
                ctx.ArcTo(tipTrail, new Size(rOut, rOut), 0, false, SweepDirection.Clockwise, true, true);
                ctx.QuadraticBezierTo(cpTrail, rootTrail, true, true);         // trailing edge
                // Closing chord runs under the hub disc - hidden.
            }
            fig.Freeze();
            dc.DrawGeometry(i % 2 == 0 ? bladeFill : bladeFillAlt, null, fig);
        }

        // Hub disc + spindle ring + center dot.
        dc.DrawEllipse(Frozen(hubColor), null, center, hubR, hubR);
        var hubRingPen = new Pen(Frozen(WithAlpha(bladeColor, 0.65)), Math.Max(1.0, radius * 0.045));
        dc.DrawEllipse(null, hubRingPen, center, hubR, hubR);
        double dotR = Math.Max(0.8, hubR * 0.28);
        dc.DrawEllipse(Frozen(WithAlpha(bladeColor, 0.9)), null, center, dotR, dotR);
    }

    private void StopSpin()
    {
        if (_secondsPerRev == 0) return;
        _rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _rotate.Angle = 0;
        _secondsPerRev = 0;
    }

    private void UpdateSpin()
    {
        double rpm = Rpm;
        if (!IsLoaded || !IsVisible || !SystemParameters.ClientAreaAnimation ||
            !double.IsFinite(rpm) || rpm <= 1)
        {
            StopSpin();
            return;
        }

        // Visual rate: clamp so 0-3000+ RPM maps to a readable 0.2-3 rev/s.
        double visualRps = Math.Clamp(rpm / 1000.0, 0.2, 3.0);
        double secondsPerRev = 1.0 / visualRps;

        // Only restart the animation on a meaningful change (avoids jitter on tiny fluctations).
        if (_secondsPerRev > 0 && Math.Abs(secondsPerRev - _secondsPerRev) / _secondsPerRev < 0.08)
            return;

        _secondsPerRev = secondsPerRev;
        var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(secondsPerRev))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        _rotate.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color WithAlpha(Color color, double alpha)
        => Color.FromArgb((byte)(255 * alpha), color.R, color.G, color.B);

    private static Point Polar(Point c, double r, double deg)
    {
        double rad = deg * Math.PI / 180.0;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }
}
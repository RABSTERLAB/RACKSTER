using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Tactical FUI frame: a panel with 45-degree chamfered corners, an optional neon glow,
/// and corner-bracket reticles. The child is inset so content never touches the cut corners.
/// Drop-in replacement for a rounded <see cref="Border"/> card.
/// </summary>
public sealed class ChamferedBorder : Decorator
{
    public static readonly DependencyProperty ChamferProperty = DependencyProperty.Register(
        nameof(Chamfer), typeof(double), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(12.0,
            FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FrameFillProperty = DependencyProperty.Register(
        nameof(FrameFill), typeof(Brush), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FrameStrokeProperty = DependencyProperty.Register(
        nameof(FrameStroke), typeof(Brush), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlowProperty = DependencyProperty.Register(
        nameof(Glow), typeof(bool), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlowColorProperty = DependencyProperty.Register(
        nameof(GlowColor), typeof(Brush), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReticlesProperty = DependencyProperty.Register(
        nameof(Reticles), typeof(bool), typeof(ChamferedBorder),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Chamfer
    {
        get => (double)GetValue(ChamferProperty);
        set => SetValue(ChamferProperty, value);
    }

    public Brush? FrameFill
    {
        get => (Brush?)GetValue(FrameFillProperty);
        set => SetValue(FrameFillProperty, value);
    }

    public Brush? FrameStroke
    {
        get => (Brush?)GetValue(FrameStrokeProperty);
        set => SetValue(FrameStrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public bool Glow
    {
        get => (bool)GetValue(GlowProperty);
        set => SetValue(GlowProperty, value);
    }

    public Brush? GlowColor
    {
        get => (Brush?)GetValue(GlowColorProperty);
        set => SetValue(GlowColorProperty, value);
    }

    public bool Reticles
    {
        get => (bool)GetValue(ReticlesProperty);
        set => SetValue(ReticlesProperty, value);
    }

    public ChamferedBorder()
    {
        SnapsToDevicePixels = true;
    }

    private Thickness Inset => new(Chamfer * 0.75);

    protected override Size MeasureOverride(Size constraint)
    {
        var inset = Inset;
        double ih = inset.Left + inset.Right;
        double iv = inset.Top + inset.Bottom;
        if (Child is not null)
        {
            Child.Measure(new Size(
                Math.Max(0, constraint.Width - ih),
                Math.Max(0, constraint.Height - iv)));
            return new Size(
                Math.Min(constraint.Width, Child.DesiredSize.Width + ih),
                Math.Min(constraint.Height, Child.DesiredSize.Height + iv));
        }
        return constraint;
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        var inset = Inset;
        Child?.Arrange(new Rect(
            inset.Left, inset.Top,
            Math.Max(0, arrangeBounds.Width - (inset.Left + inset.Right)),
            Math.Max(0, arrangeBounds.Height - (inset.Top + inset.Bottom))));
        return arrangeBounds;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2) return;
        double c = Math.Min(Chamfer, Math.Min(w, h) / 2.5);
        if (c <= 0) c = 0.001;

        var geo = ChamferGeometry(w, h, c);

        // Neon glow: a wide, soft stroke behind the crisp frame.
        if (Glow && GlowColor is not null)
        {
            dc.PushOpacity(0.28);
            var glowPen = new Pen(GlowColor, StrokeThickness + 4.0);
            dc.DrawGeometry(null, glowPen, geo);
            dc.Pop();
        }

        if (FrameFill is not null)
            dc.DrawGeometry(FrameFill, null, geo);

        if (FrameStroke is not null)
            dc.DrawGeometry(null, new Pen(FrameStroke, StrokeThickness), geo);

        // Corner-bracket reticles on the two "open" diagonal corners (top-right, bottom-left).
        if (Reticles && FrameStroke is not null)
            DrawReticles(dc, w, h, c, FrameStroke);
    }

    private static void DrawReticles(DrawingContext dc, double w, double h, double c, Brush stroke)
    {
        // Small diagonal ticks hugging the chamfer cuts, drawn in the frame stroke colour.
        var pen = new Pen(stroke, 1.4);
        pen.Freeze();
        dc.DrawLine(pen, new Point(w - c, 1), new Point(w - 1, c));
        dc.DrawLine(pen, new Point(1, h - c), new Point(c, h - 1));
    }

    private static StreamGeometry ChamferGeometry(double w, double h, double c)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c, 0), true, false);
            ctx.LineTo(new Point(w - c, 0), true, false);
            ctx.LineTo(new Point(w, c), true, false);
            ctx.LineTo(new Point(w, h - c), true, false);
            ctx.LineTo(new Point(w - c, h), true, false);
            ctx.LineTo(new Point(c, h), true, false);
            ctx.LineTo(new Point(0, h - c), true, false);
            ctx.LineTo(new Point(0, c), true, false);
        }
        g.Freeze();
        return g;
    }
}
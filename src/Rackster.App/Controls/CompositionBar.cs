using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

public sealed class CompositionBar : FrameworkElement
{
    public static readonly DependencyProperty UsedProperty = DependencyProperty.Register(
        nameof(Used), typeof(double), typeof(CompositionBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CachedProperty = DependencyProperty.Register(
        nameof(Cached), typeof(double), typeof(CompositionBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FreeProperty = DependencyProperty.Register(
        nameof(Free), typeof(double), typeof(CompositionBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UsedBrushProperty = DependencyProperty.Register(
        nameof(UsedBrush), typeof(Brush), typeof(CompositionBar),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(69, 214, 195)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CachedBrushProperty = DependencyProperty.Register(
        nameof(CachedBrush), typeof(Brush), typeof(CompositionBar),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(90, 169, 255)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FreeBrushProperty = DependencyProperty.Register(
        nameof(FreeBrush), typeof(Brush), typeof(CompositionBar),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(30, 44, 56)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Used { get => (double)GetValue(UsedProperty); set => SetValue(UsedProperty, value); }
    public double Cached { get => (double)GetValue(CachedProperty); set => SetValue(CachedProperty, value); }
    public double Free { get => (double)GetValue(FreeProperty); set => SetValue(FreeProperty, value); }
    public Brush UsedBrush { get => (Brush)GetValue(UsedBrushProperty); set => SetValue(UsedBrushProperty, value); }
    public Brush CachedBrush { get => (Brush)GetValue(CachedBrushProperty); set => SetValue(CachedBrushProperty, value); }
    public Brush FreeBrush { get => (Brush)GetValue(FreeBrushProperty); set => SetValue(FreeBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        // Clamp each component to a finite, non-negative value before normalising: a negative
        // or NaN input would otherwise corrupt the segment widths (e.g. cached vanishing entirely).
        double used = double.IsFinite(Used) ? Math.Max(0, Used) : 0;
        double cached = double.IsFinite(Cached) ? Math.Max(0, Cached) : 0;
        double free = double.IsFinite(Free) ? Math.Max(0, Free) : 0;
        double total = used + cached + free;
        if (total <= 0) total = 1;

        double usedW = Math.Clamp(used / total, 0, 1) * width;
        double cachedW = Math.Clamp(cached / total, 0, 1) * width;
        double freeW = Math.Max(0, width - usedW - cachedW);

        // 2px seams between segments so each part reads distinctly (the gaps show the free track beneath).
        const double seam = 2.0;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height), 6, 6));
        dc.DrawRectangle(FreeBrush, null, new Rect(0, 0, width, height));
        dc.DrawRectangle(UsedBrush, null, new Rect(0, 0, usedW, height));
        bool seamed = cachedW > seam + 1;
        if (seamed)
            dc.DrawRectangle(CachedBrush, null, new Rect(usedW + seam, 0, cachedW - seam, height));
        else if (cachedW > 0)
            dc.DrawRectangle(CachedBrush, null, new Rect(usedW, 0, cachedW, height));
        double freeStart = usedW + cachedW + (seamed ? seam : 0);
        if (freeW > 0 && freeStart < width)
            dc.DrawRectangle(FreeBrush, null, new Rect(freeStart, 0, Math.Min(freeW, width - freeStart), height));
        dc.Pop();
    }
}

using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>Per-core spectrum analyzer: one glowing gradient column per core with a
/// faint full-height track, a lit edge at the current value and a peak-hold cap that
/// ratchets on new highs and decays exponentially toward the live value (τ ≈ 7 s,
/// stepped by the ticks themselves). Values arrive pre-scaled (%, MHz);
/// MaxValue &lt;= 0 means "no scale set", and the fills then sit at zero.</summary>
public sealed class CoreEqualizer : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(CoreEqualizer),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender, OnValuesChanged));
    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(CoreEqualizer),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(CoreEqualizer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PeakBrushProperty = DependencyProperty.Register(
        nameof(PeakBrush), typeof(Brush), typeof(CoreEqualizer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(CoreEqualizer),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double MaxValue { get => (double)GetValue(MaxValueProperty); set => SetValue(MaxValueProperty, value); }
    public Brush? BarBrush { get => (Brush?)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    public Brush? PeakBrush { get => (Brush?)GetValue(PeakBrushProperty); set => SetValue(PeakBrushProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    public CoreEqualizer()
    {
        // The global PEAK HOLD toggle re-renders every equalizer live. Subscribe
        // on attach / unsubscribe on detach: the static event would otherwise
        // root every instance for the process lifetime.
        Loaded += OnVisualOptionsAttached;
        Unloaded += OnVisualOptionsDetached;
    }

    private void OnVisualOptionsAttached(object sender, RoutedEventArgs e)
    {
        // -= then += keeps the subscription idempotent: WPF does not guarantee
        // strict Loaded/Unloaded alternation, so a bare += could stack duplicate
        // handlers that then run N times per change. (audit 2026-12-16)
        Services.VisualOptions.Changed -= OnVisualOptionsChanged;
        Services.VisualOptions.Changed += OnVisualOptionsChanged;
    }

    private void OnVisualOptionsDetached(object sender, RoutedEventArgs e)
        => Services.VisualOptions.Changed -= OnVisualOptionsChanged;

    private void OnVisualOptionsChanged() => InvalidateVisual();

    // Held peaks — length always equals Values.Length after UpdatePeaks runs.
    private double[] _peaks = Array.Empty<double>();
    private long _lastPeakTime = Stopwatch.GetTimestamp();

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((CoreEqualizer)d).UpdatePeaks(e.NewValue as double[]);
    }

    /// <summary>Peak-hold bookkeeping: a length change resets the memory; otherwise
    /// every slot decays exponentially toward the live value (τ ≈ 7 s) and ratchets
    /// on a new high. Idempotent — OnRender also calls it, so a view-model that
    /// mutates the array in place (which never fires the DP callback) still refreshes
    /// the caps on the next tick; the elapsed-time decay makes the second call a
    /// ~no-op.</summary>
    private void UpdatePeaks(double[]? values)
    {
        int n = values?.Length ?? 0;
        if (_peaks.Length != n) _peaks = new double[n];
        if (values is null) return;

        long now = Stopwatch.GetTimestamp();
        double decay = Math.Exp(-Stopwatch.GetElapsedTime(_lastPeakTime, now).TotalSeconds / 7.0);
        _lastPeakTime = now;

        for (int i = 0; i < n; i++)
        {
            double v = values[i];
            if (!double.IsFinite(v) || v < 0) v = 0;
            double p = _peaks[i];
            if (p > v) p = v + (p - v) * decay;   // decay toward the live value
            if (v > p) p = v;                     // ratchet a new high
            _peaks[i] = p;
        }
    }

    // Neutral grays for failed DynamicResource lookups — the equalizer stays
    // legible before theme resources resolve, without inventing theme colors.
    private static readonly Brush FallbackBar = Frozen(Color.FromRgb(148, 163, 184));
    private static readonly Brush FallbackPeak = Frozen(Color.FromRgb(226, 232, 240));
    private static readonly Brush FallbackTrack = Frozen(Color.FromArgb(38, 148, 163, 184));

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
        if (width <= 0 || height <= 0) return;

        var values = Values;
        int n = values?.Length ?? 0;
        if (n == 0) return;

        // Self-heal the peak memory if the array was swapped or mutated
        // without the DP callback (see UpdatePeaks).
        UpdatePeaks(values);

        var barBrush = BarBrush ?? FallbackBar;
        var peakBrush = PeakBrush ?? FallbackPeak;
        var trackBrush = TrackBrush ?? FallbackTrack;

        // Spectrum finish derived from the bar colour (theme brushes are always
        // solid fills): a soft halo behind each column, a top-bright gradient and
        // a crisp lit edge at the current value. Non-solid brushes fall back to
        // flat paint — the control never invents theme colours of its own.
        Brush fillBrush = barBrush;
        Brush? haloBrush = null;
        Brush? edgeBrush = null;
        if (barBrush is SolidColorBrush solid)
        {
            Color c = solid.Color;
            var grad = new LinearGradientBrush(
                Color.FromArgb(c.A, c.R, c.G, c.B),
                Color.FromArgb((byte)(c.A * 0.30), c.R, c.G, c.B),
                new Point(0.5, 0), new Point(0.5, 1));
            grad.Freeze();
            fillBrush = grad;
            haloBrush = Frozen(Color.FromArgb(38, c.R, c.G, c.B));
            edgeBrush = Frozen(Color.FromArgb(255,
                (byte)Math.Min(255, c.R + 70), (byte)Math.Min(255, c.G + 70), (byte)Math.Min(255, c.B + 70)));
        }

        double max = MaxValue;
        double slot = width / n;
        double barW = Math.Max(1.0, slot * 0.55);  // ~45% gaps: sleek spectrum at any core count
        double capT = Math.Min(2.0, height);
        double edgeT = Math.Min(2.0, height);

        for (int i = 0; i < n; i++)
        {
            double x = i * slot + (slot - barW) / 2;

            // Faint full-height column so idle cores still read as slots.
            dc.DrawRectangle(trackBrush, null, new Rect(x, 0, barW, height));

            double v = values![i];
            if (!double.IsFinite(v) || v < 0) v = 0;
            double frac = max > 0 ? Math.Clamp(v / max, 0, 1) : 0;   // Max<=0 → fills 0
            double barH = frac * height;
            if (barH > 0.5)
            {
                double top = height - barH;
                if (haloBrush is not null)
                    dc.DrawRectangle(haloBrush, null, new Rect(x - 2, Math.Max(0, top - 1), barW + 4, barH + 1));
                dc.DrawRectangle(fillBrush, null, new Rect(x, top, barW, barH));
                if (edgeBrush is not null)
                    dc.DrawRectangle(edgeBrush, null, new Rect(x, top, barW, edgeT));
            }

            // Held-peak cap (~2px), clamped inside the control box; hidden by the
            // global PEAK HOLD toggle.
            if (Services.VisualOptions.PeakHold)
            {
                double peak = _peaks[i];
                double peakFrac = max > 0 && double.IsFinite(peak) ? Math.Clamp(peak / max, 0, 1) : 0;
                double capY = Math.Clamp(height * (1.0 - peakFrac) - capT / 2.0, 0, height - capT);
                dc.DrawRectangle(peakBrush, null, new Rect(x, capY, barW, capT));
            }
        }
    }
}
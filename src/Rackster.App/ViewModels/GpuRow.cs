namespace Rackster.App.ViewModels;

/// <summary>One row in the Overview GPU card. Rebuilt each sensor poll (at most MaxGpus
/// items), so a plain POCO suffices — the ItemsControl re-renders when the collection resets.
/// All text is pre-formatted; a metric the vendor/driver doesn't expose arrives as an honest
/// em-dash from the ViewModel, never a fabricated number.</summary>
public sealed class GpuRow
{
    public required string Name { get; init; }
    public required string CoreClockText { get; init; }
    public required string MemClockText { get; init; }
    public required string VramText { get; init; }
    public required string VramPercentText { get; init; }
    /// <summary>VRAM used as a percent (0–100). A scalar so the DonutChart gauge mode
    /// binds safely inside the DataTemplate — an array-typed DP (Values) does not (MC4102).</summary>
    public double VramPercent { get; init; }
    /// <summary>Rolling VRAM-usage history (0–100, newest last) for the live-waveform
    /// variant. Bound inside GpuWaveTile's own markup — the tile keeps the array-typed
    /// binding out of the DataTemplate section, which is what trips MC4102.</summary>
    public double[] History { get; init; } = System.Array.Empty<double>();
}
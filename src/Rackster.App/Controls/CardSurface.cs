using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rackster.App.Controls;

/// <summary>
/// Per-card scaling surface with hybrid resize behavior. Pins its child at the
/// genuine arranged size, then: card grown past the pin -> uniform-scale the
/// content up so it fills and grows; card shrunk or aspect-changed -> re-pin and
/// let the content reflow edge-to-edge (uniform down-scaling is what produced
/// the thin-strip letterbox on wide cards). Nothing is ever cropped.
///
/// The pin is ARRANGE-DRIVEN on purpose: reading ActualWidth/ActualHeight from
/// a deferred dispatcher callback can capture stale or transient sizes (page
/// re-hosts, window-resize storms), and a too-small pin collapses the
/// star-sized content rows - the vanished fan/heatmap regression. The arrange
/// pass always carries the surface's real current bounds, so the page merely
/// requests a re-pin (RequestRePin) after arrangement changes and the next
/// arrange consumes it. Timing-safe by design.
///
/// A plain Viewbox with hardcoded design sizes cannot work here: card widths
/// are fluid fractions of the canvas (the stored layout) and the frame chrome
/// insets its child (chamfered borders / padding), so the design size must be
/// measured, never guessed. Until pinned, the surface lays its child out 1:1
/// (natural) - no scaling flash before the first pin lands.
/// </summary>
public sealed class CardSurface : Viewbox
{
    private bool _rePin;

    public CardSurface()
    {
        // Uniform, never Fill: letterbox instead of distorting text or shapes.
        Stretch = Stretch.Uniform;
    }

    /// <summary>
    /// Requests a re-pin at the next arrange pass, at the surface's genuine
    /// bounds. The page calls this after every layout application (startup,
    /// window resize, preset, reset); user resizes then scale against the pin.
    /// </summary>
    public void RequestRePin() => _rePin = true;

    private static bool IsPinned(FrameworkElement? fe) => fe is not null && !double.IsNaN(fe.Width);

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is FrameworkElement fe && !IsPinned(fe))
        {
            // Natural pass-through until the page pins: fill the available area,
            // lay the child out 1:1 (identical to having no Viewbox at all).
            Child.Measure(constraint);
            return constraint;
        }
        return base.MeasureOverride(constraint);
    }

    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        if (Child is FrameworkElement fe)
        {
            bool finite = double.IsFinite(arrangeBounds.Width) && double.IsFinite(arrangeBounds.Height)
                          && arrangeBounds.Width > 8 && arrangeBounds.Height > 8;
            if (finite && (_rePin || !IsPinned(fe)))
            {
                // (Re-)pin at the genuine arranged size, then lay out 1:1 this pass.
                _rePin = false;
                fe.Width = arrangeBounds.Width;
                fe.Height = arrangeBounds.Height;
                Child.Arrange(new Rect(arrangeBounds));
                return arrangeBounds;
            }
            if (!finite)
            {
                Child.Arrange(new Rect(arrangeBounds));
                return arrangeBounds;
            }
            // Pinned and settled - pick the regime by resize direction:
            //  * Grown past the pin in BOTH dimensions: uniform-scale the pinned
            //    content up so it fills and grows with the bigger card.
            //  * Shrunk or aspect-changed: re-pin at the new bounds and REFLOW
            //    edge-to-edge. Uniformly scaling a wide card down is what produced
            //    the thin-strip look; reflow never letterboxes.
            double pinW = fe.Width;
            double pinH = fe.Height;
            if (pinW > 8 && pinH > 8
                && arrangeBounds.Width > pinW * 1.001
                && arrangeBounds.Height > pinH * 1.001)
            {
                return base.ArrangeOverride(arrangeBounds);
            }
            fe.Width = arrangeBounds.Width;
            fe.Height = arrangeBounds.Height;
            Child.Arrange(new Rect(arrangeBounds));
            return arrangeBounds;
        }
        return base.ArrangeOverride(arrangeBounds);
    }
}
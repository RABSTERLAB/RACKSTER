using System;
using System.Windows;
using System.Windows.Controls;

namespace Rackster.App.Controls
{
    /// <summary>
    /// A Viewbox that matches its child's aspect ratio to the available slot so the
    /// uniform scaling fills the slot edge-to-edge — no letterbox pillars on wide or
    /// oddly-shaped screens. The child is held at a fixed design height (940) and its
    /// width follows the slot's aspect; content then reflows through its star-sized
    /// tracks instead of being pillarboxed. Sizing happens in the measure pass from
    /// availableSize, so it is always current — no stale-ActualWidth timing issues.
    /// </summary>
    public class AdaptiveViewbox : Viewbox
    {
        public const double DesignHeight = 940;

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = availableSize.Width;
            double h = availableSize.Height;
            if (Child is FrameworkElement fe && double.IsFinite(w) && double.IsFinite(h) && w > 1 && h > 1)
            {
                fe.Height = DesignHeight;
                fe.Width = Math.Round(DesignHeight * w / h);
            }
            return base.MeasureOverride(availableSize);
        }
    }
}
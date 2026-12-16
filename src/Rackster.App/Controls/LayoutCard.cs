using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Rackster.App.Controls
{
    /// <summary>
    /// A dashboard card the user can rearrange freely: grab the bottom-left ✥ grip to
    /// MOVE it, the bottom-right grip to RESIZE it - the card surface itself is inert
    /// (the user, 2026-12-10: drag-anywhere made moving feel accidental - a gesture should
    /// only arm from a dedicated corner, never from the pointer roaming the UI).
    /// Positioned and sized in the parent <see cref="Canvas"/>'s coordinate space
    /// (design space), so arrangements scale correctly inside the zoom-to-fit
    /// AdaptiveViewbox on any screen. Raises <see cref="LayoutChanged"/> after each
    /// move/resize settles so the page can persist the arrangement. A grip always wins
    /// over everything else in its corner (Preview + Handled). Dragging brings the
    /// card to the front, snaps to a light grid, and clamps the card inside the
    /// canvas bounds.
    /// </summary>
    public sealed class LayoutCard : ContentControl
    {
        /// <summary>Stable key used to persist this card's rect. Must be unique on the page.</summary>
        public static readonly DependencyProperty CardIdProperty =
            DependencyProperty.Register(nameof(CardId), typeof(string), typeof(LayoutCard),
                new PropertyMetadata(string.Empty));

        /// <summary>Grid snap step in design units for dragging. 0 disables snapping.</summary>
        public static readonly DependencyProperty SnapSizeProperty =
            DependencyProperty.Register(nameof(SnapSize), typeof(double), typeof(LayoutCard),
                new PropertyMetadata(8.0));

        public static readonly DependencyProperty MinCardWidthProperty =
            DependencyProperty.Register(nameof(MinCardWidth), typeof(double), typeof(LayoutCard),
                new PropertyMetadata(140.0));

        public static readonly DependencyProperty MinCardHeightProperty =
            DependencyProperty.Register(nameof(MinCardHeight), typeof(double), typeof(LayoutCard),
                new PropertyMetadata(48.0));

        /// <summary>When false, dragging and resizing are disabled (read-only display).</summary>
        public static readonly DependencyProperty CanRearrangeProperty =
            DependencyProperty.Register(nameof(CanRearrange), typeof(bool), typeof(LayoutCard),
                new PropertyMetadata(true));

        public string CardId
        {
            get => (string)GetValue(CardIdProperty);
            set => SetValue(CardIdProperty, value);
        }

        public double SnapSize
        {
            get => (double)GetValue(SnapSizeProperty);
            set => SetValue(SnapSizeProperty, value);
        }

        public double MinCardWidth
        {
            get => (double)GetValue(MinCardWidthProperty);
            set => SetValue(MinCardWidthProperty, value);
        }

        public double MinCardHeight
        {
            get => (double)GetValue(MinCardHeightProperty);
            set => SetValue(MinCardHeightProperty, value);
        }

        public bool CanRearrange
        {
            get => (bool)GetValue(CanRearrangeProperty);
            set => SetValue(CanRearrangeProperty, value);
        }

        /// <summary>Raised after a drag or resize settles. Payload is this card.</summary>
        public event EventHandler LayoutChanged;

        // Drag / resize session state.
        private bool _dragging;
        private bool _resizing;
        private Point _startMouse;      // design-space mouse at gesture start
        private double _startLeft;      // Canvas.Left at gesture start
        private double _startTop;       // Canvas.Top at gesture start
        private double _startWidth;     // Width at resize start
        private double _startHeight;    // Height at resize start
        private static int _zTop = 100; // shared counter: drag/resize brings the touched card to the front (static so two cards never tie)
        private FrameworkElement? _grip;
        private FrameworkElement? _moveGrip;

        public LayoutCard()
        {
            Focusable = false;
            // The alert ring follows the global ALERT GLOW toggle as well as the
            // per-card level. Subscribe on attach / unsubscribe on detach - a
            // static event roots every instance, and cards are re-hosted when
            // the page is switched away and back.
            Loaded += OnVisualOptionsAttached;
            Unloaded += OnVisualOptionsDetached;
        }

        private void OnVisualOptionsAttached(object sender, RoutedEventArgs e)
        {
            Services.VisualOptions.Changed += UpdateAlertRing;
            UpdateAlertRing();   // restore ring state after a re-attach
        }

        private void OnVisualOptionsDetached(object sender, RoutedEventArgs e)
            => Services.VisualOptions.Changed -= UpdateAlertRing;

        /// <summary>Adaptive alert glow level: 0 = calm, 1 = amber (&gt;75% load /
        /// &gt;70°C), 2 = red (&gt;88% / &gt;85°C). The template's PART_AlertRing tints
        /// while this is above 0 and the global ALERT GLOW toggle is on.</summary>
        public static readonly DependencyProperty AlertLevelProperty =
            DependencyProperty.Register(nameof(AlertLevel), typeof(int), typeof(LayoutCard),
                new PropertyMetadata(0, OnAlertLevelChanged));

        public int AlertLevel
        {
            get => (int)GetValue(AlertLevelProperty);
            set => SetValue(AlertLevelProperty, value);
        }

        private static readonly Color AlertAmber = Color.FromRgb(0xFF, 0xB0, 0x20);
        private static readonly Color AlertRed = Color.FromRgb(0xFF, 0x45, 0x3A);
        private Border? _alertRing;

        private static void OnAlertLevelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
            => ((LayoutCard)d).UpdateAlertRing();

        private void UpdateAlertRing()
        {
            if (_alertRing is null) return;
            bool on = AlertLevel > 0 && Services.VisualOptions.AlertGlow;
            Color c = AlertLevel >= 2 ? AlertRed : AlertLevel == 1 ? AlertAmber : Colors.Transparent;
            _alertRing.BorderBrush = new SolidColorBrush(c);   // local instance per card
            // Fade over 220 ms so a threshold crossing reads as a tint rising, not a flash.
            _alertRing.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(on ? 1.0 : 0.0, new Duration(TimeSpan.FromMilliseconds(220))));
        }

        /// <summary>Expose the card to UIA/assistive tech. A bare custom ContentControl
        /// creates no automation peer and stays out of the UIA tree; without this the
        /// card cannot be located by automation (or screen readers).</summary>
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
            => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (_grip != null)
                _grip.PreviewMouseLeftButtonDown -= Grip_MouseDown;
            _grip = GetTemplateChild("PART_Grip") as FrameworkElement;
            if (_grip != null)
                _grip.PreviewMouseLeftButtonDown += Grip_MouseDown;
            if (_moveGrip != null)
                _moveGrip.PreviewMouseLeftButtonDown -= Move_MouseDown;
            _moveGrip = GetTemplateChild("PART_MoveGrip") as FrameworkElement;
            if (_moveGrip != null)
                _moveGrip.PreviewMouseLeftButtonDown += Move_MouseDown;
            _alertRing = GetTemplateChild("PART_AlertRing") as Border;
            UpdateAlertRing();
        }

        // NOTE (the user, 2026-12-10): surface presses no longer start a drag. Moving a
        // card is exclusively the bottom-left ✥ grip's job (Move_MouseDown), so the
        // pointer can roam the whole UI without arming gestures accidentally. The
        // old drag-anywhere override (plus its IsWithinButton yield) lived here.

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            // End the gesture the moment capture is lost (alt-tab, window
            // deactivation, another element stealing it). OnMouseMove already
            // self-heals on the next move - this ends it without waiting for
            // one (audit 2026-12-16 hardening).
            if (_dragging || _resizing)
            {
                _dragging = false;
                _resizing = false;
                RaiseLayoutChanged();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging && !_resizing) return;
            // Capture can be lost mid-gesture (alt-tab, window deactivation,
            // another element stealing it): end the gesture cleanly instead of
            // leaving the card stuck in drag/resize mode forever.
            if (!IsMouseCaptured)
            {
                _dragging = false;
                _resizing = false;
                RaiseLayoutChanged();
                return;
            }
            if (Parent is not Canvas canvas) return;

            Point now = e.GetPosition(canvas);
            if (_dragging)
            {
                double left = Snap(_startLeft + now.X - _startMouse.X);
                double top = Snap(_startTop + now.Y - _startMouse.Y);
                Canvas.SetLeft(this, Clamp(left, 0, Math.Max(0, canvas.ActualWidth - ActualWidth)));
                Canvas.SetTop(this, Clamp(top, 0, Math.Max(0, canvas.ActualHeight - ActualHeight)));
                e.Handled = true;
            }
            else
            {
                double left = double.IsNaN(Canvas.GetLeft(this)) ? 0 : Canvas.GetLeft(this);
                double top = double.IsNaN(Canvas.GetTop(this)) ? 0 : Canvas.GetTop(this);
                double w = Math.Max(MinCardWidth, Snap(_startWidth + now.X - _startMouse.X));
                double h = Math.Max(MinCardHeight, Snap(_startHeight + now.Y - _startMouse.Y));
                // Never grow past the canvas edge from the card's current position.
                w = Math.Min(w, Math.Max(MinCardWidth, canvas.ActualWidth - left));
                h = Math.Min(h, Math.Max(MinCardHeight, canvas.ActualHeight - top));
                Width = w;
                Height = h;
                e.Handled = true;
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_dragging && !_resizing) return;
            _dragging = false;
            _resizing = false;
            ReleaseMouseCapture();
            RaiseLayoutChanged();
            e.Handled = true;
        }

        private void Grip_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!CanRearrange || Parent is not Canvas canvas) return;
            _resizing = true;
            _startMouse = e.GetPosition(canvas);
            _startWidth = ActualWidth;
            _startHeight = ActualHeight;
            Canvas.SetZIndex(this, ++_zTop);
            CaptureMouse();
            e.Handled = true;   // keep any other handler in the corner from also firing
        }

        /// <summary>Bottom-left ✥ grip: the ONLY surface that starts a card move
        /// (the user, 2026-12-10 - drag-anywhere was reported as "always activated").
        /// Same session mechanics as the resize grip: capture, snap, clamp, persist.</summary>
        private void Move_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!CanRearrange || Parent is not Canvas canvas) return;
            _dragging = true;
            _startMouse = e.GetPosition(canvas);
            _startLeft = double.IsNaN(Canvas.GetLeft(this)) ? 0 : Canvas.GetLeft(this);
            _startTop = double.IsNaN(Canvas.GetTop(this)) ? 0 : Canvas.GetTop(this);
            Canvas.SetZIndex(this, ++_zTop);
            CaptureMouse();
            e.Handled = true;
        }

        private double Snap(double v)
        {
            double s = SnapSize;
            return s > 0 ? Math.Round(v / s) * s : v;
        }

        private static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);

        private void RaiseLayoutChanged() => LayoutChanged?.Invoke(this, EventArgs.Empty);
    }
}
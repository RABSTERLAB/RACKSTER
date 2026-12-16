using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace Rackster.App.Controls
{
    /// <summary>
    /// Borderless chrome window hosting a torn-off card. The card content is
    /// reparented in with its DataContext carried over explicitly, so bindings
    /// survive and app-level theme resources resolve through the window's
    /// logical tree. Title bar: drag anywhere (WindowChrome), maximize fills
    /// the monitor the window currently sits on (drag it to any screen first),
    /// close hands the card back to the Overview canvas. Same chrome language
    /// as the main shell (▢ / ✕ glyphs, hairline separators).
    /// </summary>
    public sealed class DetachedCardWindow : Window
    {
        private readonly Action _onClose;
        private Button? _maxButton;

        public DetachedCardWindow(string title, FrameworkElement content,
                                  double cardW, double cardH, Action onClose)
        {
            _onClose = onClose;

            Title = title;
            ShowInTaskbar = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SetResourceReference(BackgroundProperty, "WindowBackgroundBrush");
            SetResourceReference(BorderBrushProperty, "BorderSoftBrush");
            BorderThickness = new Thickness(1);

            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 34,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });

            // Open at the card's aspect so the content is neither letterboxed
            // nor distorted; the user resizes or maximizes from there.
            double w = Math.Clamp(cardW * 1.15, 520, 1000);
            double h = cardW > 1 ? Math.Clamp(w * cardH / cardW, 300, 780) : 560;
            Width = w;
            Height = h;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            root.RowDefinitions.Add(new RowDefinition());

            // --- Title bar --------------------------------------------------
            var bar = new Grid();
            bar.SetResourceReference(BackgroundProperty, "PanelAltBrush");
            var barFrame = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
            barFrame.SetResourceReference(Border.BorderBrushProperty, "BorderSoftBrush");
            barFrame.Child = bar;
            Grid.SetRow(barFrame, 0);
            root.Children.Add(barFrame);

            var titleText = new TextBlock
            {
                Text = title.ToUpperInvariant(),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            titleText.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            bar.Children.Add(titleText);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _maxButton = new Button
            {
                Content = "▢",
                Width = 30,
                Height = 24,
                ToolTip = "Maximize to fill this screen"
            };
            _maxButton.Style = (Style)FindResource("WindowControlButton");
            WindowChrome.SetIsHitTestVisibleInChrome(_maxButton, true);
            _maxButton.Click += (_, _) =>
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;

            var returnButton = new Button
            {
                Content = "⟲",
                Width = 30,
                Height = 24,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = "Return the card to the Overview canvas"
            };
            returnButton.Style = (Style)FindResource("WindowControlButton");
            WindowChrome.SetIsHitTestVisibleInChrome(returnButton, true);
            returnButton.Click += (_, _) => { _onClose(); Close(); };

            var closeButton = new Button
            {
                Content = "✕",
                Width = 30,
                Height = 24,
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = "Close - the card goes back to the Overview canvas"
            };
            closeButton.Style = (Style)FindResource("CloseButton");
            WindowChrome.SetIsHitTestVisibleInChrome(closeButton, true);
            closeButton.Click += (_, _) => { _onClose(); Close(); };

            buttons.Children.Add(returnButton);
            buttons.Children.Add(_maxButton);
            buttons.Children.Add(closeButton);
            bar.Children.Add(buttons);

            // Keep the tooltip honest when the window is snapped or double-clicked.
            StateChanged += (_, _) =>
            {
                if (_maxButton is not null)
                    _maxButton.ToolTip = WindowState == WindowState.Maximized
                        ? "Restore window size"
                        : "Maximize to fill this screen";
            };

            // --- Content host ------------------------------------------------
            var host = new Grid();
            Grid.SetRow(host, 1);
            // NO Viewbox here: card content uses percentage/star layouts that
            // degenerate under a Viewbox's infinite measure (the black-window
            // bug). The host Grid gives finite constraints, so the content
            // stretches and renders correctly at any window size.
            host.Children.Add(content);
            root.Children.Add(host);

            Content = root;
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Rackster.App.Controls;

/// <summary>
/// Second-launch notice: when the single-instance mutex says another copy owns
/// the app, that duplicate shows this toast instead of exiting silently (the
/// "it didn't launch" confusion). Auto-dismisses after 3.5 s; being the first
/// window shown, it also drives the duplicate's shutdown via the default
/// OnMainWindowClose mode. Fixed dark/red styling on purpose: the duplicate
/// exits before ThemeService runs, so no themed resources exist yet.
/// </summary>
public sealed class AlreadyRunningToastWindow : Window
{
    public AlreadyRunningToastWindow(bool signalled)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 372;
        Height = 96;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var accent = Brush("#FF3B30");
        var card = Brush("#12161D");
        var fg = Brush("#E8EEF4");
        var mut = Brush("#8B98A5");
        var mono = new FontFamily("Consolas");

        Border root = new()
        {
            Background = card,
            BorderBrush = accent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
        };
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Border strip = new() { Background = accent };
        StackPanel text = new() { Margin = new Thickness(14, 12, 14, 12) };
        text.Children.Add(new TextBlock
        {
            Text = "ALREADY RUNNING",
            Foreground = fg,
            FontFamily = mono,
            FontWeight = FontWeights.Bold,
            FontSize = 12,
        });
        text.Children.Add(new TextBlock
        {
            Text = signalled
                ? "The running copy was asked to come to the front.\nA second copy was not started."
                : "A second copy was not started - the running window is on\none of your monitors (check the taskbar).",
            Foreground = mut,
            FontFamily = mono,
            FontSize = 10,
            Margin = new Thickness(0, 5, 0, 0),
        });

        g.Children.Add(strip);
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        root.Child = g;
        Content = root;

        MouseLeftButtonUp += (_, _) => Close();
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;   // bottom-right, like alert toasts
            Left = wa.Right - Width - 18;
            Top = wa.Bottom - Height - 18;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
            timer.Tick += (_, _) => { timer.Stop(); Close(); };
            timer.Start();
        };
    }

    private static SolidColorBrush Brush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));
}
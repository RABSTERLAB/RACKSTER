using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Rackster.App.Controls;

/// <summary>
/// Borderless topmost alert toast, stacked bottom-right: severity strip + title
/// + detail over a themed surface with a drop shadow. Shown by AlertService
/// when a critical threshold is crossed (and by the settings TEST button).
/// Clicking a toast activates the main window; toasts auto-dismiss after 8 s.
/// Theme-aware via DynamicResource-style lookups; no taskbar presence.
/// </summary>
public sealed class AlertToastWindow : Window
{
    private static readonly List<AlertToastWindow> _live = new();

    private const double ToastWidth = 340;
    private const double ToastHeight = 92;
    private const int LifetimeMs = 8000;
    // Cap on simultaneous toasts: beyond this the stack would grow past the work
    // area (audit 2026-12-16).
    private const int MaxLiveToasts = 4;

    private AlertToastWindow(string title, string detail, bool critical)
    {
        Width = ToastWidth;
        Height = ToastHeight;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Opacity = 0;
        Cursor = Cursors.Hand;
        if (Application.Current?.MainWindow is { } main && main.IsLoaded) Owner = main;

        Brush strip = FindBrush(critical ? "DangerBrush" : "AccentBrush");
        Brush edge = critical ? strip : FindBrush("BorderSoftBrush");

        var grid = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bar = new Border
        {
            Width = 4,
            CornerRadius = new CornerRadius(2),
            Background = strip,
            Margin = new Thickness(0, 2, 10, 2)
        };
        Grid.SetColumn(bar, 0);
        grid.Children.Add(bar);

        var stack = new StackPanel();
        Grid.SetColumn(stack, 1);
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = FindBrush("TextBrush"),
            FontFamily = FindFont("MonoFont")
        });
        stack.Children.Add(new TextBlock
        {
            Text = detail,
            FontSize = 10,
            Foreground = FindBrush("MutedBrush"),
            FontFamily = FindFont("UiFont"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 46,
            Margin = new Thickness(0, 3, 0, 0)
        });
        grid.Children.Add(stack);

        Content = new Border
        {
            Background = FindBrush("PanelAltBrush"),
            BorderBrush = edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = grid,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.55, Color = Colors.Black }
        };

        MouseLeftButtonDown += (_, _) => OnClick();
    }

    public static void Show(string title, string detail, bool critical)
    {
        var toast = new AlertToastWindow(title, detail, critical);
        // Cap the live stack: with many simultaneous alerts (multi-GPU metric
        // storms) the stack would grow past the work area and the upper toasts
        // would sit invisibly above it. Drop the oldest beyond the cap.
        // (audit 2026-12-16)
        while (_live.Count >= MaxLiveToasts)
        {
            var oldest = _live[0];
            _live.Remove(oldest);
            try { oldest.Close(); } catch { /* already gone */ }
        }
        _live.Add(toast);
        Restack();
        toast.Show();
        toast.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.HoldEnd });

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LifetimeMs) };
        timer.Tick += (_, _) => { timer.Stop(); toast.Dismiss(); };
        timer.Start();
    }

    private static void Restack()
    {
        var wa = SystemParameters.WorkArea;
        for (int i = 0; i < _live.Count; i++)
        {
            _live[i].Left = wa.Right - ToastWidth - 24;
            // Clamp Top so a toast can never land above the work area.
            // (audit 2026-12-16)
            _live[i].Top = Math.Max(wa.Top, wa.Bottom - ToastHeight - 24 - i * (ToastHeight + 10));
        }
    }

    private void Dismiss()
    {
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(260));
        fade.Completed += (_, _) =>
        {
            _live.Remove(this);
            try { Close(); } catch { /* already gone */ }
            Restack();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void OnClick()
    {
        try
        {
            if (Application.Current?.MainWindow is { } w)
            {
                if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                w.Activate();
            }
        }
        catch { /* surfacing is best-effort */ }
        Dismiss();
    }

    private static Brush FindBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    private static FontFamily FindFont(string key) =>
        Application.Current?.TryFindResource(key) as FontFamily ?? new FontFamily("Segoe UI");
}
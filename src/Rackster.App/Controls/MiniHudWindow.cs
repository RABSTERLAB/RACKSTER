using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Rackster.App.Models;

namespace Rackster.App.Controls;

/// <summary>
/// Compact always-on-top vitals strip for render monitoring: CPU / GPU / RAM /
/// NET blocks (big mono values + sub-readouts) over a themed surface. Borderless,
/// draggable anywhere (header strip), ✕ hides it; the Ctrl+Alt+H hotkey and the
/// settings button drive it through Services/MiniHud. Fed by the telemetry
/// dispatch - it never polls on its own.
/// </summary>
public sealed class MiniHudWindow : Window
{
    private readonly TextBlock _cpuValue = null!;
    private readonly TextBlock _cpuSub = null!;
    private readonly TextBlock _gpuValue = null!;
    private readonly TextBlock _gpuSub = null!;
    private readonly TextBlock _ramValue = null!;
    private readonly TextBlock _ramSub = null!;
    private readonly TextBlock _netValue = null!;
    private readonly TextBlock _netSub = null!;

    public MiniHudWindow()
    {
        Width = 344;
        Height = 96;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;

        Brush panel = FindBrush("PanelAltBrush");
        Brush edge = FindBrush("HudBorderBrush");
        Brush text = FindBrush("TextBrush");
        Brush muted = FindBrush("MutedBrush");
        Brush accent = FindBrush("AccentBrush");
        FontFamily mono = FindFont("MonoFont");

        var root = new Border
        {
            Background = panel,
            BorderBrush = edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.5, Color = Colors.Black }
        };

        var outer = new Grid();
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // --- Header strip: drag handle + hide button -------------------------
        var strip = new Grid { Margin = new Thickness(10, 6, 6, 0) };
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var kicker = new TextBlock
        {
            Text = "MINI HUD",
            FontSize = 8,
            FontWeight = FontWeights.SemiBold,
            FontFamily = mono,
            Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(kicker, 0);
        strip.Children.Add(kicker);
        var hide = new Button
        {
            Content = "✕",
            FontSize = 10,
            Width = 22,
            Height = 18,
            ToolTip = "Hide the mini HUD (Ctrl+Alt+H shows it again)"
        };
        Grid.SetColumn(hide, 1);
        strip.Children.Add(hide);
        hide.Click += (_, _) => Services.MiniHud.Hide();
        strip.MouseLeftButtonDown += (_, e) =>
        {
            if (!IsWithinButton(e.OriginalSource as DependencyObject)) DragMove();
        };
        Cursor = Cursors.SizeAll;
        Grid.SetRow(strip, 0);
        outer.Children.Add(strip);

        // --- Vitals blocks ----------------------------------------------------
        var blocks = new Grid { Margin = new Thickness(10, 4, 10, 8) };
        for (int i = 0; i < 7; i++)
            blocks.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = i % 2 == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
            });

        (_cpuValue, _cpuSub) = AddBlock(blocks, 0, "CPU", text, muted, mono, accent);
        AddDivider(blocks, 1, edge);
        (_gpuValue, _gpuSub) = AddBlock(blocks, 2, "GPU", text, muted, mono, accent);
        AddDivider(blocks, 3, edge);
        (_ramValue, _ramSub) = AddBlock(blocks, 4, "RAM", text, muted, mono, accent);
        AddDivider(blocks, 5, edge);
        (_netValue, _netSub) = AddBlock(blocks, 6, "NET", text, muted, mono, accent);

        Grid.SetRow(blocks, 1);
        outer.Children.Add(blocks);
        root.Child = outer;
        Content = root;
    }

    private static (TextBlock value, TextBlock sub) AddBlock(Grid grid, int column, string label,
        Brush text, Brush muted, FontFamily mono, Brush accent)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 7.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = mono,
            Foreground = muted
        });
        var value = new TextBlock
        {
            Text = "—",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            FontFamily = mono,
            Foreground = text,
            Margin = new Thickness(0, 1, 0, 0)
        };
        stack.Children.Add(value);
        var sub = new TextBlock
        {
            Text = "",
            FontSize = 8.5,
            FontFamily = mono,
            Foreground = muted,
            Margin = new Thickness(0, 1, 0, 0)
        };
        stack.Children.Add(sub);
        Grid.SetColumn(stack, column);
        grid.Children.Add(stack);
        return (value, sub);
    }

    private static void AddDivider(Grid grid, int column, Brush edge)
    {
        var div = new Border { Width = 1, Background = edge, Margin = new Thickness(6, 2, 6, 2) };
        Grid.SetColumn(div, column);
        grid.Children.Add(div);
    }

    /// <summary>Push one telemetry frame into the blocks. Called from the
    /// telemetry dispatch while the HUD is visible.</summary>
    public void SetValues(SystemSnapshot s, HardwareSnapshot? hw)
    {
        // CPU
        _cpuValue.Text = $"{s.Cpu.OverallPercent:0.0}%";
        _cpuSub.Text = hw?.CpuTemperature is double t
            ? $"{t:0}°C"
            : hw?.CpuPackagePower is double p ? $"{p:0} W" : "—";

        // GPU: worst load across the detected cards + worst VRAM pressure.
        double worstLoad = -1, worstVram = -1;
        if (hw is not null)
        {
            foreach (GpuInfo g in hw.Gpus)
            {
                if (g.LoadPercent is double l && l > worstLoad) worstLoad = l;
                if (g.VramUsedMB is double vu && g.VramTotalMB is double vt && vt > 0)
                {
                    double pct = vu / vt * 100.0;
                    if (pct > worstVram) worstVram = pct;
                }
            }
        }
        _gpuValue.Text = worstLoad >= 0 ? $"{worstLoad:0}%" : "—";
        _gpuSub.Text = worstVram >= 0
            ? $"VRAM {worstVram:0}%"
            : hw is { Gpus.Count: > 0 } ? "GPU detected" : "no GPU";

        // RAM
        _ramValue.Text = $"{s.Memory.UsedPercent:0.0}%";
        _ramSub.Text = $"{s.Memory.UsedBytes / 1073741824.0:0}/{s.Memory.TotalBytes / 1073741824.0:0} GB";

        // NET (same FlowActive fallback the shell header uses)
        double sent = s.Network.TotalSentRate;
        double recv = s.Network.TotalReceivedRate;
        if (!s.Network.FlowActive && s.Network.Adapters.Count > 0)
        {
            sent = 0; recv = 0;
            foreach (AdapterInfo a in s.Network.Adapters) { sent += a.SentRate; recv += a.ReceivedRate; }
        }
        _netValue.Text = Rate(sent + recv);
        _netSub.Text = $"↑{Rate(sent)}  ↓{Rate(recv)}";
    }

    private static string Rate(double bps) =>
        bps >= 1e9 ? $"{bps / 1e9:0.0} GB/s" :
        bps >= 1e6 ? $"{bps / 1e6:0.0} MB/s" :
        bps >= 1e3 ? $"{bps / 1e3:0.0} KB/s" :
        $"{bps:0} B/s";

    private static bool IsWithinButton(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is Button) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static Brush FindBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    private static FontFamily FindFont(string key) =>
        Application.Current?.TryFindResource(key) as FontFamily ?? new FontFamily("Segoe UI");
}
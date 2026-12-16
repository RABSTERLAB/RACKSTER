using System.Windows;
using System.Windows.Controls;
using Rackster.App.Services;
using Rackster.App.ViewModels;

namespace Rackster.App.Views;

public partial class ThermalView : System.Windows.Controls.UserControl
{
    public ThermalView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Tear-off for the thermal sub-cards (analog gauges, power rails, TOTAL
    /// DRAW). Gauge/rail cards are CLONED from their DataTemplate into the dock
    /// window - the clone binds the same row VM, so it stays live; the source
    /// slot stays collapsed via IsDetached and re-docking is just clearing the
    /// flag. TOTAL DRAW is a single inline instance: it is moved into the
    /// window and handed back to its host panel on redock.
    /// </summary>
    private void SubCardTearOff_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        string kind = btn.Tag as string ?? "";
        if (kind is "sensor" or "rail")
            TearOffRowCard(btn, kind, kind == "sensor" ? "AnalogGaugeCard" : "ElevatorCard");
        else if (kind == "total")
            TearOffTotalCard();
    }

    private void TearOffRowCard(Button btn, string kind, string templateKey)
    {
        if (btn.DataContext is not ThermalGaugeRow row) return;
        string key = kind + ":" + row.Label;
        if (CardDock.IsDetached(key)) { CardDock.Activate(key); return; }
        if (row.IsDetached) return;

        if (FindResource(templateKey) is not DataTemplate template) return;

        // Host the row through a one-item ItemsControl: the template applies
        // through the standard content pipeline (resources resolve, measurement
        // is finite) and the clone binds the SAME row VM - live values, without
        // the LoadContent resource pitfalls that rendered the window black.
        // The source slot collapses via IsDetached; redock = clear the flag.
        var host = new ItemsControl { ItemsSource = new[] { row }, ItemTemplate = template };

        row.IsDetached = true;
        double cardW = kind == "sensor" ? 170 : 96;
        double cardH = kind == "sensor" ? 215 : 175;
        CardDock.Detach(key, row.Label, host, cardW, cardH, () => row.IsDetached = false);
    }

    private void TearOffTotalCard()
    {
        if (DataContext is not ThermalViewModel vm) return;
        const string key = "total";
        if (CardDock.IsDetached(key)) { CardDock.Activate(key); return; }

        // The button only exists while the card is docked (it moves with it),
        // so the field is null-proof here; the Parent check covers re-entry.
        FrameworkElement? border = TotalDrawCard;
        if (border is null || border.Parent is not Panel host) return;

        host.Children.Remove(border);
        border.DataContext = vm;   // bindings survive the reparent
        CardDock.Detach(key, "TOTAL DRAW", border,
            border.ActualWidth > 1 ? border.ActualWidth : 420,
            border.ActualHeight > 1 ? border.ActualHeight : 180,
            () =>
            {
                // The border is still a visual child of the window when it
                // redocks - release synchronously or Add throws
                // "Must disconnect specified child from current parent".
                CardDock.ReleaseFromHost(border);
                host.Children.Add(border);
            });
    }
}
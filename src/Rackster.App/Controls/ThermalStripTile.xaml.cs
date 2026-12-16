using System.Windows.Controls;

namespace Rackster.App.Controls;

/// <summary>One thermal/power chip as a rolling trend strip on the Overview thermal card.
/// DataContext is a <see cref="Rackster.App.Services.ThermalChip"/>. Exists as a UserControl
/// so the History array binding stays out of the parent DataTemplate section (MC4102).</summary>
public partial class ThermalStripTile : UserControl
{
    public ThermalStripTile()
    {
        InitializeComponent();
    }
}
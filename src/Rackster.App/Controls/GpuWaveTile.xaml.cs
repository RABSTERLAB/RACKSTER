using System.Windows.Controls;

namespace Rackster.App.Controls;

/// <summary>One GPU's live-waveform tile on the Overview GPU card. DataContext is a
/// <see cref="Rackster.App.ViewModels.GpuRow"/>. Exists as a UserControl so the History
/// array binding stays out of the parent DataTemplate section (MC4102).</summary>
public partial class GpuWaveTile : UserControl
{
    public GpuWaveTile()
    {
        InitializeComponent();
    }
}
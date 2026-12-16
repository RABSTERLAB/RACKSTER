using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Rackster.App.Views;

public partial class ProcessesView : UserControl
{
    public ProcessesView()
    {
        InitializeComponent();
    }

    private void DataGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var source = e.OriginalSource as DependencyObject;
        var row = ItemsControl.ContainerFromElement(grid, source) as DataGridRow;
        if (row is not null)
        {
            row.IsSelected = true;
            grid.SelectedItem = row.Item;
        }
    }
}

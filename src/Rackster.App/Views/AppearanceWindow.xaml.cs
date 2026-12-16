using System.Windows;
using System.Windows.Input;

namespace Rackster.App.Views;

/// <summary>
/// P10 - standalone APPEARANCE menu (the user: theme/colour/style settings belong
/// in their own window, separate from the functional settings popup). Modeless
/// so skin/accent/face clicks re-theme the app live behind it. The opener sets
/// DataContext to the shared MainViewModel - every command binding inside is
/// identical to the blocks this window took over from the settings popup.
/// </summary>
public partial class AppearanceWindow : Window
{
    public AppearanceWindow()
    {
        InitializeComponent();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }
}
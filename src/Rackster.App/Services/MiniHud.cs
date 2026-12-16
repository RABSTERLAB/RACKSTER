using System.Windows;
using Rackster.App.Controls;
using Rackster.App.Models;

namespace Rackster.App.Services;

/// <summary>
/// Owns the Mini HUD window (compact always-on-top vitals strip): toggled by
/// the Ctrl+Alt+H hotkey, the settings button, or code; fed by the telemetry
/// dispatch (MainViewModel.ApplySnapshot). Session-scoped - it dies with the
/// app and reopens at the primary work area's top-right until dragged.
/// </summary>
public static class MiniHud
{
    private static MiniHudWindow? _window;
    private static bool _placed;

    public static bool IsOpen => _window is { IsVisible: true };

    public static void Toggle()
    {
        if (IsOpen) Hide();
        else Show();
    }

    public static void Show()
    {
        _window ??= new MiniHudWindow();
        if (!_placed)
        {
            var wa = SystemParameters.WorkArea;
            _window.Left = wa.Right - _window.Width - 24;
            _window.Top = wa.Top + 24;
            _placed = true;
        }
        _window.Show();
    }

    public static void Hide() => _window?.Hide();

    /// <summary>Push the latest telemetry into the HUD (no-op while hidden).</summary>
    public static void Update(SystemSnapshot s, HardwareSnapshot? hw)
    {
        if (_window is { IsVisible: true } w) w.SetValues(s, hw);
    }
}
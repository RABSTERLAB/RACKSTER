using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Rackster.App.Native;
using Rackster.App.Services;
using Rackster.App.Util;
using Rackster.App.ViewModels;

namespace Rackster.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _fitTimer;

    public MainWindow()
    {
        StartupTiming.Mark("window: ctor start");
        InitializeComponent();
        StartupTiming.Mark("window: XAML initialized");

        // Launch filling the monitor: 92% of the primary work area. The Viewbox
        // shell + aspect-adaptive design box scale the UI to whatever size and
        // aspect results — the app always matches the screen it opens on.
        var work = SystemParameters.WorkArea;
        Width = Math.Round(work.Width * 0.92);
        Height = Math.Round(work.Height * 0.92);

        StartupTiming.Mark("window: building viewmodel");
        _viewModel = new MainViewModel(Dispatcher);
        DataContext = _viewModel;
        StartupTiming.Mark("window: viewmodel built");

        ThemeButton.Click += (_, _) => ThemePopup.IsOpen = !ThemePopup.IsOpen;

        // P10: appearance settings (theme/colour/style) live in their own window -
        // modeless so changes apply live behind it (the user's call: keep them separate
        // from the functional settings popup).
        AppearanceButton.Click += (_, _) => OpenAppearanceWindow();

        // Header layout-reset chip (Overview page only): clears the stored arrangement
        // + viz styles; the live view reacts through the store's ReloadRequested /
        // StylesResetRequested events.
        HeaderResetButton.Click += (_, _) => OverviewLayoutStore.Reset();
        _viewModel.ThemeChanged += UpdateFrameTheme;

        // Monitor-fit: whenever the window settles on a different screen (or the
        // DPI changes between screens), make sure it fully fits that monitor —
        // shrink to 92% and center if needed. The Viewbox shell then scales the
        // UI to whatever window size results, so nothing ever crops.
        _fitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _fitTimer.Tick += (_, _) => { _fitTimer.Stop(); FitToCurrentMonitor(); };
        LocationChanged += (_, _) => { _fitTimer.Stop(); _fitTimer.Start(); };

        // Mini HUD global hotkey (Ctrl+Alt+H): registered on the window handle
        // once WPF has created it; unregistered on close.
        SourceInitialized += (_, _) => HookHudHotkey();
        Closed += (_, _) =>
        {
            try { UnregisterHotKey(new WindowInteropHelper(this).Handle, HudHotkeyId); } catch { }
        };

        // First layout pass snaps the window to the launch monitor (92% + centered);
        // the AdaptiveViewbox shell then stretches the design box to the window's
        // aspect in its measure pass, so the UI fills any screen without letterbox
        // pillars — pages reflow through their star-sized tracks.
        Loaded += (_, _) => FitToCurrentMonitor();

        // App shutdown: hand every torn-off card's content back to its canvas
        // slot before the windows die, so nothing is ever lost with a dock.
        Closing += (_, _) => Services.CardDock.RedockAll();

        Loaded += (_, _) =>
        {
            try { _viewModel.Start(); }
            catch (Exception ex)
            {
                // Hardware/collection failures must not crash the shell on startup —
                // the pages surface their own unavailable states. Log for diagnosis.
                try
                {
                    // CreateDirectory first: on a first run the folder may not
                    // exist yet, and AppendAllText would silently lose the very
                    // crash log this handler exists to write.
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rackster");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "crash.log"),
                        $"[startup] {ex}{Environment.NewLine}");
                }
                catch { /* logging is best-effort */ }
            }
        };
        Closing += OnClosing;
        SourceInitialized += OnSourceInitialized;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // A failed settings write (disk full / locked profile) must not skip engine teardown.
        try { _viewModel.SaveSettings(); } catch { /* best-effort persist */ }
        // The window is closing anyway — a teardown failure must not block shutdown.
        try { _viewModel.Dispose(); } catch { }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        UpdateFrameTheme();
        // Re-fit after per-monitor DPI changes (dragging between screens with
        // different scaling): WPF resizes the window itself; we then verify it
        // still fits the new monitor's work area.
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DPICHANGED = 0x02E0;
        if (msg == WM_DPICHANGED)
            Dispatcher.BeginInvoke(new Action(() => { _fitTimer.Stop(); _fitTimer.Start(); }));
        return IntPtr.Zero;
    }

    /// <summary>Follows the active skin: light skins get a light DWM frame, dark skins a dark one.</summary>
    private void UpdateFrameTheme()
    {
        if (!IsInitialized && !IsLoaded) return;
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        int dark = ThemeService.CurrentIsLight ? 0 : 1;
        NativeMethods.DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        int round = 2;
        NativeMethods.DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
        => SystemCommands.MinimizeWindow(this);

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
        => SystemCommands.CloseWindow(this);

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        // Collapse the sidebar so the page fills the full width; the column
        // width follows so no empty space is left behind.
        bool show = SidebarPanel.Visibility != Visibility.Visible;
        SidebarPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        BodyGrid.ColumnDefinitions[0].Width = new GridLength(show ? 236 : 0);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && e.GetPosition(this).Y <= 48)
        {
            if (WindowState == WindowState.Maximized)
                SystemCommands.RestoreWindow(this);
            else
                SystemCommands.MaximizeWindow(this);
            e.Handled = true;
            return;
        }
        base.OnMouseLeftButtonDown(e);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr rcClip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    // --- Mini HUD global hotkey (Ctrl+Alt+H) ----------------------------------
    private const int HudHotkeyId = 0xB001;
    private const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002;
    private const uint VK_H = 0x48;
    private const int WM_HOTKEY = 0x0312;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private void HookHudHotkey()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        HwndSource? source = HwndSource.FromHwnd(hwnd);
        if (source is null) return;
        source.AddHook(HudHotkeyHook);
        // RegisterHotKey failure (another app owns Ctrl+Alt+H) used to be
        // silent: the mini HUD toggle just never fired and nobody knew why
        // (audit 2026-12-16). Log it best-effort so a dead hotkey is
        // diagnosable after the fact.
        if (!RegisterHotKey(hwnd, HudHotkeyId, MOD_CONTROL | MOD_ALT, VK_H))
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rackster");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "crash.log"),
                    $"[hud] RegisterHotKey Ctrl+Alt+H failed - hotkey likely owned by another app; mini HUD toggle unavailable this session.{Environment.NewLine}");
            }
            catch { /* best-effort */ }
        }
    }

    private IntPtr HudHotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HudHotkeyId)
        {
            Services.MiniHud.Toggle();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private IntPtr _lastMonitor = IntPtr.Zero;

    // --- CARDS menu (shell header): persisted per-card show/hide -------------
    private static readonly (string Id, string Name)[] CardMenuItems =
    {
        ("mem", "MEMORY CORE"),
        ("cpu", "CPU CORES"),
        ("net", "NETWORK FLOW"),
        ("matrix", "CORE MATRIX"),
        ("thermal", "THERMAL & FANS"),
        ("gpu", "GRAPHICS"),
        ("dram", "DRAM ACTIVITY"),
    };

    private void CardsButton_Click(object sender, RoutedEventArgs e)
    {
        CardsPanel.Children.Clear();
        var closed = Services.SettingsStore.Load().ClosedCards;
        foreach ((string id, string name) in CardMenuItems)
        {
            var cb = new System.Windows.Controls.CheckBox
            {
                Content = name,
                IsChecked = !closed.Contains(id),
                FontSize = 10.5,
                Margin = new Thickness(0, 5, 0, 5),
                Tag = id
            };
            cb.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextBrush");
            try { cb.FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont"); } catch { }
            cb.Checked += CardMenuToggle;
            cb.Unchecked += CardMenuToggle;
            CardsPanel.Children.Add(cb);
        }
        CardsPopup.IsOpen = !CardsPopup.IsOpen;
    }

    private Views.AppearanceWindow? _appearanceWindow;

    /// <summary>P10: opens (or re-focuses) the standalone APPEARANCE window.
    /// Shares the MainViewModel so every command applies live, exactly as it
    /// did inside the settings popup.</summary>
    private void OpenAppearanceWindow()
    {
        if (_appearanceWindow is null)
        {
            _appearanceWindow = new Views.AppearanceWindow
            {
                Owner = this,
                DataContext = DataContext,
            };
            _appearanceWindow.Closed += (_, _) => _appearanceWindow = null;
        }

        // Position ADJACENT to the settings popup (the user: no overlapping dialogs).
        // The popup hangs off ThemeButton: Placement=Bottom, HorizontalOffset=-252,
        // VerticalOffset=6; its inner border has Margin=10 and Width=292, so the
        // visual box spans [anchor.X-242 .. anchor.X+50], top at anchor.Y+10.
        // This window's root border likewise has Margin=12 and Width=348.
        Point anchor = ThemeButton.PointToScreen(new Point(0, ThemeButton.ActualHeight + 6));
        double popupVisualLeft = anchor.X - 252 + 10;
        double popupVisualRight = popupVisualLeft + 292;
        double popupVisualTop = anchor.Y + 10;
        const double gap = 14;
        double w = _appearanceWindow.Width;

        // DIP <-> physical-pixel bridge (audit 2026-12-16): PointToScreen and
        // Window.Left/Top speak device-independent units; MonitorFromPoint and
        // GetMonitorInfo speak physical pixels. Identical on the 96-DPI desk,
        // but on a scaled monitor the raw mix probes the wrong spot and
        // misplaces the window. TransformToDevice is this window's own DIP ->
        // device scale; the popup hangs off this window, so it is the right
        // monitor's scale. Identity at 96 DPI = zero behavior change here.
        double dipScale = System.Windows.PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        if (dipScale <= 0.01 || double.IsNaN(dipScale)) dipScale = 1.0;

        // Clamp to the WORK AREA OF THE MONITOR THE POPUP IS ACTUALLY ON - not
        // SystemParameters.WorkArea (primary only). With the main window on a
        // secondary or upper monitor, the primary-only clamp teleported this
        // window to another screen, so the button looked like it did nothing
        // (the user, 2026-12-10). Fallback: primary work area.
        var mi = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        IntPtr hMon = MonitorFromPoint(new POINT { X = (int)(anchor.X * dipScale), Y = (int)(anchor.Y * dipScale) }, 2 /* DEFAULTTONEAREST */);
        RECT work = hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi)
            ? mi.rcWork
            : new RECT { Left = (int)SystemParameters.WorkArea.Left, Top = (int)SystemParameters.WorkArea.Top,
                         Right = (int)SystemParameters.WorkArea.Right, Bottom = (int)SystemParameters.WorkArea.Bottom };
        // The work area comes back in PHYSICAL pixels; the clamp math and
        // Window.Left/Top below are DIPs on the same monitor -> convert back.
        double workLeft = work.Left / dipScale, workTop = work.Top / dipScale;
        double workRight = work.Right / dipScale, workBottom = work.Bottom / dipScale;

        // Preferred spot: left of the popup, visual tops aligned. Flip to the
        // popup's right side if that leaves no room, then push inside the edge.
        double left = popupVisualLeft - gap - (w - 24);
        if (left < workLeft + 8)
            left = popupVisualRight + gap - 12;
        if (left + w > workRight - 8)
            left = Math.Max(workLeft + 8, workRight - w - 8);
        double top = popupVisualTop - 12;
        if (top < workTop + 8) top = workTop + 8;
        if (top > workBottom - 64) top = Math.Max(workTop + 8, workBottom - 64);

        _appearanceWindow.Left = Math.Round(left);
        _appearanceWindow.Top = Math.Round(top);
        _appearanceWindow.Show();
        _appearanceWindow.Activate();

        // SizeToContent=Height: after layout, if the window hangs below the
        // monitor's work area, pull it up so the header and every section stay
        // reachable (matters on the short strip monitor).
        var aw = _appearanceWindow;
        aw.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (aw is null || !aw.IsVisible) return;
            double overflow = (aw.Top + aw.ActualHeight) - (workBottom - 8);
            if (overflow > 0)
                aw.Top = Math.Max(workTop + 8, aw.Top - overflow);
        }), DispatcherPriority.Background);
    }

    private void CardMenuToggle(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox { Tag: string id } cb)
            Services.OverviewLayoutStore.RequestCardVisibility(id, cb.IsChecked == true);
    }

    /// <summary>Live-monitor whitelist. A virtual-display driver can leave a GHOST
    /// HMONITOR: MonitorFromWindow resolves to it, but EnumDisplayMonitors does not
    /// list it - fitting to such a ghost produced wrong-size launches (observed: a
    /// ~1870x1058 work area that exists nowhere). Reject ghosts, fall back to the
    /// primary monitor, and log the evidence for the next occurrence.</summary>
    private static IntPtr ResolveRealMonitor(IntPtr candidate)
    {
        var live = new List<IntPtr>();
        bool Collect(IntPtr hMon, IntPtr hdc, ref RECT rect, IntPtr data)
        {
            live.Add(hMon);
            return true;
        }

        try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Collect, IntPtr.Zero); }
        catch { return candidate; }   // enumeration failure: trust the caller

        if (live.Count == 0 || live.Contains(candidate)) return candidate;

        try
        {
            string log = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rackster", "fit-diagnostics.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, DateTime.Now.ToString("O") + "  ghost monitor rejected: " +
                candidate + " (live monitors: " + string.Join(",", live) + ")\n");
        }
        catch { /* diagnostics are best-effort */ }

        return MonitorFromWindow(GetDesktopWindow(), 1 /* MONITOR_DEFAULTTOPRIMARY */);
    }

    /// <summary>
    /// Keep the window fully on the monitor it currently sits on, and scale the
    /// UI with the screen: when the window lands on a DIFFERENT monitor (or the
    /// DPI changes), resize it to 92% of that screen's work area and center it —
    /// grow or shrink, so the app dynamically fills whatever screen it moves to.
    /// On the SAME monitor it only shrinks when too big or hanging off an edge,
    /// so a manual user resize is never overridden. The Viewbox shell scales the
    /// UI to the resulting window size — no cropping on any screen shape.
    /// </summary>
    private void FitToCurrentMonitor()
    {
        if (WindowState != WindowState.Normal) return;
        IntPtr h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;

        IntPtr mon = MonitorFromWindow(h, 2 /* MONITOR_DEFAULTTONEAREST */);
        mon = ResolveRealMonitor(mon);   // reject ghost/virtual-display monitors
        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return;

        uint dpi = GetDpiForWindow(h);
        if (dpi == 0) dpi = 96;
        double s = 96.0 / dpi;   // px -> DIP

        double workX = mi.rcWork.Left * s;
        double workY = mi.rcWork.Top * s;
        double workW = (mi.rcWork.Right - mi.rcWork.Left) * s;
        double workH = (mi.rcWork.Bottom - mi.rcWork.Top) * s;

        bool monitorChanged = mon != _lastMonitor;   // first call always fits the launch monitor
        _lastMonitor = mon;

        bool tooBig = Width > workW * 0.92 + 0.5 || Height > workH * 0.92 + 0.5;
        bool offEdge = Left < workX - 2 || Top < workY - 2 ||
                       Left + Width > workX + workW + 2 || Top + Height > workY + workH + 2;
        if (!monitorChanged && !tooBig && !offEdge) return;

        if (monitorChanged)
        {
            Width = Math.Round(workW * 0.92);
            Height = Math.Round(workH * 0.92);
        }
        else
        {
            Width = Math.Min(Width, workW * 0.92);
            Height = Math.Min(Height, workH * 0.92);
        }
        Left = workX + (workW - Width) / 2;
        Top = workY + (workH - Height) / 2;
    }
}
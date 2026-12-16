using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Rackster.App.Models;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public sealed class RefreshOption
{
    public string Label { get; init; } = "";
    public int Milliseconds { get; init; }

    // DisplayMemberPath does not feed the selection box of a custom ComboBox
    // template, so the closed combo falls back to ToString(). Return the label.
    public override string ToString() => Label;
}

/// <summary>One selectable skin in the theme picker.</summary>
public sealed class SkinOption : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Brush SwatchBgBrush { get; init; }
    public required Brush SwatchPanelBrush { get; init; }
    public required Brush SwatchAccentBrush { get; init; }
    public required Brush SwatchAmberBrush { get; init; }

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}

/// <summary>One selectable accent. Hex == null means "skin default".</summary>
public sealed class AccentOption : ObservableObject
{
    public required Brush Brush { get; init; }
    public string? Hex { get; init; }
    public required string Tooltip { get; init; }
    public bool IsAuto => Hex is null;

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}

/// <summary>One selectable display face for titles/KPIs. PreviewFontFamily renders
/// the option's own name in its own face inside the theme popup.</summary>
public sealed class FontFaceOption : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required FontFamily PreviewFontFamily { get; init; }

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}

/// <summary>One fine-tunable colour role in the Customize panel. Swatch shows the effective
/// colour (user override or skin default) and updates live. IsSelected marks the role
/// currently targeted by the palette.</summary>
public sealed class ColorRoleOption : ObservableObject
{
    public required string Role { get; init; }
    public required string Label { get; init; }
    /// <summary>One-line explanation of what this role recolours — shown as a caption and tooltip
    /// so a role like DANGER (only visible during critical alerts) is never a mystery.</summary>
    public required string Hint { get; init; }

    private Brush _swatch = Brushes.Transparent;
    public Brush Swatch { get => _swatch; set => SetProperty(ref _swatch, value); }

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>One selectable global colour-theme preset (skin + accent + secondary pair).
/// The swatches preview the pair; selecting applies it app-wide. ToString feeds the combo.</summary>
public sealed class ColorThemeOption : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Brush AccentSwatch { get; init; }
    public required Brush SecondarySwatch { get; init; }

    private bool _isActive;
    public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }
    public override string ToString() => Name;
}

/// <summary>One selectable card-frame chrome: Telemetry Grid | Borderless HUD | Glassmorphism.</summary>
public sealed class CardFrameOption : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    private bool _isActive;
    public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }
    public override string ToString() => Name;
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private AppSettings _settings;   // NOT readonly: settings IMPORT swaps the live instance
    private readonly ReverseDnsService _dns = new();
    private readonly HardwareSensorService _hardwareSensors = new();
    private bool _disposed;
    private bool _firstSnapshotMarked;   // startup.log: one-shot "first data applied" mark
    private NavItem _selectedNav;
    private RefreshOption _selectedRefresh;
    private string _selfFootprint = "self —";
    private string _timestampText = "";
    private string _statusMessage = "";
    private string _cpuTelemetryText = "CPU —";
    private string _ramTelemetryText = "RAM —";
    private string _netTelemetryText = "NET —";
    private string _uptimeText = "";
    private string _fleetText = "";
    private SystemSnapshot? _latestSnapshot;
    private IReadOnlyList<AccentOption> _accents = Array.Empty<AccentOption>();
    private IReadOnlyList<ColorRoleOption> _colorRoles = Array.Empty<ColorRoleOption>();

    public TelemetryEngine Engine { get; }
    public OverviewViewModel Overview { get; }
    public ProcessesViewModel Processes { get; }
    public NetworkViewModel Network { get; }
    public MemoryViewModel Memory { get; }
    public ServicesViewModel Services { get; }
    public SystemViewModel System { get; }
    public ThermalViewModel Thermal { get; }
    public FansViewModel Fans { get; }
    public DisksViewModel Disks { get; }
    public HelpViewModel Help { get; }

    /// <summary>Raised when the active skin changed, so the window frame can follow light/dark.</summary>
    public event Action? ThemeChanged;

    public IReadOnlyList<SkinOption> Skins { get; }
    public IReadOnlyList<AccentOption> Accents
    {
        get => _accents;
        private set => SetProperty(ref _accents, value);
    }

    public IReadOnlyList<ColorRoleOption> ColorRoles
    {
        get => _colorRoles;
        private set => SetProperty(ref _colorRoles, value);
    }

    /// <summary>Curated colour-picker palette — a neutral ramp plus a full hue range, as frozen
    /// brushes. Tapping a swatch applies it to the currently selected role.</summary>
    public IReadOnlyList<Brush> Palette { get; } = BuildPalette();

    private ColorRoleOption? _selectedColorRole;
    /// <summary>The role the palette currently targets. Selecting a chip highlights it; palette
    /// taps and the reset button apply to this role.</summary>
    public ColorRoleOption? SelectedColorRole
    {
        get => _selectedColorRole;
        private set
        {
            if (!SetProperty(ref _selectedColorRole, value)) return;
            foreach (var r in ColorRoles) r.IsSelected = ReferenceEquals(r, value);
        }
    }

    // ---- Global chrome (sidebar): colour theme, card frame, render toggles ----

    public IReadOnlyList<ColorThemeOption> ColorThemes { get; }
    public IReadOnlyList<CardFrameOption> CardFrames { get; }

    private bool _suppressThemeSync;
    private ColorThemeOption? _selectedColorTheme;
    /// <summary>Active colour-theme preset. Selecting one applies its (skin, accent,
    /// secondary) triple app-wide; manual accent/skin picks flip it back to Custom.</summary>
    public ColorThemeOption? SelectedColorTheme
    {
        get => _selectedColorTheme;
        set
        {
            if (!SetProperty(ref _selectedColorTheme, value)) return;
            foreach (var t in ColorThemes) t.IsActive = ReferenceEquals(t, value);
            if (_suppressThemeSync || value is null) return;
            if (value.Id == "custom")
            {
                _settings.ColorTheme = "custom";
                SettingsStore.Save(_settings);
                return;
            }
            var preset = ThemeService.ColorThemes.FirstOrDefault(p => p.Id == value.Id);
            if (preset is null) return;
            ThemeService.Apply(preset.SkinId ?? ThemeService.CurrentSkinId, preset.AccentHex,
                ThemeService.CurrentDisplayFace, _settings.ColorOverrides, preset.SecondaryHex);
            _settings.Skin = ThemeService.CurrentSkinId;
            _settings.Accent = preset.AccentHex;
            _settings.ColorTheme = value.Id;
            SettingsStore.Save(_settings);
            RebuildAccentOptions();
            RebuildColorRoles();
            ThemeChanged?.Invoke();
        }
    }

    private CardFrameOption? _selectedCardFrame;
    /// <summary>Active card frame chrome — swaps the card surface/edge resources live.</summary>
    public CardFrameOption? SelectedCardFrame
    {
        get => _selectedCardFrame;
        set
        {
            if (!SetProperty(ref _selectedCardFrame, value)) return;
            foreach (var f in CardFrames) f.IsActive = ReferenceEquals(f, value);
            if (_suppressThemeSync || value is null) return;
            ThemeService.ApplyCardFrame(value.Id);
            _settings.CardFrame = value.Id;
            SettingsStore.Save(_settings);
        }
    }

    private bool _peakHoldEnabled = true;
    /// <summary>PEAK HOLD toggle (sidebar): peak markers on radial gauges + equalizer bars.</summary>
    public bool PeakHoldEnabled
    {
        get => _peakHoldEnabled;
        set
        {
            if (!SetProperty(ref _peakHoldEnabled, value)) return;
            _settings.PeakHold = value;
            SettingsStore.Save(_settings);
            VisualOptions.PeakHold = value;
        }
    }

    private bool _alertGlowEnabled;
    /// <summary>ADAPTIVE ALERT GLOW toggle (sidebar): cards tint amber/red under heavy load.</summary>
    public bool AlertGlowEnabled
    {
        get => _alertGlowEnabled;
        set
        {
            if (!SetProperty(ref _alertGlowEnabled, value)) return;
            _settings.AlertGlow = value;
            SettingsStore.Save(_settings);
            VisualOptions.AlertGlow = value;
        }
    }

    private bool _alertsEnabled = true;
    /// <summary>THRESHOLD ALERTS toggle (sidebar): toast + sound when a critical
    /// temperature is crossed (AlertService evaluates the hardware sensor stream).</summary>
    public bool AlertsEnabled
    {
        get => _alertsEnabled;
        set
        {
            if (!SetProperty(ref _alertsEnabled, value)) return;
            _settings.AlertsEnabled = value;
            SettingsStore.Save(_settings);
            AlertService.Configure(value, true);
        }
    }

    // --- Phase 6: LAN web dashboard ------------------------------------------------

    private readonly WebDashboardService _web = new();
    private bool _webDashboardEnabled;
    private string _webUrl = "";
    private string _webStatus = "OFF";
    private global::System.Windows.Media.ImageSource? _webQr;

    /// <summary>Serve the live dashboard on the LAN (default port 8765) with a
    /// fresh random token per start; the QR + URL in settings pair a phone by
    /// scanning. Turning off unbinds and removes the firewall rule.</summary>
    public bool WebDashboardEnabled
    {
        get => _webDashboardEnabled;
        set
        {
            if (!SetProperty(ref _webDashboardEnabled, value)) return;
            _settings.WebDashboardEnabled = value;
            SettingsStore.Save(_settings);
            ApplyWebDashboard();
        }
    }

    public string WebUrl { get => _webUrl; private set => SetProperty(ref _webUrl, value); }
    public string WebStatus { get => _webStatus; private set => SetProperty(ref _webStatus, value); }
    public global::System.Windows.Media.ImageSource? WebQr { get => _webQr; private set => SetProperty(ref _webQr, value); }

    private void ApplyWebDashboard()
    {
        if (_webDashboardEnabled)
        {
            int port = _settings.WebDashboardPort is > 0 and <= 65535 ? _settings.WebDashboardPort : 8765;
            bool ok = _web.Start(port);
            if (!ok)
            {
                // Bind failed: the toggle must not keep showing ON for a server
                // that is not running (audit 2026-12-16). Revert the field, the
                // persisted setting and the UI bound to it - then keep the
                // diagnostic visible. Direct field writes avoid re-entering the
                // property setter (which would persist + re-call this method).
                _webDashboardEnabled = false;
                _settings.WebDashboardEnabled = false;
                SettingsStore.Save(_settings);
                Raise(nameof(WebDashboardEnabled));
                WebUrl = "bind failed: " + _web.Url;
                WebStatus = "OFF (bind failed)";
                WebQr = null;
                return;
            }
            WebUrl = _web.Url;
            WebStatus = _web.StatusText;
            WebQr = QrBitmap(_web.QrPng);
        }
        else
        {
            _web.Stop();
            WebUrl = "";
            WebStatus = "OFF";
            WebQr = null;
        }
    }

    /// <summary>Teardown-safe dispatcher post: BeginInvoke on a shutting-down
    /// dispatcher throws on the BACKGROUND thread (unobservable, crash-log
    /// noise or worse) - shutdown simply drops the callback (audit 2026-12-16).
    /// The queued delegates keep their own _disposed checks for the race
    /// between post and execution.</summary>
    private void PostToUi(DispatcherPriority priority, Action work)
    {
        try
        {
            if (_disposed) return;
            _dispatcher.BeginInvoke(work, priority);
        }
        catch (global::System.ObjectDisposedException) { }
        catch (global::System.Threading.Tasks.TaskCanceledException) { }
    }

    private static global::System.Windows.Media.ImageSource? QrBitmap(byte[]? png)
    {
        if (png is null || png.Length == 0) return null;
        try
        {
            using var ms = new global::System.IO.MemoryStream(png);
            var img = new global::System.Windows.Media.Imaging.BitmapImage();
            img.BeginInit();
            img.CacheOption = global::System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }   // the URL text works even if the QR image doesn't
    }

    public RelayCommand TogglePeakHoldCommand { get; }
    public RelayCommand ToggleAlertGlowCommand { get; }
    public RelayCommand ToggleAlertsCommand { get; }
    public RelayCommand ToggleWebDashboardCommand { get; }
    public RelayCommand CopyWebUrlCommand { get; }
    public RelayCommand TestAlertCommand { get; }
    public RelayCommand ExportSessionLogCommand { get; }
    public RelayCommand ExportSettingsCommand { get; }
    public RelayCommand ImportSettingsCommand { get; }
    public RelayCommand ToggleHudCommand { get; }
    public RelayCommand ToggleStartWithWindowsCommand { get; }

    private HardwareSnapshot? _latestHardware;

    private string _sessionLogStatus = "Session log: recording at 1 Hz while the app runs (~4 h buffer).";
    /// <summary>Status line under the settings EXPORT button.</summary>
    public string SessionLogStatus
    {
        get => _sessionLogStatus;
        set => SetProperty(ref _sessionLogStatus, value);
    }

    private string _settingsFileStatus = "Export or import the full settings file - move this setup to another PC or keep a backup.";
    /// <summary>Status line under the SETTINGS FILE EXPORT/IMPORT buttons.</summary>
    public string SettingsFileStatus
    {
        get => _settingsFileStatus;
        set => SetProperty(ref _settingsFileStatus, value);
    }

    /// <summary>Settings EXPORT SESSION CSV: SaveFileDialog, then the whole
    /// rolling buffer to disk for post-mortem analysis.</summary>
    private void ExportSessionLog()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export session log",
            FileName = $"rackster-session-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (dlg.ShowDialog() != true) return;
        SessionLogger.Export(dlg.FileName, out string message);
        SessionLogStatus = message;
    }

    /// <summary>Phase 7: write the COMPLETE settings (skin, accent, fonts, colour
    /// overrides, card layout + presets + viz styles, toggles, web dashboard) to a
    /// chosen file - a backup, or a setup moved to another machine. Same JSON shape
    /// the app persists, so it stays readable/editable by hand.</summary>
    private void ExportSettingsFile()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export Rackster settings",
            FileName = $"rackster-settings-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            Filter = "Settings files (*.json)|*.json|All files (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            // global:: is MANDATORY here: MainViewModel has a 'System' page property
            // that shadows the namespace for every unqualified System.X reference.
            global::System.IO.File.WriteAllText(dlg.FileName,
                global::System.Text.Json.JsonSerializer.Serialize(_settings,
                    new global::System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            // NOTE: no global:: inside an interpolation hole - the compiler rejects it
            // there (CS0103); concatenation sidesteps the quirk entirely.
            SettingsFileStatus = "EXPORTED · " + global::System.IO.Path.GetFileName(dlg.FileName);
        }
        catch (Exception ex)
        {
            SettingsFileStatus = "EXPORT FAILED · " + ex.Message;
        }
    }

    /// <summary>Phase 7: validate a settings file (must parse as JSON and carry at
    /// least one known key), clamp unsafe values, then swap it in as the LIVE
    /// settings object - so any later save persists the imported set instead of
    /// clobbering it with the old one - and write it to the app's settings path.
    /// Full application happens at the next start (status says so).</summary>
    private void ImportSettingsFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Rackster settings",
            Filter = "Settings files (*.json)|*.json|All files (*.*)|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            string json = global::System.IO.File.ReadAllText(dlg.FileName);
            using var doc = global::System.Text.Json.JsonDocument.Parse(json);
            bool looksLikeSettings = doc.RootElement.ValueKind == global::System.Text.Json.JsonValueKind.Object &&
                (doc.RootElement.TryGetProperty("Skin", out _)
                 || doc.RootElement.TryGetProperty("RefreshMs", out _)
                 || doc.RootElement.TryGetProperty("ColorOverrides", out _)
                 || doc.RootElement.TryGetProperty("OverviewLayout", out _)
                 || doc.RootElement.TryGetProperty("CardVizStyles", out _));
            AppSettings? imported = looksLikeSettings ? SettingsStore.Deserialize(json) : null;
            if (imported is null || !looksLikeSettings)
            {
                SettingsFileStatus = "IMPORT FAILED · not a Rackster settings file";
                return;
            }

            if (!SettingsStore.TrySave(imported))
            {
                SettingsFileStatus = "IMPORT FAILED · could not write Rackster settings";
                return;
            }

            _settings = imported;
            SettingsFileStatus = "IMPORTED · restart Rackster to apply fully";
        }
        catch (Exception ex)
        {
            SettingsFileStatus = "IMPORT FAILED · " + ex.Message;
        }
    }

    private bool _startWithWindows;
    /// <summary>START WITH WINDOWS toggle (settings): HKCU Run key pointing at the
    /// running executable. The registry is the source of truth - the toggle reads
    /// it at startup so external changes stay reflected.</summary>
    public bool StartWithWindowsEnabled
    {
        get => _startWithWindows;
        set
        {
            if (value == _startWithWindows) return;
            // Registry FIRST, UI second: committing the toggle before the write
            // left the UI claiming a state the source of truth did not have,
            // and SetProperty's same-value short-circuit then blocked the
            // retry (audit 2026-12-16). A failed write keeps the toggle where
            // it was and says so.
            if (!TryWriteRunKey(value))
            {
                StatusMessage = value
                    ? "Could not write the startup registry entry."
                    : "Could not remove the startup registry entry.";
                return;
            }
            SetProperty(ref _startWithWindows, value);
        }
    }

    private static bool TryWriteRunKey(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser
                .CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key is null) return false;
            if (enable && !string.IsNullOrEmpty(Environment.ProcessPath))
            {
                key.SetValue("Rackster", $"\"{Environment.ProcessPath}\"");
                return true;
            }
            key.DeleteValue("Rackster", false);
            return true;
        }
        catch { return false; }
    }

    private static bool StartWithWindowsRegistryValue()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser
                .OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return key?.GetValue("Rackster") is string;
        }
        catch { return false; }
    }

    /// <summary>Mirror a preset id into the dropdown without re-applying (manual accent /
    /// skin picks mark the theme Custom; startup restores the saved selection quietly).</summary>
    private void SyncColorThemeDropdown(string id)
    {
        var opt = ColorThemes.FirstOrDefault(t => t.Id == id);
        if (opt is null || ReferenceEquals(opt, _selectedColorTheme)) return;
        _suppressThemeSync = true;
        SelectedColorTheme = opt;
        _suppressThemeSync = false;
    }

    public IReadOnlyList<NavItem> NavItems { get; }
    public IReadOnlyList<RefreshOption> RefreshOptions { get; } = new[]
    {
        new RefreshOption { Label = "Fast · 0.5 s", Milliseconds = 500 },
        new RefreshOption { Label = "Balanced · 1 s", Milliseconds = 1000 },
        new RefreshOption { Label = "Low overhead · 2 s", Milliseconds = 2000 }
    };

    public NavItem SelectedNav
    {
        get => _selectedNav;
        set
        {
            if (!SetProperty(ref _selectedNav, value)) return;
            StatusMessage = value.Page.Message;
            Engine.ServicesEnabled = value.Page == Services;
            IsOverviewPage = value.Name == "Overview";
            if (_latestSnapshot is not null)
                ApplyPage(value.Page, _latestSnapshot);
        }
    }

    /// <summary>True while the Overview page shows — the shell header reveals the
    /// layout-reset chip only there (the chip acts on the Overview arrangement).</summary>
    private bool _isOverviewPage = true;   // Overview is NavItems[0], the launch page
    public bool IsOverviewPage { get => _isOverviewPage; private set => SetProperty(ref _isOverviewPage, value); }

    public RefreshOption SelectedRefresh
    {
        get => _selectedRefresh;
        set
        {
            if (!SetProperty(ref _selectedRefresh, value)) return;
            _settings.RefreshMs = value.Milliseconds;
            Engine.SetInterval(value.Milliseconds);
            SettingsStore.Save(_settings);
        }
    }

    public bool IsElevated => Engine.Facts.IsElevated;
    public string ElevationText => IsElevated ? "ADMIN" : "STANDARD";
    public string SelfFootprint { get => _selfFootprint; private set => SetProperty(ref _selfFootprint, value); }
    public string TimestampText { get => _timestampText; private set => SetProperty(ref _timestampText, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public string CpuTelemetryText { get => _cpuTelemetryText; private set => SetProperty(ref _cpuTelemetryText, value); }
    public string RamTelemetryText { get => _ramTelemetryText; private set => SetProperty(ref _ramTelemetryText, value); }
    public string NetTelemetryText { get => _netTelemetryText; private set => SetProperty(ref _netTelemetryText, value); }
    public string UptimeText { get => _uptimeText; private set => SetProperty(ref _uptimeText, value); }
    public string FleetText { get => _fleetText; private set => SetProperty(ref _fleetText, value); }

    public RelayCommand ElevateCommand { get; }
    public RelayCommand ApplySkinCommand { get; }
    public RelayCommand ApplyAccentCommand { get; }
    public RelayCommand ApplyFontFaceCommand { get; }
    public RelayCommand SelectColorRoleCommand { get; }
    public RelayCommand ApplyPaletteColorCommand { get; }
    public RelayCommand ResetColorCommand { get; }
    public RelayCommand SavePresetCommand { get; }
    public RelayCommand ApplyPresetCommand { get; }
    public RelayCommand DeletePresetCommand { get; }
    public IReadOnlyList<FontFaceOption> FontFaces { get; }

    private string _newPresetName = "";
    /// <summary>Name for the next saved layout preset (blank = auto "Layout N").</summary>
    public string NewPresetName { get => _newPresetName; set => SetProperty(ref _newPresetName, value); }

    private IReadOnlyList<string> _presetNames = Array.Empty<string>();
    /// <summary>Saved layout-preset names shown in the settings popup.</summary>
    public IReadOnlyList<string> PresetNames { get => _presetNames; private set => SetProperty(ref _presetNames, value); }

    public MainViewModel(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _settings = SettingsStore.Load();

        Engine = new TelemetryEngine();
        StartupTiming.Mark("vm: engine built");
        Overview = new OverviewViewModel(Engine.Facts);
        Processes = new ProcessesViewModel(Engine.ProcessService);
        Network = new NetworkViewModel(_dns, dispatcher);
        Memory = new MemoryViewModel(Engine);
        Services = new ServicesViewModel(Engine.ServiceManager);
        System = new SystemViewModel(Engine.Facts);
        Thermal = new ThermalViewModel();
        Fans = new FansViewModel();
        Disks = new DisksViewModel();
        Help = new HelpViewModel();

        Processes.TreeMode = _settings.TreeView;
        Network.ResolveNames = _settings.ResolveDns;

        _selectedRefresh = RefreshOptions.FirstOrDefault(r => r.Milliseconds == _settings.RefreshMs) ?? RefreshOptions[1];

        NavItems = new[]
        {
            new NavItem { Name = "Overview", Kicker = "LIVE STATE", IconData = "M2,2 H9 V9 H2 Z M11,2 H18 V9 H11 Z M2,11 H9 V18 H2 Z M11,11 H18 V18 H11 Z", Page = Overview },
            new NavItem { Name = "Thermal", Kicker = "TEMP & POWER", IconData = "M3,16 L7,10 L10,14 L14,6 L17,11 L21,5", Page = Thermal },
            new NavItem { Name = "Fans", Kicker = "COOLING", IconData = "M12,4 V9 M12,15 V20 M4,12 H9 M15,12 H20 M12,12 m-1.6,0 a1.6,1.6 0 1,0 3.2,0 a1.6,1.6 0 1,0 -3.2,0", Page = Fans },
            new NavItem { Name = "Disks", Kicker = "STORAGE", IconData = "M4,5 H20 V19 H4 Z M4,12 H20 M8,8.5 H8.01 M8,15.5 H8.01", Page = Disks },
            new NavItem { Name = "Processes", Kicker = "TASK CONTROL", IconData = "M2,3 H18 M2,9 H18 M2,15 H18", Page = Processes },
            new NavItem { Name = "Network", Kicker = "FLOW & ENDPOINTS", IconData = "M3,12 H9 L12,6 L15,12 H18 M12,6 V18", Page = Network },
            new NavItem { Name = "Memory", Kicker = "RAM & BANDWIDTH", IconData = "M6,6 H18 V18 H6 Z M9,9 H15 V15 H9 Z M3,9 H6 M3,13 H6 M3,17 H6", Page = Memory },
            new NavItem { Name = "Services", Kicker = "SYSTEM DAEMONS", IconData = "M12,2 L14,4 L17,4 L18,7 L20,9 L18,11 L17,14 L14,14 L12,16 L10,14 L7,14 L6,11 L4,9 L6,7 L7,4 L10,4 Z", Page = Services },
            new NavItem { Name = "System", Kicker = "HARDWARE", IconData = "M3,4 H21 V16 H3 Z M9,19 H15 M12,16 V19", Page = System },
            new NavItem { Name = "Help", Kicker = "GUIDE", IconData = "M12,3 a9,9 0 1,0 0.01,0 M9.3,9.2 a2.8,2.8 0 1,1 3.9,2.6 Q12,12.6 12,14.4 M12,17.4 H12.01", Page = Help }
        };
        _selectedNav = NavItems[0];

        Skins = ThemeService.Skins.Select(s => new SkinOption
        {
            Id = s.Id,
            Name = s.Name,
            SwatchBgBrush = Frozen(s.Bg),
            SwatchPanelBrush = Frozen(s.Panel),
            SwatchAccentBrush = Frozen(s.Accent),
            SwatchAmberBrush = Frozen(s.Amber)
        }).ToList();
        foreach (var s in Skins) s.IsActive = s.Id == ThemeService.CurrentSkinId;
        RebuildAccentOptions();
        RebuildColorRoles();
        RefreshPresets();

        FontFaces = new List<FontFaceOption>
        {
            new() { Id = "rajdhani", Name = "STANDARD",
                    PreviewFontFamily = ThemeService.GetFace("rajdhani") },
            new() { Id = "orbitron", Name = "ORBITAL",
                    PreviewFontFamily = ThemeService.GetFace("orbitron") }
        };
        foreach (var f in FontFaces) f.IsActive = f.Id == ThemeService.CurrentDisplayFace;

        // Global chrome (sidebar): colour-theme presets, card frames, render toggles.
        // Restored quietly — the saved Skin/Accent already carry the preset's effect.
        ColorThemes = BuildColorThemeOptions();
        CardFrames = new[]
        {
            new CardFrameOption { Id = "grid", Name = "Telemetry Grid" },
            new CardFrameOption { Id = "hud", Name = "Borderless HUD" },
            new CardFrameOption { Id = "glass", Name = "Glassmorphism" }
        };
        _suppressThemeSync = true;
        _selectedColorTheme = ColorThemes.FirstOrDefault(t => t.Id == _settings.ColorTheme) ?? ColorThemes[0];
        _selectedCardFrame = CardFrames.FirstOrDefault(f => f.Id == _settings.CardFrame) ?? CardFrames[0];
        _suppressThemeSync = false;
        foreach (var t in ColorThemes) t.IsActive = ReferenceEquals(t, _selectedColorTheme);
        foreach (var f in CardFrames) f.IsActive = ReferenceEquals(f, _selectedCardFrame);
        _peakHoldEnabled = _settings.PeakHold;
        _alertGlowEnabled = _settings.AlertGlow;
        _alertsEnabled = _settings.AlertsEnabled;
        AlertService.Configure(_alertsEnabled, true);
        _webDashboardEnabled = _settings.WebDashboardEnabled;
        // Resume is DEFERRED out of the ctor: cert init + netsh binding measured
        // ~477 ms inside the window constructor (startup.log evidence) - the
        // window must land fast, so Start() re-invokes it right after first paint.
        TogglePeakHoldCommand = new RelayCommand(() => PeakHoldEnabled = !PeakHoldEnabled);
        ToggleAlertGlowCommand = new RelayCommand(() => AlertGlowEnabled = !AlertGlowEnabled);
        ToggleAlertsCommand = new RelayCommand(() => AlertsEnabled = !AlertsEnabled);
        ToggleWebDashboardCommand = new RelayCommand(() => WebDashboardEnabled = !WebDashboardEnabled);
        CopyWebUrlCommand = new RelayCommand(() =>
        {
            if (string.IsNullOrEmpty(WebUrl)) return;
            try { global::System.Windows.Clipboard.SetText(WebUrl); } catch { }
        });
        TestAlertCommand = new RelayCommand(() => AlertService.TestFire());
        ExportSessionLogCommand = new RelayCommand(() => ExportSessionLog());
        ExportSettingsCommand = new RelayCommand(() => ExportSettingsFile());
        ImportSettingsCommand = new RelayCommand(() => ImportSettingsFile());
        ToggleHudCommand = new RelayCommand(() => MiniHud.Toggle());
        ToggleStartWithWindowsCommand = new RelayCommand(() => StartWithWindowsEnabled = !StartWithWindowsEnabled);
        _startWithWindows = StartWithWindowsRegistryValue();

        ApplyFontFaceCommand = new RelayCommand(param =>
        {
            if (param is not FontFaceOption face) return;
            ThemeService.Apply(ThemeService.CurrentSkinId, _settings.Accent, face.Id, _settings.ColorOverrides);
            _settings.DisplayFace = face.Id;
            SettingsStore.Save(_settings);
            foreach (var f in FontFaces) f.IsActive = ReferenceEquals(f, face);
        });

        // Colour picker: tap a role chip to target it, then tap a palette swatch to override that
        // role live. ↺ reverts the selected role to the skin's default. No hex typing required.
        SelectColorRoleCommand = new RelayCommand(param =>
        {
            if (param is ColorRoleOption role) SelectedColorRole = role;
        });

        ApplyPaletteColorCommand = new RelayCommand(param =>
        {
            var role = SelectedColorRole;
            if (role is null || param is not SolidColorBrush brush) return;
            var color = brush.Color;
            _settings.ColorOverrides[role.Role] = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            role.Swatch = brush;
            SettingsStore.Save(_settings);
            ReapplyTheme();
            ThemeChanged?.Invoke();
        });

        ResetColorCommand = new RelayCommand(_ =>
        {
            var role = SelectedColorRole;
            if (role is null) return;
            _settings.ColorOverrides.Remove(role.Role);
            SettingsStore.Save(_settings);
            role.Swatch = Frozen(SkinColor(ActiveSkin(), role.Role));
            ReapplyTheme();
            ThemeChanged?.Invoke();
        });

        // Layout presets: snapshot the current card arrangement under a name, switch between
        // saved presets, or delete one. Applying rewrites the stored layout and reloads Overview.
        SavePresetCommand = new RelayCommand(_ =>
        {
            var name = string.IsNullOrWhiteSpace(NewPresetName)
                ? $"Layout {OverviewLayoutStore.PresetNames().Count + 1}"
                : NewPresetName.Trim();
            OverviewLayoutStore.SavePreset(name);
            NewPresetName = "";
            RefreshPresets();
        });

        ApplyPresetCommand = new RelayCommand(param =>
        {
            if (param is string name) OverviewLayoutStore.ApplyPreset(name);
        });

        DeletePresetCommand = new RelayCommand(param =>
        {
            if (param is string name)
            {
                OverviewLayoutStore.DeletePreset(name);
                RefreshPresets();
            }
        });

        ApplySkinCommand = new RelayCommand(param =>
        {
            if (param is not SkinOption skin) return;
            ThemeService.Apply(skin.Id, _settings.Accent, colorOverrides: _settings.ColorOverrides);
            _settings.Skin = skin.Id;
            _settings.ColorTheme = "custom";   // a manual skin pick leaves preset territory
            SettingsStore.Save(_settings);
            foreach (var s in Skins) s.IsActive = s.Id == skin.Id;
            RebuildAccentOptions();
            RebuildColorRoles();
            SyncColorThemeDropdown("custom");
            ThemeChanged?.Invoke();
        });

        ApplyAccentCommand = new RelayCommand(param =>
        {
            if (param is not AccentOption accent) return;
            ThemeService.Apply(ThemeService.CurrentSkinId, accent.Hex, colorOverrides: _settings.ColorOverrides);
            _settings.Accent = accent.Hex;
            _settings.ColorTheme = "custom";   // a manual accent pick leaves preset territory
            SettingsStore.Save(_settings);
            foreach (var a in Accents) a.IsActive = ReferenceEquals(a, accent);
            SyncColorThemeDropdown("custom");
        });

        ElevateCommand = new RelayCommand(() =>
        {
            if (IsElevated)
            {
                StatusMessage = "Already running as Administrator.";
                return;
            }

            if (ElevationService.TryRestartElevated(out string error))
            {
                Application.Current.Shutdown();
            }
            else
            {
                StatusMessage = error;
            }
        });

        Processes.PropertyChanged += OnSettingsChanged;
        Network.PropertyChanged += OnSettingsChanged;
        Engine.SnapshotProduced += OnSnapshotProduced;
        _hardwareSensors.SnapshotProduced += OnHardwareSnapshot;
    }

    private void OnHardwareSnapshot(HardwareSnapshot snapshot)
    {
        _latestHardware = snapshot;   // cached for the session logger (scalar extracts only)
        PostToUi(DispatcherPriority.Background, () =>
        {
            if (_disposed) return;   // queued hardware callbacks can arrive after teardown
            System.ApplyHardware(snapshot);
            Overview.ApplyHardware(snapshot);
            Thermal.ApplyHardware(snapshot);
            AlertService.EvaluateHardware(snapshot);   // threshold alerts (toast + sound)
            Fans.ApplyHardware(snapshot);
        });
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Only persist when one of the two settings that are actually stored changes.
        // Network/Processes raise PropertyChanged for transient UI state every tick;
        // saving on those caused a synchronous disk write per tick on the UI thread.
        if (e.PropertyName == nameof(ProcessesViewModel.TreeMode))
        {
            _settings.TreeView = Processes.TreeMode;
            SettingsStore.Save(_settings);
        }
        else if (e.PropertyName == nameof(NetworkViewModel.ResolveNames))
        {
            _settings.ResolveDns = Network.ResolveNames;
            SettingsStore.Save(_settings);
        }
    }

    private void OnSnapshotProduced(SystemSnapshot snapshot)
    {
        PostToUi(DispatcherPriority.Background, () => ApplySnapshot(snapshot));
    }

    public void Start()
    {
        Engine.SetInterval(_settings.RefreshMs);
        Engine.Start();
        // ETW session start (~0.7 s elevated, measured) off the UI path - the
        // network flow card reads honestly "starting" until it lands.
        // A throwing start used to vanish into the discarded task: surface it
        // in the shell status instead of leaving the card stuck (audit 2026-12-16).
        _ = global::System.Threading.Tasks.Task.Run(() =>
        {
            try { Engine.StartSensors(); }
            catch (Exception ex)
            {
                PostToUi(DispatcherPriority.Background, () =>
                    StatusMessage = "network flow capture failed to start: " + ex.Message);
            }
        });
        _hardwareSensors.Start();
        StatusMessage = _selectedNav.Page.Message;
        StartupTiming.Mark("sampling started (sampler thread collects first-then-sleeps)");

        // Resume the web dashboard AFTER the first paint (deferred out of the
        // ctor: cert + netsh binding cost ~477 ms measured in startup.log).
        if (_webDashboardEnabled)
        {
            _dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed || !_webDashboardEnabled) return;
                ApplyWebDashboard();
                StartupTiming.Mark("web dashboard resumed (deferred, post-paint)");
            }), DispatcherPriority.Background);
        }
        // No inline initial Collect here - it used to run a FULL sweep (processes,
        // services, network, WMI deltas) on the UI thread, serialized against the
        // sampler thread's own first collect, freezing the first paint for the
        // ~2 s "blank canvas" at launch. The sampler delivers the first snapshot
        // through OnSnapshotProduced moments later; the shell renders immediately
        // with honest "—" placeholders until the data lands.
    }

    private void ApplySnapshot(SystemSnapshot snapshot)
    {
        if (_disposed) return;   // queued dispatcher callbacks can arrive after teardown
        if (!_firstSnapshotMarked)
        {
            _firstSnapshotMarked = true;
            StartupTiming.Mark("first data applied (UI was already live)");
        }
        _latestSnapshot = snapshot;
        SessionLogger.Record(snapshot, _latestHardware);   // rolling 1 Hz session log
        MiniHud.Update(snapshot, _latestHardware);          // mini HUD vitals (no-op while hidden)
        _web.Push(snapshot, _latestHardware);               // Phase 6 web dashboard (1 Hz, no-op while off)
        ApplyPage(_selectedNav.Page, snapshot);

        SelfFootprint = $"self {Format.Percent(snapshot.Self.CpuPercent, 2)} · {Format.Bytes(snapshot.Self.WorkingSetBytes)} · {snapshot.Self.Threads} threads";
        TimestampText = snapshot.Timestamp.ToLocalTime().ToString("HH:mm:ss");

        CpuTelemetryText = snapshot.Cpu.OverallPercent.ToString("0.0") + "%";
        RamTelemetryText = snapshot.Memory.UsedPercent.ToString("0.0") + "%";
        double sent = snapshot.Network.TotalSentRate;
        double recv = snapshot.Network.TotalReceivedRate;
        if (!snapshot.Network.FlowActive && snapshot.Network.Adapters.Count > 0)
        {
            sent = snapshot.Network.Adapters.Sum(a => a.SentRate);
            recv = snapshot.Network.Adapters.Sum(a => a.ReceivedRate);
        }
        NetTelemetryText = Format.Rate(sent + recv);

        // Uptime from the system tick counter (ms since boot) — no extra telemetry needed.
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        UptimeText = up.TotalDays >= 1
            ? $"UP {(int)up.TotalDays}d {up.Hours:D2}:{up.Minutes:D2}"
            : $"UP {up.Hours:D2}:{up.Minutes:D2}:{up.Seconds:D2}";

        // Services are enumerated lazily (only on the Services page), so only count them when present.
        FleetText = snapshot.Services.Count > 0
            ? $"P {snapshot.Processes.Count} · SVC {snapshot.Services.Count} · CONN {snapshot.Network.Connections.Count}"
            : $"P {snapshot.Processes.Count} · CONN {snapshot.Network.Connections.Count}";
    }

    private void RebuildAccentOptions()
    {
        var skin = ThemeService.Skins.FirstOrDefault(s => s.Id == ThemeService.CurrentSkinId) ?? ThemeService.Skins[0];
        var autoBrush = new LinearGradientBrush(
            MixToWhite(skin.Muted, 0.25),
            skin.Accent,
            new Point(0, 0), new Point(1, 1));
        autoBrush.Freeze();

        var options = new List<AccentOption>
        {
            new AccentOption { Brush = autoBrush, Hex = null, Tooltip = "Skin default" }
        };
        foreach (var hex in ThemeService.Accents.Skip(1))
        {
            if (hex is null) continue;
            var brush = Frozen((Color)ColorConverter.ConvertFromString(hex)!);
            options.Add(new AccentOption { Brush = brush, Hex = hex, Tooltip = hex });
        }

        foreach (var o in options)
            o.IsActive = o.IsAuto ? _settings.Accent is null : string.Equals(o.Hex, _settings.Accent, StringComparison.OrdinalIgnoreCase);

        Accents = options;
    }

    /// <summary>Rebuilds the fine-tunable colour roles from the active skin's defaults plus any
    /// saved overrides, so the swatches reflect the current effective colours. Accent is omitted —
    /// it has its own dedicated accent picker, so listing it here would create competing controls.</summary>
    private void RebuildColorRoles()
    {
        var skin = ActiveSkin();
        var roles = new List<ColorRoleOption>
        {
            new() { Role = "Bg", Label = "BACKGROUND", Hint = "The canvas gradient behind every card." },
            new() { Role = "Panel", Label = "PANEL", Hint = "Card surfaces, gauge faces and panels move together." },
            new() { Role = "Text", Label = "TEXT", Hint = "Primary text and readings." },
            new() { Role = "Muted", Label = "MUTED", Hint = "Secondary labels and units." },
            new() { Role = "Amber", Label = "AMBER", Hint = "Warning states — gauges turn amber near a threshold." },
            new() { Role = "Danger", Label = "DANGER", Hint = "Critical-alert colour — only visible when a sensor hits critical (e.g. high temp)." },
        };
        foreach (var r in roles)
        {
            _settings.ColorOverrides.TryGetValue(r.Role, out var hex);
            r.Swatch = Frozen(TryParseHex(hex, out var c) ? c : SkinColor(skin, r.Role));
        }
        ColorRoles = roles;
        SelectedColorRole = roles[0];
    }

    private SkinDefinition ActiveSkin()
        => ThemeService.Skins.FirstOrDefault(s => s.Id == ThemeService.CurrentSkinId) ?? ThemeService.Skins[0];

    /// <summary>Reload the saved layout-preset names into the popup list.</summary>
    private void RefreshPresets() => PresetNames = OverviewLayoutStore.PresetNames();

    private void ReapplyTheme() =>
        ThemeService.Apply(ThemeService.CurrentSkinId, _settings.Accent, ThemeService.CurrentDisplayFace, _settings.ColorOverrides);

    /// <summary>The skin's own colour for a fine-tune role (used for the swatch when no override is set).</summary>
    private static Color SkinColor(SkinDefinition s, string role) => role switch
    {
        "Bg" => s.Bg,
        "Panel" => s.Panel,
        "Text" => s.Text,
        "Muted" => s.Muted,
        "Accent" => s.Accent,
        "Amber" => s.Amber,
        "Danger" => s.Danger,
        _ => s.Text
    };

    private static bool TryParseHex(string? hex, out Color color)
    {
        color = Colors.Transparent;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        try { color = (Color)ColorConverter.ConvertFromString(hex.Trim()); return true; }
        catch { return false; }
    }

    /// <summary>Colour-theme dropdown options: the preset table with preview swatches.
    /// "Custom Accent" previews the CURRENT effective pair, not a fixed hue.</summary>
    private static IReadOnlyList<ColorThemeOption> BuildColorThemeOptions()
    {
        var list = new List<ColorThemeOption>();
        foreach (var t in ThemeService.ColorThemes)
        {
            Color accent, secondary;
            if (t.Id == "custom")
            {
                var skin = ThemeService.Skins.FirstOrDefault(s => s.Id == ThemeService.CurrentSkinId)
                           ?? ThemeService.CurrentSkin;
                accent = ThemeService.ResolveAccent(skin);
                secondary = ThemeService.ResolveSecondary(skin);
            }
            else
            {
                accent = t.AccentHex is not null ? ThemeService.Parse(t.AccentHex) : ThemeService.CurrentSkin.Accent;
                secondary = t.SecondaryHex is not null ? ThemeService.Parse(t.SecondaryHex) : ThemeService.CurrentSkin.Blue;
            }
            list.Add(new ColorThemeOption
            {
                Id = t.Id,
                Name = t.Name,
                AccentSwatch = Frozen(accent),
                SecondarySwatch = Frozen(secondary)
            });
        }
        return list;
    }

    /// <summary>Curated colour-picker palette: a neutral ramp (white → black) plus a full hue
    /// range, as frozen brushes. These are the clickable swatches applied to the selected role.</summary>
    private static IReadOnlyList<Brush> BuildPalette()
    {
        string[] hexes =
        {
            // Neutrals: white → black
            "#FFFFFF", "#F2F5F7", "#D5DDE5", "#A8B4C0", "#7A8794", "#4A5560", "#2A323C", "#161B22", "#000000",
            // Hues: warm → cool
            "#FF2A85", "#FF453A", "#FF7A45", "#FF9830", "#FFB020", "#FFD60A",
            "#A8E03C", "#34C759", "#00E5C0", "#00F0FF", "#4FA9FF", "#2563EB",
            "#5E5CE6", "#A855F7", "#FF375F"
        };
        var list = new List<Brush>(hexes.Length);
        foreach (var h in hexes)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h));
            b.Freeze();
            list.Add(b);
        }
        return list;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color MixToWhite(Color color, double t) => Color.FromRgb(
        (byte)Math.Round(color.R + (255 - color.R) * t),
        (byte)Math.Round(color.G + (255 - color.G) * t),
        (byte)Math.Round(color.B + (255 - color.B) * t));

    private void ApplyPage(PageViewModelBase page, SystemSnapshot snapshot)
    {
        if (page == Overview) Overview.Apply(snapshot);
        else if (page == Processes) Processes.Apply(snapshot.Processes);
        else if (page == Network) Network.Apply(snapshot.Network);
        else if (page == Memory) Memory.Apply(snapshot);
        else if (page == Services && snapshot.Services.Count > 0) Services.Apply(snapshot.Services);
        else if (page == System) System.Apply(snapshot);
        else if (page == Disks) Disks.Apply(snapshot);
    }

    public void SaveSettings() => SettingsStore.Save(_settings);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Engine.SnapshotProduced -= OnSnapshotProduced;
        Processes.PropertyChanged -= OnSettingsChanged;
        Network.PropertyChanged -= OnSettingsChanged;
        _hardwareSensors.SnapshotProduced -= OnHardwareSnapshot;
        _hardwareSensors.Dispose();
        _web.Dispose();
        Engine.Dispose();
    }
}

using System.Collections.ObjectModel;
using Rackster.App.Models;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

/// <summary>One volume card: capacity gauge + free/total + live per-volume traffic.</summary>
public sealed class DiskVolumeRow : ObservableObject
{
    public required string Name { get; init; }

    private string _label = "";
    public string Label { get => _label; set => SetProperty(ref _label, value); }

    private string _typeText = "";
    public string TypeText { get => _typeText; set => SetProperty(ref _typeText, value); }

    private double _usedPercent;
    public double UsedPercent { get => _usedPercent; set => SetProperty(ref _usedPercent, value); }

    private string _usedText = "—";
    public string UsedText { get => _usedText; set => SetProperty(ref _usedText, value); }

    private string _freeText = "—";
    public string FreeText { get => _freeText; set => SetProperty(ref _freeText, value); }

    private string _totalText = "—";
    public string TotalText { get => _totalText; set => SetProperty(ref _totalText, value); }

    private string _readText = "N/A";
    public string ReadText { get => _readText; set => SetProperty(ref _readText, value); }

    private string _writeText = "N/A";
    public string WriteText { get => _writeText; set => SetProperty(ref _writeText, value); }

    public void Update(VolumeInfo v)
    {
        Label = v.Label;
        TypeText = v.DriveType;
        UsedPercent = v.UsedPercent;
        UsedText = $"{v.UsedPercent:0.#}%";
        FreeText = Format.Bytes(v.FreeBytes);
        TotalText = Format.Bytes(v.TotalBytes);
        ReadText = v.TrafficAvailable ? Format.Rate(v.ReadBytesPerSecond) : "N/A";
        WriteText = v.TrafficAvailable ? Format.Rate(v.WriteBytesPerSecond) : "N/A";
    }
}

/// <summary>
/// Dedicated storage page: per-volume capacity gauges plus live read/write
/// traffic — totals with history sparklines, and per-volume rates from PDH
/// LogicalDisk counters (rebuilt automatically when the volume set changes).
/// Volumes whose counters cannot be added show N/A, never a fabricated zero.
/// </summary>
public sealed class DisksViewModel : PageViewModelBase
{
    public override string Title => "Disks";
    public override string Subtitle => "Capacity and live traffic per volume";

    public ObservableCollection<DiskVolumeRow> Volumes { get; } = new();

    // --- SMART disk health (WMI; queried once at startup + on demand) --------
    public ObservableCollection<DiskHealthInfo> HealthDisks { get; } = new();

    private string _healthStatusText = "SMART · NOT QUERIED";
    public string HealthStatusText { get => _healthStatusText; private set => SetProperty(ref _healthStatusText, value); }

    private bool _healthBusy;
    public bool HealthBusy { get => _healthBusy; private set => SetProperty(ref _healthBusy, value); }

    public RelayCommand RefreshHealthCommand { get; }

    public DisksViewModel()
    {
        RefreshHealthCommand = new RelayCommand(RefreshHealth);
        RefreshHealth();   // one-shot background query at startup; WMI is slow, never on the tick path
    }

    private void RefreshHealth()
    {
        if (HealthBusy) return;
        HealthBusy = true;
        HealthStatusText = "SMART · QUERYING…";
        Task.Run(() =>
        {
            List<DiskHealthInfo> health;
            string? collectError = null;
            try { health = DiskHealthService.Collect(); }
            catch (Exception ex) { health = new List<DiskHealthInfo>(); collectError = ex.Message; }

            void Finish()
            {
                HealthDisks.Clear();
                foreach (DiskHealthInfo h in health) HealthDisks.Add(h);
                HealthBusy = false;
                // A WMI failure must not read as "no disks" - say which it was
                // (audit 2026-12-16).
                HealthStatusText = health.Count == 0
                    ? (collectError is null ? "SMART · NO DATA" : "SMART · WMI FAILED · " + collectError)
                    : $"SMART · {health.Count} PHYSICAL · {DateTime.Now:HH:mm:ss}";
            }

            // Reset HealthBusy even when the dispatcher is gone: a stuck busy
            // flag disables every future SMART refresh for the process
            // lifetime (audit 2026-12-16).
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null) { HealthBusy = false; return; }   // shutting down: nobody reads it
            try { dispatcher.BeginInvoke(new Action(Finish)); }
            catch { HealthBusy = false; }
        });
    }

    private const int HistoryLength = 90;
    private double[] _readHistory = new double[HistoryLength];
    private double[] _writeHistory = new double[HistoryLength];
    // SetProperty-backed: Roll returns a NEW array each tick, so the sparkline
    // bindings actually receive a PropertyChanged. Plain auto-props never fired
    // and froze the read/write history strips at their zero-filled initializers.
    private double[] _readValues = new double[HistoryLength];
    public double[] ReadValues { get => _readValues; private set => SetProperty(ref _readValues, value); }
    private double[] _writeValues = new double[HistoryLength];
    public double[] WriteValues { get => _writeValues; private set => SetProperty(ref _writeValues, value); }

    private string _readText = "—";
    public string ReadText { get => _readText; private set => SetProperty(ref _readText, value); }

    private string _writeText = "—";
    public string WriteText { get => _writeText; private set => SetProperty(ref _writeText, value); }

    private string _statusText = "AWAITING COUNTERS";
    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }

    private double[] _volumeTrafficValues = Array.Empty<double>();
    private string[] _volumeTrafficLabels = Array.Empty<string>();
    public double[] VolumeTrafficValues { get => _volumeTrafficValues; private set => SetProperty(ref _volumeTrafficValues, value); }
    public string[] VolumeTrafficLabels { get => _volumeTrafficLabels; private set => SetProperty(ref _volumeTrafficLabels, value); }

    private bool _volumeTrafficIdle;
    public bool VolumeTrafficIdle { get => _volumeTrafficIdle; private set => SetProperty(ref _volumeTrafficIdle, value); }

    public void Apply(SystemSnapshot snapshot)
    {
        var disk = snapshot.Disk;

        ReadText = disk.CountersAvailable ? Format.Rate(disk.ReadBytesPerSecond) : "N/A";
        WriteText = disk.CountersAvailable ? Format.Rate(disk.WriteBytesPerSecond) : "N/A";
        StatusText = disk.CountersAvailable ? "PDH LIVE" : "NO PDH COUNTERS";

        _readHistory = Roll(_readHistory, disk.ReadBytesPerSecond);
        _writeHistory = Roll(_writeHistory, disk.WriteBytesPerSecond);
        ReadValues = _readHistory;
        WriteValues = _writeHistory;

        var existing = new Dictionary<string, DiskVolumeRow>();
        foreach (var r in Volumes) existing[r.Name] = r;
        var seen = new HashSet<string>();
        foreach (var v in disk.Volumes)
        {
            seen.Add(v.Name);
            if (existing.TryGetValue(v.Name, out var row)) row.Update(v);
            else
            {
                var fresh = new DiskVolumeRow { Name = v.Name };
                fresh.Update(v);
                Volumes.Add(fresh);
            }
        }
        foreach (var stale in Volumes.Where(r => !seen.Contains(r.Name)).ToList())
            Volumes.Remove(stale);

        VolumeTrafficValues = disk.Volumes
            .Select(v => v.TrafficAvailable ? (v.ReadBytesPerSecond + v.WriteBytesPerSecond) / 1_000_000.0 : 0)
            .ToArray();
        VolumeTrafficLabels = disk.Volumes
            .Select(v => string.IsNullOrWhiteSpace(v.Label) ? v.Name : v.Label)
            .ToArray();
        // Honest idle state: every volume below the measurable floor (< 0.1 MB/s)
        // renders no bars — say so instead of showing an apparently broken chart.
        VolumeTrafficIdle = VolumeTrafficValues.Length > 0 && VolumeTrafficValues.All(v => v < 0.1);

        SetMessage(disk.CountersAvailable
            ? $"{disk.Volumes.Count} volumes · capacity gauges + per-volume PDH traffic."
            : "Volume capacity live; PDH traffic counters unavailable.");
    }

    private static double[] Roll(double[] history, double value)
    {
        var next = new double[history.Length];
        Array.Copy(history, 1, next, 0, history.Length - 1);
        next[^1] = value;
        return next;
    }
}
using System.IO;
using Rackster.App.Models;

namespace Rackster.App.Services;

public sealed class DiskService : IDisposable
{
    private readonly PdhSampler _pdh = new();
    private bool _pdhReady;

    // Per-volume traffic counters (LogicalDisk). Rebuilt only when the volume set
    // changes; volumes whose counters cannot be added report no traffic and the
    // UI shows N/A (TrafficAvailable) — never a fabricated zero.
    private PdhSampler? _volPdh;
    private readonly Dictionary<string, (string Read, string Write)> _volKeys = new(StringComparer.OrdinalIgnoreCase);
    private string _volSignature = "";

    public DiskService()
    {
        _pdhReady = _pdh.Initialize(
            ("Read", @"\PhysicalDisk(_Total)\Disk Read Bytes/sec"),
            ("Write", @"\PhysicalDisk(_Total)\Disk Write Bytes/sec"));
    }

    public DiskSnapshot Sample()
    {
        var volumes = new List<VolumeInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
                    continue;

                string label = "";
                try { label = drive.VolumeLabel; } catch { }
                volumes.Add(new VolumeInfo
                {
                    Name = drive.Name.TrimEnd('\\'),
                    Label = label,
                    DriveType = drive.DriveType.ToString(),
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace
                });
            }
            catch
            {
                // Skip inaccessible or detached volumes.
            }
        }

        double read = 0, write = 0;
        bool countersAvailable = false;
        if (_pdhReady)
        {
            var values = _pdh.Collect();
            countersAvailable = values.Count > 0;
            if (values.TryGetValue("Read", out double r)) read = Math.Max(0, r);
            if (values.TryGetValue("Write", out double w)) write = Math.Max(0, w);
        }

        EnsureVolumeCounters(volumes);
        if (_volPdh is not null)
        {
            var volValues = _volPdh.Collect();
            foreach (var v in volumes)
            {
                if (!_volKeys.TryGetValue(v.Name, out var keys)) continue;
                // TrafficAvailable must mean "a real sample exists": PdhSampler
                // .Collect() returns an empty dictionary on the first tick of a
                // rebuilt query or after a collect failure, and the 0 B/s
                // rendered from that is the fabricated zero this class promises
                // never to show (audit 2026-12-16).
                bool hasSample = volValues.ContainsKey(keys.Read) || volValues.ContainsKey(keys.Write);
                v.TrafficAvailable = _volPdh.Available && hasSample;
                v.ReadBytesPerSecond = volValues.TryGetValue(keys.Read, out double vr) ? Math.Max(0, vr) : 0;
                v.WriteBytesPerSecond = volValues.TryGetValue(keys.Write, out double vw) ? Math.Max(0, vw) : 0;
            }
        }

        return new DiskSnapshot
        {
            ReadBytesPerSecond = read,
            WriteBytesPerSecond = write,
            CountersAvailable = countersAvailable,
            Volumes = volumes
        };
    }

    private void EnsureVolumeCounters(List<VolumeInfo> volumes)
    {
        string sig = string.Join(",", volumes.Select(v => v.Name));
        if (sig == _volSignature) return;
        _volSignature = sig;

        _volPdh?.Dispose();
        _volPdh = null;
        _volKeys.Clear();

        var counters = new List<(string Key, string Path)>();
        foreach (var v in volumes)
        {
            string readKey = $"R@{v.Name}";
            string writeKey = $"W@{v.Name}";
            counters.Add((readKey, $@"\LogicalDisk({v.Name})\Disk Read Bytes/sec"));
            counters.Add((writeKey, $@"\LogicalDisk({v.Name})\Disk Write Bytes/sec"));
            _volKeys[v.Name] = (readKey, writeKey);
        }
        if (counters.Count > 0)
        {
            var pdh = new PdhSampler();
            if (pdh.Initialize(counters.ToArray())) _volPdh = pdh;
            else pdh.Dispose();
        }
    }

    public void Dispose()
    {
        _volPdh?.Dispose();
        _pdh.Dispose();
    }
}

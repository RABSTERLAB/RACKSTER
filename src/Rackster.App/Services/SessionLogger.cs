using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Rackster.App.Models;

namespace Rackster.App.Services;

/// <summary>
/// Rolling session log: one row per second of the key telemetry (CPU, memory,
/// up to 4 GPUs, network, disk, DRAM bandwidth, self footprint) into a capped
/// ring buffer (~4 h at 1 Hz). Unavailable counters stay EMPTY internally -
/// never fabricated zeros.
///
/// EXPORT writes TWO files:
///   1. the chosen path - a human-readable SESSION REPORT: one section per
///      subsystem (CPU, MEMORY, each detected GPU by name, NETWORK, DISK,
///      DRAM, RACKSTER SELF) with Average / Max / Max-at / Min and transfer
///      totals - the "what happened in this session" view;
///   2. "&lt;name&gt;-raw.csv" next to it - the 1 Hz sample data with readable
///      headers for charts and deeper analysis.
/// Both are UTF-8 with BOM so Excel opens them cleanly (units incl. °C).
/// </summary>
public static class SessionLogger
{
    private const int MaxRows = 14400;              // ~4 hours at 1 Hz
    private const int GpuSlots = 4;                 // adaptive 1-4 GPU support
    private static readonly TimeSpan Cadence = TimeSpan.FromMilliseconds(950);

    private static readonly Queue<LogRow> _rows = new();
    private static readonly object _gate = new();
    private static DateTime _lastLog = DateTime.MinValue;

    private sealed class LogRow
    {
        public DateTime Timestamp;
        public double CpuPercent, CpuKernel, CpuUser, CpuClockMhz;
        public double? CpuTempC, CpuPowerW;
        public double MemUsedGb, MemUsedPct, MemCommitGb, PageFaultsS;
        public int GpuCount;
        public readonly double?[] GpuLoad = new double?[GpuSlots];
        public readonly double?[] GpuTempC = new double?[GpuSlots];
        public readonly double?[] GpuClockMhz = new double?[GpuSlots];
        public readonly double?[] GpuVramUsedGb = new double?[GpuSlots];
        public readonly double?[] GpuVramTotalGb = new double?[GpuSlots];
        public readonly double?[] GpuPowerW = new double?[GpuSlots];
        public readonly string[] GpuNames = new string[GpuSlots];
        public double NetSentBps, NetRecvBps;
        public double DiskReadMbps, DiskWriteMbps;
        public bool DiskAvailable;
        public double DramTotalBps;
        public bool DramLive;
        public double SelfCpuPct, SelfWsMb;
        public int SelfThreads;
    }

    public static int RowCount { get { lock (_gate) return _rows.Count; } }

    /// <summary>Record one row (UI thread - called from ApplySnapshot). Throttled
    /// to 1 Hz because the telemetry engine ticks faster than the log cadence.</summary>
    public static void Record(SystemSnapshot s, HardwareSnapshot? hw)
    {
        try
        {
            DateTime now = DateTime.Now;
            if (now - _lastLog < Cadence) return;
            _lastLog = now;

            var row = new LogRow
            {
                Timestamp = s.Timestamp.ToLocalTime(),
                CpuPercent = s.Cpu.OverallPercent,
                CpuKernel = s.Cpu.KernelPercent,
                CpuUser = s.Cpu.UserPercent,
                CpuClockMhz = s.Cpu.CurrentMhz,
                CpuTempC = hw?.CpuTemperature,
                CpuPowerW = hw?.CpuPackagePower,
                MemUsedGb = s.Memory.UsedBytes / 1073741824.0,
                MemUsedPct = s.Memory.UsedPercent,
                MemCommitGb = s.Memory.CommitBytes / 1073741824.0,
                PageFaultsS = s.Memory.PageFaultsPerSecond,
                NetSentBps = s.Network.TotalSentRate,
                NetRecvBps = s.Network.TotalReceivedRate,
                DiskReadMbps = s.Disk.ReadBytesPerSecond / 1048576.0,
                DiskWriteMbps = s.Disk.WriteBytesPerSecond / 1048576.0,
                DiskAvailable = s.Disk.CountersAvailable,
                DramTotalBps = s.Bandwidth.TotalBytesPerSecond,
                DramLive = s.Bandwidth.Live,
                SelfCpuPct = s.Self.CpuPercent,
                SelfWsMb = s.Self.WorkingSetBytes / 1048576.0,
                SelfThreads = s.Self.Threads,
            };

            IReadOnlyList<GpuInfo>? gpus = hw?.Gpus;
            if (gpus is not null)
            {
                row.GpuCount = Math.Min(GpuSlots, gpus.Count);
                for (int i = 0; i < row.GpuCount; i++)
                {
                    GpuInfo g = gpus[i];
                    row.GpuNames[i] = g.Name;
                    row.GpuLoad[i] = g.LoadPercent;
                    row.GpuTempC[i] = g.TempC;
                    row.GpuClockMhz[i] = g.CoreClockMHz;
                    row.GpuVramUsedGb[i] = g.VramUsedMB.HasValue ? g.VramUsedMB.Value / 1024.0 : null;
                    row.GpuVramTotalGb[i] = g.VramTotalMB.HasValue ? g.VramTotalMB.Value / 1024.0 : null;
                    row.GpuPowerW[i] = g.PowerW;
                }
            }

            lock (_gate)
            {
                _rows.Enqueue(row);
                while (_rows.Count > MaxRows) _rows.Dequeue();
            }
        }
        catch
        {
            // Logging must never take the telemetry down.
        }
    }

    // ---------------------------------------------------------------- export --

    private static string Num(double? v, string fmt) =>
        v.HasValue && double.IsFinite(v.Value) ? v.Value.ToString(fmt, CultureInfo.InvariantCulture) : "";

    private static string Num(double v, string fmt) =>
        double.IsFinite(v) ? v.ToString(fmt, CultureInfo.InvariantCulture) : "";

    private sealed class Stat
    {
        public double Avg, Max, Min;
        public DateTime MaxAt;
        public int Count;
    }

    private static Stat Calc(List<LogRow> rows, Func<LogRow, double?> sel)
    {
        var st = new Stat { Min = double.MaxValue };
        double sum = 0;
        foreach (LogRow r in rows)
        {
            if (sel(r) is not double d || !double.IsFinite(d)) continue;
            sum += d;
            if (st.Count == 0 || d > st.Max) { st.Max = d; st.MaxAt = r.Timestamp; }
            if (d < st.Min) st.Min = d;
            st.Count++;
        }
        if (st.Count > 0) st.Avg = sum / st.Count;
        else st.Min = 0;
        return st;
    }

    private static string StatLine(string label, Stat st, string fmt)
    {
        if (st.Count == 0) return $"{label},no data,,,";
        return string.Join(",", new[]
        {
            label,
            st.Avg.ToString(fmt, CultureInfo.InvariantCulture),
            st.Max.ToString(fmt, CultureInfo.InvariantCulture),
            st.MaxAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            st.Min.ToString(fmt, CultureInfo.InvariantCulture),
        });
    }

    /// <summary>Write the session report to <paramref name="path"/> and the raw
    /// 1 Hz data to "&lt;name&gt;-raw.csv" beside it. The message always describes
    /// the outcome.</summary>
    public static bool Export(string path, out string message)
    {
        try
        {
            List<LogRow> rows;
            lock (_gate) rows = new List<LogRow>(_rows);

            if (rows.Count == 0)
            {
                message = "No samples buffered yet - the session log records at 1 Hz while the app runs.";
                return false;
            }

            string dir = Path.GetDirectoryName(path) ?? ".";
            string rawPath = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + "-raw.csv");
            var bom = new UTF8Encoding(true);

            // ---------------- human-readable session report ----------------
            var sb = new StringBuilder(16 * 1024);
            double durationSec = (rows[rows.Count - 1].Timestamp - rows[0].Timestamp).TotalSeconds;
            string duration = durationSec >= 3600
                ? $"{(int)(durationSec / 3600)}:{(int)(durationSec / 60) % 60:00}:{(int)durationSec % 60:00}"
                : $"{(int)(durationSec / 60)}:{(int)durationSec % 60:00}";

            sb.Append("RACKSTER SESSION LOG\r\n");
            sb.Append($"Generated,{DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n");
            sb.Append($"Session start,{rows[0].Timestamp:yyyy-MM-dd HH:mm:ss}\r\n");
            sb.Append($"Session end,{rows[rows.Count - 1].Timestamp:yyyy-MM-dd HH:mm:ss}\r\n");
            sb.Append($"Duration,{duration}\r\n");
            sb.Append($"Samples,{rows.Count.ToString("N0", CultureInfo.InvariantCulture)} (1 per second)\r\n");

            void MetricHeader(string title)
            {
                sb.Append("\r\n").Append(title).Append("\r\n");
                sb.Append("Metric,Average,Max,Max at,Min\r\n");
            }

            MetricHeader("CPU");
            sb.Append(StatLine("Load %", Calc(rows, r => r.CpuPercent), "0.0")).Append("\r\n");
            sb.Append(StatLine("Kernel %", Calc(rows, r => r.CpuKernel), "0.0")).Append("\r\n");
            sb.Append(StatLine("User %", Calc(rows, r => r.CpuUser), "0.0")).Append("\r\n");
            sb.Append(StatLine("Clock MHz", Calc(rows, r => r.CpuClockMhz > 0 ? r.CpuClockMhz : (double?)null), "0")).Append("\r\n");
            sb.Append(StatLine("Temp °C", Calc(rows, r => r.CpuTempC), "0.0")).Append("\r\n");
            sb.Append(StatLine("Package power W", Calc(rows, r => r.CpuPowerW), "0.0")).Append("\r\n");

            MetricHeader("MEMORY");
            sb.Append(StatLine("Used GB", Calc(rows, r => r.MemUsedGb), "0.00")).Append("\r\n");
            sb.Append(StatLine("Used %", Calc(rows, r => r.MemUsedPct), "0.0")).Append("\r\n");
            sb.Append(StatLine("Commit GB", Calc(rows, r => r.MemCommitGb), "0.0")).Append("\r\n");
            sb.Append(StatLine("Page faults /s", Calc(rows, r => r.PageFaultsS), "0")).Append("\r\n");

            for (int i = 0; i < GpuSlots; i++)
            {
                int idx = i;
                if (!rows.Any(r => r.GpuCount > idx)) continue;
                string gpuName = rows.Select(r => r.GpuNames[idx]).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? $"GPU {idx}";
                MetricHeader($"GPU {i} - {gpuName}");
                sb.Append(StatLine("Load %", Calc(rows, r => r.GpuLoad[idx]), "0.0")).Append("\r\n");
                sb.Append(StatLine("Temp °C", Calc(rows, r => r.GpuTempC[idx]), "0.0")).Append("\r\n");
                sb.Append(StatLine("Clock MHz", Calc(rows, r => r.GpuClockMhz[idx] is > 0 ? r.GpuClockMhz[idx] : (double?)null), "0")).Append("\r\n");
                sb.Append(StatLine("VRAM used GB", Calc(rows, r => r.GpuVramUsedGb[idx]), "0.00")).Append("\r\n");
                sb.Append(StatLine("VRAM total GB", Calc(rows, r => r.GpuVramTotalGb[idx]), "0.00")).Append("\r\n");
                sb.Append(StatLine("Power W", Calc(rows, r => r.GpuPowerW[idx]), "0.0")).Append("\r\n");
            }

            MetricHeader("NETWORK");
            Stat sent = Calc(rows, r => r.NetSentBps);
            Stat recv = Calc(rows, r => r.NetRecvBps);
            sb.Append(StatLine("Sent B/s", sent, "0")).Append("\r\n");
            sb.Append(StatLine("Received B/s", recv, "0")).Append("\r\n");
            if (sent.Count > 0)
                sb.Append($"Sent total MB,≈{sent.Avg * durationSec / 1e6:0.0} (average x duration),,\r\n");
            if (recv.Count > 0)
                sb.Append($"Received total MB,≈{recv.Avg * durationSec / 1e6:0.0} (average x duration),,\r\n");

            MetricHeader("DISK");
            if (rows.Any(r => r.DiskAvailable))
            {
                Stat rd = Calc(rows, r => r.DiskAvailable ? r.DiskReadMbps : (double?)null);
                Stat wr = Calc(rows, r => r.DiskAvailable ? r.DiskWriteMbps : (double?)null);
                sb.Append(StatLine("Read MB/s", rd, "0.0")).Append("\r\n");
                sb.Append(StatLine("Write MB/s", wr, "0.0")).Append("\r\n");
                if (rd.Count > 0)
                    sb.Append($"Read total GB,≈{rd.Avg * durationSec / 1024.0:0.00} (average x duration),,\r\n");
                if (wr.Count > 0)
                    sb.Append($"Write total GB,≈{wr.Avg * durationSec / 1024.0:0.00} (average x duration),,\r\n");
            }
            else
            {
                sb.Append("Disk counters,no data,,,\r\n");
            }

            MetricHeader("DRAM BANDWIDTH");
            Stat dram = Calc(rows, r => r.DramLive ? r.DramTotalBps : (double?)null);
            sb.Append(StatLine("Total B/s (live samples)", dram, "0")).Append("\r\n");
            sb.Append($"Live samples,{dram.Count.ToString(CultureInfo.InvariantCulture)} of {rows.Count.ToString(CultureInfo.InvariantCulture)},,\r\n");

            MetricHeader("RACKSTER SELF");
            sb.Append(StatLine("CPU %", Calc(rows, r => r.SelfCpuPct), "0.00")).Append("\r\n");
            sb.Append(StatLine("Working set MB", Calc(rows, r => r.SelfWsMb), "0")).Append("\r\n");
            sb.Append(StatLine("Threads", Calc(rows, r => r.SelfThreads), "0")).Append("\r\n");

            sb.Append("\r\nRaw 1 Hz data: ").Append(Path.GetFileName(rawPath)).Append("\r\n");
            File.WriteAllText(path, sb.ToString(), bom);

            // ---------------- raw 1 Hz data (readable headers) ----------------
            var raw = new StringBuilder(64 * 1024);
            raw.Append("Time,CPU %,CPU kernel %,CPU user %,CPU clock MHz,CPU temp °C,CPU package power W,");
            raw.Append("RAM used GB,RAM used %,RAM commit GB,Page faults /s,GPU count");
            for (int i = 0; i < GpuSlots; i++)
                raw.Append($",GPU {i} load %,GPU {i} temp °C,GPU {i} clock MHz,GPU {i} VRAM used GB,GPU {i} VRAM total GB,GPU {i} power W");
            raw.Append(",Net sent B/s,Net recv B/s,Disk read MB/s,Disk write MB/s,DRAM total B/s,DRAM live,");
            raw.Append("Rackster CPU %,Rackster RAM MB,Rackster threads\r\n");

            void R(string s) => raw.Append(s).Append(',');

            foreach (LogRow r in rows)
            {
                R(r.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
                R(Num(r.CpuPercent, "0.0"));
                R(Num(r.CpuKernel, "0.0"));
                R(Num(r.CpuUser, "0.0"));
                R(Num(r.CpuClockMhz, "0"));
                R(Num(r.CpuTempC, "0.0"));
                R(Num(r.CpuPowerW, "0.0"));
                R(Num(r.MemUsedGb, "0.00"));
                R(Num(r.MemUsedPct, "0.0"));
                R(Num(r.MemCommitGb, "0.0"));
                R(Num(r.PageFaultsS, "0.0"));
                R(r.GpuCount.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < GpuSlots; i++)
                {
                    R(Num(r.GpuLoad[i], "0.0"));
                    R(Num(r.GpuTempC[i], "0.0"));
                    R(Num(r.GpuClockMhz[i], "0"));
                    R(Num(r.GpuVramUsedGb[i], "0.00"));
                    R(Num(r.GpuVramTotalGb[i], "0.00"));
                    R(Num(r.GpuPowerW[i], "0.0"));
                }
                R(Num(r.NetSentBps, "0"));
                R(Num(r.NetRecvBps, "0"));
                R(r.DiskAvailable ? Num(r.DiskReadMbps, "0.0") : "");
                R(r.DiskAvailable ? Num(r.DiskWriteMbps, "0.0") : "");
                R(r.DramLive ? Num(r.DramTotalBps, "0") : "");
                R(r.DramLive ? "1" : "0");
                R(Num(r.SelfCpuPct, "0.00"));
                R(Num(r.SelfWsMb, "0.0"));
                raw.Append(r.SelfThreads.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            }
            File.WriteAllText(rawPath, raw.ToString(), bom);

            message = $"Session report: {rows.Count.ToString("N0", CultureInfo.InvariantCulture)} samples " +
                      $"({rows[0].Timestamp:HH:mm:ss} to {rows[rows.Count - 1].Timestamp:HH:mm:ss}) " +
                      $"-> {Path.GetFileName(path)}; raw 1 Hz data -> {Path.GetFileName(rawPath)}";
            return true;
        }
        catch (Exception ex)
        {
            message = "Export failed: " + ex.Message;
            return false;
        }
    }
}
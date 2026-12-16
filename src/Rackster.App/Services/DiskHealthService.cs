using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;

namespace Rackster.App.Services;

/// <summary>SMART-derived health row for one physical disk. Every counter is
/// nullable: a source that doesn't expose one shows an honest em-dash, never a
/// fabricated value. StatusLevel: 0 healthy · 1 caution · 2 failure · -1 no data.</summary>
public sealed class DiskHealthInfo
{
    public required string DeviceId { get; init; }
    public string Model { get; set; } = "";
    public string SubtitleText { get; set; } = "";
    public string SerialLine { get; set; } = "";

    // Raw readings from whichever sources the machine exposes.
    public double? TemperatureC { get; set; }
    public double? WearPercent { get; set; }
    public double? PowerOnHours { get; set; }
    public long? StartStopCycles { get; set; }
    public bool? PredictFailure { get; set; }
    public string? HealthStatus { get; set; }   // "Healthy" / "Warning" / "Unhealthy" (Storage module)

    // Display strings + trigger levels (set by Finalize).
    public string TempText { get; set; } = "—";
    public string WearText { get; set; } = "—";
    public string PowerText { get; set; } = "—";
    public string CyclesText { get; set; } = "—";
    public string StatusText { get; set; } = "NO SMART DATA";
    public int StatusLevel { get; set; } = -1;
    public int TempLevel { get; set; } = -1;
}

/// <summary>
/// SMART-derived disk health. Multi-source by necessity - no single WMI class
/// covers every machine:
///   1. Win32_DiskDrive                     - physical inventory (model/iface/size)
///   2. MSFT_PhysicalDisk (storage module)  - HealthStatus + serial/firmware, matched
///      by normalized FriendlyName (consumed on match so identical drive names get
///      their own serials)
///   3. MSStorageDriver_FailurePredictStatus - ATA predict-failure, matched via the
///      Ven_/Prod_ tokens inside InstanceName (those names carry the device name,
///      NOT a PHYSICALDRIVE# path)
///   4. StorageReliabilityCounter (root\wmi) + MSFT_StorageReliabilityCounter
///      (storage module)                    - temperature/wear/power-on hours/cycles
///      where the machine exposes them (absent on some Win11 builds - honest nulls)
/// Every stage appends evidence to disk-health-diagnostics.log. BLOCKING (WMI can
/// take seconds): call from a background thread. Nothing hardware-specific.
/// </summary>
public static class DiskHealthService
{
    private sealed class CounterRow
    {
        public int Index;
        public string? DeviceId;
        public double? TemperatureC, WearPercent, PowerOnHours;
        public long? StartStopCycles;
    }

    public static List<DiskHealthInfo> Collect()
    {
        var disks = new List<DiskHealthInfo>();
        try
        {
            using var search = new ManagementObjectSearcher(
                "SELECT DeviceID, Model, InterfaceType, MediaType, Size FROM Win32_DiskDrive");
            using ManagementObjectCollection col = search.Get();
            foreach (ManagementObject mo in col)
            {
                using (mo)
                {
                    disks.Add(new DiskHealthInfo
                    {
                        DeviceId = PropString(mo, "DeviceID") ?? "",
                        Model = Clean(mo, "Model"),
                        SubtitleText = BuildSubtitle(Clean(mo, "InterfaceType"), Clean(mo, "MediaType"), ToULong(Prop(mo, "Size"))),
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Diag("inventory FAILED: " + ex.Message);
            return disks;
        }
        Diag($"inventory: {disks.Count} physical disks");

        AttachPhysicalDisks(disks);
        AttachFailurePredict(disks);
        AttachReliabilityCounters(disks);
        foreach (DiskHealthInfo d in disks) Finalize(d);
        return disks;
    }

    // --- source 2: Storage module physical disks (health + serial + firmware) --

    private static void AttachPhysicalDisks(List<DiskHealthInfo> disks)
    {
        try
        {
            using var search = new ManagementObjectSearcher(
                @"\\.\root\microsoft\windows\storage",
                "SELECT FriendlyName, HealthStatus, SerialNumber, FirmwareVersion FROM MSFT_PhysicalDisk");
            var pool = new List<(string Norm, object? HealthRaw, string Serial, string Fw)>();
            using (ManagementObjectCollection col = search.Get())
            {
                foreach (ManagementObject mo in col)
                {
                    using (mo)
                        pool.Add((Norm(PropString(mo, "FriendlyName") ?? ""),
                                  Prop(mo, "HealthStatus"),
                                  PropString(mo, "SerialNumber") ?? "",
                                  PropString(mo, "FirmwareVersion") ?? ""));
                }
            }

            int matched = 0;
            foreach (DiskHealthInfo d in disks)
            {
                string n = Norm(d.Model);
                int hit = pool.FindIndex(p => p.Norm.Length >= 3 && p.Norm == n);
                if (hit < 0 && n.Length >= 4) hit = pool.FindIndex(p => p.Norm.Contains(n));
                if (hit < 0) hit = pool.FindIndex(p => p.Norm.Length >= 4 && n.Contains(p.Norm));
                if (hit < 0) continue;

                (string _, object? healthRaw, string serial, string fw) = pool[hit];
                pool.RemoveAt(hit);   // consume: identical drive names get their own serials
                // HealthStatus arrives as a STRING on some WMI paths and as a NUMERIC
                // enum (0/1/2) on the legacy System.Management path - resolve both,
                // and log the raw truth per drive (the `as string` null-out caused the
                // 8x NO SMART DATA split on 2026-12-10).
                string health = ResolveHealth(healthRaw);
                if (health.Length > 0) d.HealthStatus = health;
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(serial)) parts.Add($"S/N {serial}");
                if (!string.IsNullOrEmpty(fw)) parts.Add($"FW {fw}");
                d.SerialLine = string.Join(" · ", parts);
                matched++;
                Diag($"pd[{d.Model}]: health-raw='{healthRaw}' ({healthRaw?.GetType().Name ?? "null"}) -> '{health}' serial={(serial.Length > 0 ? "yes" : "no")}");
            }
            Diag($"physical-disks: matched={matched}/{disks.Count} (unmatched pool entries: {pool.Count})");
        }
        catch (Exception ex)
        {
            Diag("physical-disks FAILED: " + ex.Message);
        }
    }

    // --- source 3: ATA predict-failure (InstanceName carries Ven_/Prod_ tokens) -

    private static void AttachFailurePredict(List<DiskHealthInfo> disks)
    {
        try
        {
            using var search = new ManagementObjectSearcher(
                @"\\.\root\wmi", "SELECT * FROM MSStorageDriver_FailurePredictStatus");
            var used = new HashSet<DiskHealthInfo>();
            int matched = 0;
            int instances = 0;
            using (ManagementObjectCollection col = search.Get())
            {
                foreach (ManagementObject mo in col)
                {
                    using (mo)
                    {
                        instances++;
                        string inst = PropString(mo, "InstanceName") ?? PropString(mo, "Name") ?? "";
                        bool? pf = ToBool(Prop(mo, "PredictFailure"));
                        if (pf is null || inst.Length == 0) continue;

                        Match ven = Regex.Match(inst, @"Ven_([^\\&]*)");
                        Match prod = Regex.Match(inst, @"Prod_([^\\&]*)");
                        foreach (Match m in new[] { ven, prod })
                        {
                            if (!m.Success) continue;
                            string token = Norm(m.Groups[1].Value);
                            if (token.Length < 4) continue;
                            DiskHealthInfo? d = disks.FirstOrDefault(x =>
                            {
                                if (used.Contains(x)) return false;
                                string n = Norm(x.Model);
                                return n.Length >= 4 && (n == token || n.Contains(token) || token.Contains(n));
                            });
                            if (d is null) continue;
                            d.PredictFailure = pf;
                            used.Add(d);
                            matched++;
                            break;
                        }
                    }
                }
            }
            Diag($"predict-failure: instances={instances} matched={matched}/{disks.Count}");
        }
        catch (Exception ex)
        {
            Diag("predict-failure FAILED: " + ex.Message);
        }
    }

    // --- source 4: reliability counters (temperature/wear/hours/cycles) --------

    private static void AttachReliabilityCounters(List<DiskHealthInfo> disks)
    {
        QueryCounters(@"\\.\root\wmi", "StorageReliabilityCounter", disks);
        QueryCounters(@"\\.\root\microsoft\windows\storage", "MSFT_StorageReliabilityCounter", disks);
    }

    private static void QueryCounters(string scope, string className, List<DiskHealthInfo> disks)
    {
        var rows = new List<CounterRow>();
        try
        {
            using var search = new ManagementObjectSearcher(scope, $"SELECT * FROM {className}");
            using ManagementObjectCollection col = search.Get();
            int i = 0;
            foreach (ManagementObject mo in col)
            {
                using (mo)
                {
                    rows.Add(new CounterRow
                    {
                        Index = i++,
                        DeviceId = PropString(mo, "DeviceID"),
                        TemperatureC = ToDouble(FirstProp(mo, "Temperature")),
                        WearPercent = ToDouble(FirstProp(mo, "Wear")),
                        PowerOnHours = ToDouble(FirstProp(mo, "PowerOnHours")),
                        StartStopCycles = ToLong(FirstProp(mo, "StartStopCycles", "StartStopCycleCount")),
                    });
                }
            }
        }
        catch
        {
            Diag($"counters[{className}]: class absent/denied - honest nulls");
            return;
        }

        int applied = 0;
        foreach (CounterRow c in rows)
        {
            DiskHealthInfo? target = null;
            if (!string.IsNullOrEmpty(c.DeviceId))
                target = disks.Find(d => string.Equals(d.DeviceId, c.DeviceId, StringComparison.OrdinalIgnoreCase));
            // Positional fallback when the class doesn't report DeviceIDs but the
            // counts line up exactly (one counter instance per physical disk).
            if (target is null && rows.Count == disks.Count && c.Index >= 0 && c.Index < disks.Count)
                target = disks[c.Index];
            if (target is null) continue;

            if (c.TemperatureC.HasValue) target.TemperatureC = c.TemperatureC;
            if (c.WearPercent.HasValue) target.WearPercent = c.WearPercent;
            if (c.PowerOnHours.HasValue) target.PowerOnHours = c.PowerOnHours;
            if (c.StartStopCycles.HasValue) target.StartStopCycles = c.StartStopCycles;
            applied++;
        }
        Diag($"counters[{className}]: rows={rows.Count} applied={applied}");
    }

    // --- status + display -------------------------------------------------------

    /// <summary>HealthStatus arrives as a string ("Healthy") on some WMI paths and
    /// as a numeric enum on the legacy System.Management path - resolve both.
    /// Numeric codes per the MSFT_PhysicalDisk spec: 0=Healthy, 1=Warning,
    /// 2=Unhealthy, 5=Unknown (verified against Microsoft Learn + live WMI on
    /// this fleet 2026-12-16: every healthy disk reports 0).</summary>
    private static string ResolveHealth(object? raw)
    {
        if (raw is null) return "";
        if (raw is string s) return s.Trim();
        if (raw is byte b) return MapHealthCode(b);
        if (raw is sbyte sb) return MapHealthCode(sb);
        if (raw is ushort us) return MapHealthCode(us);
        if (raw is short sh) return MapHealthCode(sh);
        if (raw is uint ui) return MapHealthCode(ui);
        if (raw is int i) return MapHealthCode(i);
        if (raw is ulong ul) return MapHealthCode((long)ul);
        if (raw is long l) return MapHealthCode(l);
        return raw.ToString() ?? "";
    }

    private static string MapHealthCode(long code) => code switch
    {
        0 => "Healthy",
        1 => "Warning",
        2 => "Unhealthy",
        // MSFT_PhysicalDisk spec: 5 = Unknown (audit 2026-12-16 - the raw code
        // used to leak into the UI as "5").
        5 => "Unknown",
        _ => code.ToString(CultureInfo.InvariantCulture),
    };

    private static void Finalize(DiskHealthInfo d)
    {
        d.TempLevel = d.TemperatureC is double t ? (t >= 70 ? 2 : t >= 60 ? 1 : 0) : -1;
        d.TempText = d.TemperatureC is double tt ? $"{tt:0}°C" : "—";
        d.WearText = d.WearPercent is double w ? $"{w:0}%" : "—";
        d.PowerText = d.PowerOnHours is double ph
            ? (ph >= 1000 ? $"{ph / 1000.0:0.1}k h" : $"{ph:0} h")
            : "—";
        d.CyclesText = d.StartStopCycles is long sc ? sc.ToString("N0") : "—";

        string health = d.HealthStatus ?? "";
        bool anyCounter = d.TemperatureC.HasValue || d.WearPercent.HasValue
                       || d.PowerOnHours.HasValue || d.StartStopCycles.HasValue;

        if (d.PredictFailure == true) { d.StatusLevel = 2; d.StatusText = "PREDICT FAILURE"; }
        else if (health.Equals("Unhealthy", StringComparison.OrdinalIgnoreCase)) { d.StatusLevel = 2; d.StatusText = "UNHEALTHY"; }
        else if (health.Equals("Warning", StringComparison.OrdinalIgnoreCase)) { d.StatusLevel = 1; d.StatusText = "WARNING"; }
        else if (d.WearPercent is double ww && ww >= 90) { d.StatusLevel = 1; d.StatusText = "WEAR HIGH"; }
        else if (d.TemperatureC is double t2 && t2 >= 70) { d.StatusLevel = 1; d.StatusText = "TEMPERATURE HIGH"; }
        else if (health.Equals("Healthy", StringComparison.OrdinalIgnoreCase) || d.PredictFailure == false)
        { d.StatusLevel = 0; d.StatusText = "HEALTHY"; }
        else if (anyCounter)
        {
            // Counters exist but no source reported a health verdict: showing
            // HEALTHY off a temperature alone would fabricate the exact
            // verdict this class promises never to make (audit 2026-12-16).
            d.StatusLevel = -1;
            d.StatusText = "NO HEALTH VERDICT";
        }
        else { d.StatusLevel = -1; d.StatusText = "NO SMART DATA"; }
    }

    // --- defensive WMI helpers ---------------------------------------------------

    private static void Diag(string line)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rackster", "disk-health-diagnostics.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, DateTime.Now.ToString("O") + "  " + line + Environment.NewLine);
        }
        catch { /* diagnostics are best-effort */ }
    }

    /// <summary>Normalize for matching: lowercase, drop spaces/underscores/hyphens
    /// (device names are truncated/rearranged differently across WMI classes).</summary>
    private static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var buf = new char[s.Length];
        int n = 0;
        foreach (char c in s)
        {
            if (c is ' ' or '_' or '-') continue;
            buf[n++] = char.ToLowerInvariant(c);
        }
        return new string(buf, 0, n);
    }

    private static string Clean(ManagementObject mo, string name) => (PropString(mo, name) ?? "").Trim();

    private static object? Prop(ManagementObject mo, string name) =>
        mo.Properties[name] != null ? mo[name] : null;

    private static object? FirstProp(ManagementObject mo, params string[] names)
    {
        foreach (string name in names)
            if (mo.Properties[name] != null) return mo[name];
        return null;
    }

    private static string? PropString(ManagementObject mo, string name) => Prop(mo, name) as string;

    private static double? ToDouble(object? v) => v switch
    {
        double d => d,
        ulong u => u,
        uint ui => ui,
        ushort us => us,
        long l => l,
        int i => i,
        short s => s,
        _ => null,
    };

    private static long? ToLong(object? v) => v switch
    {
        long l => l,
        int i => i,
        ulong u => (long)u,
        uint ui => (long)ui,
        _ => null,
    };

    private static ulong ToULong(object? v) => v switch
    {
        ulong u => u,
        uint ui => ui,
        long l => (ulong)Math.Max(0, l),
        int i => (ulong)Math.Max(0, i),
        _ => 0UL,
    };

    private static bool? ToBool(object? v) => v is bool b ? b : null;

    private static string BuildSubtitle(string iface, string media, ulong size)
    {
        string sizeText = size >= 1_000_000_000_000UL
            ? $"{size / 1e12:0.0} TB"
            : size >= 1_000_000_000UL ? $"{size / 1e9:0} GB" : "";
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(iface)) parts.Add(iface);
        if (!string.IsNullOrEmpty(media)) parts.Add(media);
        if (sizeText.Length > 0) parts.Add(sizeText);
        return string.Join(" · ", parts);
    }
}
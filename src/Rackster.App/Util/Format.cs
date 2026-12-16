using System.Globalization;

namespace Rackster.App.Util;

public static class Format
{
    private static readonly string[] ByteUnits = { "B", "KB", "MB", "GB", "TB", "PB" };

    public static string Bytes(long value) => Bytes((ulong)Math.Max(0, value));

    public static string Bytes(ulong value)
    {
        double v = value;
        int unit = 0;
        while (v >= 1024 && unit < ByteUnits.Length - 1)
        {
            v /= 1024;
            unit++;
        }
        // InvariantCulture everywhere (audit 2026-12-16): Percent/Number
        // already forced it while these relied on the ambient culture - on a
        // comma-decimal locale the same UI rendered "45.0%" next to "1,5 GB".
        // One convention across every display helper.
        return unit == 0
            ? $"{v.ToString("0", CultureInfo.InvariantCulture)} {ByteUnits[unit]}"
            : $"{v.ToString("0.0", CultureInfo.InvariantCulture)} {ByteUnits[unit]}";
    }

    public static string Rate(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond)) return "—";
        double v = Math.Max(0, bytesPerSecond);
        int unit = 0;
        while (v >= 1024 && unit < ByteUnits.Length - 1)
        {
            v /= 1024;
            unit++;
        }
        string suffix = unit == 0 ? "B/s" : $"{ByteUnits[unit]}/s";
        return unit == 0
            ? $"{v.ToString("0", CultureInfo.InvariantCulture)} {suffix}"
            : $"{v.ToString("0.0", CultureInfo.InvariantCulture)} {suffix}";
    }

    public static string Percent(double value, int decimals = 1)
    {
        if (!double.IsFinite(value)) return "—";
        int d = Math.Clamp(decimals, 0, 7);
        string format = d == 0 ? "0" : "0." + new string('0', d);
        return value.ToString(format, CultureInfo.InvariantCulture) + "%";
    }

    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string Mhz(uint value) => value == 0 ? "—" : $"{(value / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)} GHz";
    public static string Mhz(double value) => value <= 0 ? "—" : $"{(value / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)} GHz";

    public static string LinkSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0) return "—";
        double g = bitsPerSecond / 1_000_000_000.0;
        return g >= 1
            ? $"{g.ToString("0.0", CultureInfo.InvariantCulture)} Gbps"
            : $"{(bitsPerSecond / 1_000_000.0).ToString("0", CultureInfo.InvariantCulture)} Mbps";
    }

    // Windows priority-class bases: IDLE=4, BELOW_NORMAL=6, NORMAL=7,
    // ABOVE_NORMAL=10, HIGH=13, TIME_CRITICAL=15, REALTIME=24. The old
    // buckets called 6 "Low" - a class Windows does not have - and swept
    // 16-23 into Realtime (audit 2026-12-16).
    public static string PriorityLabel(int basePriority) => basePriority switch
    {
        <= 4 => "Idle",
        <= 6 => "Below normal",
        <= 9 => "Normal",
        <= 12 => "Above normal",
        <= 14 => "High",
        15 => "Time critical",
        _ => "Realtime"
    };

    public static string Endpoint(string address, int port)
    {
        if (string.IsNullOrEmpty(address)) return "—";
        if (address.Contains(':')) return $"[{address}]:{port}";
        return $"{address}:{port}";
    }
}

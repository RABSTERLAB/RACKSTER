namespace Rackster.App.Models;

/// <summary>One readable hardware sensor value.</summary>
public sealed class SensorReading
{
    public required string Name { get; init; }
    public required string Category { get; init; }   // Temperature | Fan | Power | Voltage | Clock | Load
    public required string Source { get; init; }      // CPU | GPU 0 | GPU 1 | Motherboard
    public double? Value { get; init; }
    public string? Unit { get; init; }
    public bool IsElevated { get; init; }
}

/// <summary>One detected graphics card with the metrics the Overview GPU card shows.
/// Every metric is nullable: a vendor or driver that doesn't expose one leaves it null and
/// the UI shows an honest em-dash — never a fabricated number. The name is the driver-reported
/// marketing name captured at runtime (no machine- or vendor-specific hardcoding).</summary>
public sealed class GpuInfo
{
    public required string Source { get; init; }   // "GPU 0", "GPU 1" …
    public required string Name { get; init; }      // driver-reported marketing name
    public double? CoreClockMHz { get; init; }
    public double? MemClockMHz { get; init; }
    public double? VramUsedMB { get; init; }
    public double? VramFreeMB { get; init; }
    public double? VramTotalMB { get; init; }
    public double? LoadPercent { get; init; }
    public double? TempC { get; init; }
    public double? PowerW { get; init; }
}

/// <summary>A snapshot of all hardware sensor readings, refreshed on the sensor poll cadence.</summary>
public sealed class HardwareSnapshot
{
    public bool Available { get; init; }
    public bool Elevated { get; init; }
    public string StatusText { get; init; } = "";
    public IReadOnlyList<SensorReading> Sensors { get; init; } = Array.Empty<SensorReading>();

    /// <summary>Structured per-GPU metrics for the Overview GPU card. Empty when no GPU is detected.</summary>
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = Array.Empty<GpuInfo>();

    // Convenience lookups used by the UI.
    public double? CpuTemperature => Find("Temperature", "CPU");
    public double? CpuPackagePower => Find("Power", "CPU");
    public double? CpuVoltage => Find("Voltage", "CPU");
    public double? CpuClock => Find("Clock", "CPU");
    public IReadOnlyList<SensorReading> GpuTemperatures => Where("Temperature", s => s.Source.StartsWith("GPU"));
    public IReadOnlyList<SensorReading> GpuFans => Where("Fan", s => s.Source.StartsWith("GPU"));
    public IReadOnlyList<SensorReading> GpuPower => Where("Power", s => s.Source.StartsWith("GPU"));
    public IReadOnlyList<SensorReading> MotherboardFans => Where("Fan", s => s.Source == "Motherboard");
    public IReadOnlyList<SensorReading> MotherboardTemperatures => Where("Temperature", s => s.Source == "Motherboard");

    private double? Find(string category, string source)
    {
        foreach (var s in Sensors)
            if (s.Category == category && s.Source == source && s.Value is { } v) return v;
        return null;
    }

    private IReadOnlyList<SensorReading> Where(string category, Func<SensorReading, bool> predicate)
    {
        var list = new List<SensorReading>();
        foreach (var s in Sensors)
            if (s.Category == category && predicate(s)) list.Add(s);
        return list;
    }
}
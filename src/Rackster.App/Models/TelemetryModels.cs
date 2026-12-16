namespace Rackster.App.Models;

public sealed class ProcessInfo
{
    public int Pid { get; init; }
    public int ParentPid { get; init; }
    public string Name { get; init; } = "";
    public double CpuPercent { get; init; }
    public long WorkingSetBytes { get; init; }
    public long PrivateBytes { get; init; }
    public int Threads { get; init; }
    public int Handles { get; init; }
    public int BasePriority { get; init; }
    public DateTime? StartTime { get; init; }
    public long CreateTime { get; init; }
    public string PriorityLabel { get; init; } = "";
}

public sealed class ServiceInfo
{
    public string Name { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string State { get; init; } = "";
    public string StartType { get; init; } = "";
    public int ProcessId { get; init; }
    public bool CanStart { get; init; }
    public bool CanStop { get; init; }
}

public sealed class VolumeInfo
{
    public string Name { get; init; } = "";
    public string Label { get; init; } = "";
    public string DriveType { get; init; } = "";
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
    // Clamped: AvailableFreeSpace can exceed TotalSize on thin-provisioned /
    // quota-adjusted volumes, and a negative gauge reading is nonsense (audit
    // 2026-12-16).
    public double UsedPercent => TotalBytes <= 0 ? 0
        : Math.Clamp((TotalBytes - FreeBytes) * 100.0 / TotalBytes, 0, 100);

    // Per-volume PDH traffic (LogicalDisk counters). TrafficAvailable marks whether
    // counters for this volume were actually added — otherwise the UI shows N/A,
    // never a fabricated zero.
    public double ReadBytesPerSecond { get; set; }
    public double WriteBytesPerSecond { get; set; }
    public bool TrafficAvailable { get; set; }
}

public sealed class DiskSnapshot
{
    public double ReadBytesPerSecond { get; init; }
    public double WriteBytesPerSecond { get; init; }
    public bool CountersAvailable { get; init; }
    public IReadOnlyList<VolumeInfo> Volumes { get; init; } = Array.Empty<VolumeInfo>();
}

public sealed class CpuSnapshot
{
    public double OverallPercent { get; init; }
    public double KernelPercent { get; init; }
    public double UserPercent { get; init; }
    public double[] PerCorePercent { get; init; } = Array.Empty<double>();
    public int LogicalProcessors { get; init; }
    public int PhysicalCores { get; init; }
    public string ModelName { get; init; } = "";
    public uint NominalMhz { get; init; }
    public double CurrentMhz { get; init; }
}

public sealed class MemorySnapshot
{
    public ulong TotalBytes { get; init; }
    public ulong AvailableBytes { get; init; }
    public ulong UsedBytes { get; init; }
    public ulong CachedBytes { get; init; }
    public ulong FreeBytes { get; init; }
    public ulong CommitBytes { get; init; }
    public ulong CommitLimitBytes { get; init; }
    public double UsedPercent { get; init; }
    public double PageFaultsPerSecond { get; init; }
    public double PagesInputPerSecond { get; init; }
    public double PagesOutputPerSecond { get; init; }
    public ulong PageSize { get; init; }
    public bool PagingCountersAvailable { get; init; }
}

public sealed class AdapterInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Status { get; init; } = "";
    public long LinkSpeedBps { get; init; }
    public long SentBytes { get; init; }
    public long ReceivedBytes { get; init; }
    public double SentRate { get; init; }
    public double ReceivedRate { get; init; }
}

public sealed class ConnectionInfo
{
    public string Key { get; init; } = "";
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
    public string Protocol { get; init; } = "";
    public string LocalAddress { get; init; } = "";
    public int LocalPort { get; init; }
    public string RemoteAddress { get; init; } = "";
    public int RemotePort { get; init; }
    public string State { get; init; } = "";
    public long SentBytes { get; init; }
    public long ReceivedBytes { get; init; }
    public double SentRate { get; init; }
    public double ReceivedRate { get; init; }
    public DateTime LastSeen { get; init; }
}

public sealed class DestinationInfo
{
    public string Key { get; init; } = "";
    public int Pid { get; init; }
    public string ProcessName { get; init; } = "";
    public string Protocol { get; init; } = "";
    public string RemoteAddress { get; init; } = "";
    public int RemotePort { get; init; }
    public long SentBytes { get; init; }
    public long ReceivedBytes { get; init; }
    public double SentRate { get; init; }
    public double ReceivedRate { get; init; }
    public DateTime LastSeen { get; init; }
}

public sealed class BandwidthSnapshot
{
    public bool Live { get; init; }
    public double ReadBytesPerSecond { get; init; }
    public double WriteBytesPerSecond { get; init; }
    public double TotalBytesPerSecond { get; init; }
    public double TheoreticalPeakBytesPerSecond { get; init; }
    public string Source { get; init; } = "";
    public string Status { get; init; } = "";
    public string Detail { get; init; } = "";
    public double ProbeBytesPerSecond { get; init; }
    public bool ProbeAvailable { get; init; }
}

public sealed class NetworkSnapshot
{
    public IReadOnlyList<AdapterInfo> Adapters { get; init; } = Array.Empty<AdapterInfo>();
    public IReadOnlyList<ConnectionInfo> Connections { get; init; } = Array.Empty<ConnectionInfo>();
    public IReadOnlyList<DestinationInfo> Destinations { get; init; } = Array.Empty<DestinationInfo>();
    public bool ConnectionsAvailable { get; init; }
    public string ConnectionStatus { get; init; } = "";
    public bool FlowActive { get; init; }
    public string FlowStatus { get; init; } = "";
    public long TotalSentBytes { get; init; }
    public long TotalReceivedBytes { get; init; }
    public double TotalSentRate { get; init; }
    public double TotalReceivedRate { get; init; }
}

public sealed class SelfUsage
{
    public double CpuPercent { get; init; }
    public long WorkingSetBytes { get; init; }
    public int Threads { get; init; }
}

public sealed class SystemFacts
{
    public string CpuName { get; init; } = "";
    public string CpuVendor { get; init; } = "";
    public int PhysicalCores { get; init; }
    public int LogicalProcessors { get; init; }
    public uint NominalMhz { get; init; }
    public string OsDescription { get; init; } = "";
    public string MachineName { get; init; } = "";
    public string UserName { get; init; } = "";
    public bool IsElevated { get; init; }
    public ulong TotalMemoryBytes { get; init; }
    public IReadOnlyList<MemoryModuleInfo> MemoryModules { get; init; } = Array.Empty<MemoryModuleInfo>();
    public IReadOnlyList<VolumeInfo> Volumes { get; init; } = Array.Empty<VolumeInfo>();
    public IReadOnlyList<AdapterInfo> Adapters { get; init; } = Array.Empty<AdapterInfo>();
}

public sealed class MemoryModuleInfo
{
    public string Locator { get; init; } = "";
    public string Bank { get; init; } = "";
    public long SizeBytes { get; init; }
    public int SpeedMtps { get; init; }
    public int ConfiguredSpeedMtps { get; init; }
    public string MemoryType { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string PartNumber { get; init; } = "";
    public int DataWidth { get; init; }
    public int TotalWidth { get; init; }
}

public sealed class SystemSnapshot
{
    public DateTime Timestamp { get; init; }
    public CpuSnapshot Cpu { get; init; } = new();
    public MemorySnapshot Memory { get; init; } = new();
    public DiskSnapshot Disk { get; init; } = new();
    public NetworkSnapshot Network { get; init; } = new();
    public IReadOnlyList<ProcessInfo> Processes { get; init; } = Array.Empty<ProcessInfo>();
    public IReadOnlyList<ServiceInfo> Services { get; init; } = Array.Empty<ServiceInfo>();
    public BandwidthSnapshot Bandwidth { get; init; } = new();
    public SelfUsage Self { get; init; } = new();
}

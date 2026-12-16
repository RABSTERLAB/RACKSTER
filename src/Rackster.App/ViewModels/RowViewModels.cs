using System.Windows;
using Rackster.App.Models;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public sealed class ProcessRow : ObservableObject
{
    public int Pid { get; private set; }
    public int ParentPid { get; private set; }
    public long CreateTime { get; private set; }
    public string Name { get; private set; } = "";
    public double CpuPercent { get; private set; }
    public long WorkingSetBytes { get; private set; }
    public long PrivateBytes { get; private set; }
    public int Threads { get; private set; }
    public int Handles { get; private set; }
    public DateTime? StartTime { get; private set; }
    public string PriorityLabel { get; private set; } = "";
    public int Depth { get; private set; }
    public bool HasChildren { get; private set; }
    public bool IsExpanded { get; private set; }

    public string CpuText => Format.Percent(CpuPercent);
    public string MemoryText => Format.Bytes(WorkingSetBytes);
    public string PrivateText => Format.Bytes(PrivateBytes);
    public string ThreadsText => Threads.ToString();
    public string HandlesText => Handles.ToString();
    public string StartText => StartTime?.ToString("yyyy-MM-dd HH:mm") ?? "—";
    public Thickness Indent => new(Depth * 18, 0, 0, 0);
    public string ExpandGlyph => HasChildren ? (IsExpanded ? "▾" : "▸") : "";

    public void Update(ProcessInfo info, int depth, bool hasChildren, bool expanded)
    {
        Pid = info.Pid;
        ParentPid = info.ParentPid;
        CreateTime = info.CreateTime;
        Name = info.Name;
        CpuPercent = info.CpuPercent;
        WorkingSetBytes = info.WorkingSetBytes;
        PrivateBytes = info.PrivateBytes;
        Threads = info.Threads;
        Handles = info.Handles;
        StartTime = info.StartTime;
        PriorityLabel = info.PriorityLabel;
        Depth = depth;
        HasChildren = hasChildren;
        IsExpanded = expanded;
        RaiseAll();
    }

    public void SetTreeState(int depth, bool hasChildren, bool expanded)
    {
        if (Depth != depth)
        {
            Depth = depth;
            Raise(nameof(Depth));
            Raise(nameof(Indent));
        }
        if (HasChildren != hasChildren || IsExpanded != expanded)
        {
            HasChildren = hasChildren;
            IsExpanded = expanded;
            Raise(nameof(HasChildren));
            Raise(nameof(IsExpanded));
            Raise(nameof(ExpandGlyph));
        }
    }

    public override string ToString() => Name;
}

public sealed class AdapterRow : ObservableObject
{
    public string Id { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string LinkText { get; private set; } = "";
    public string SentRateText { get; private set; } = "";
    public string RecvRateText { get; private set; } = "";
    public string TotalSentText { get; private set; } = "";
    public string TotalRecvText { get; private set; } = "";

    public void Update(AdapterInfo info)
    {
        Id = info.Id;
        Name = info.Name;
        Description = info.Description;
        Status = info.Status;
        LinkText = Format.LinkSpeed(info.LinkSpeedBps);
        SentRateText = Format.Rate(info.SentRate);
        RecvRateText = Format.Rate(info.ReceivedRate);
        TotalSentText = Format.Bytes(info.SentBytes);
        TotalRecvText = Format.Bytes(info.ReceivedBytes);
        RaiseAll();
    }
}

public sealed class ConnectionRow : ObservableObject
{
    public string Key { get; private set; } = "";
    public int Pid { get; private set; }
    public string ProcessName { get; private set; } = "";
    public string Protocol { get; private set; } = "";
    public string Local { get; private set; } = "";
    public string Remote { get; private set; } = "";
    public string RemoteAddress { get; private set; } = "";
    public string State { get; private set; } = "";
    public string HostName { get; private set; } = "—";
    public string SentText { get; private set; } = "—";
    public string RecvText { get; private set; } = "—";
    public string RateText { get; private set; } = "—";
    public long SentBytes { get; private set; }
    public long ReceivedBytes { get; private set; }
    public long TotalBytes { get; private set; }
    public DateTime LastSeen { get; private set; }

    public void Update(ConnectionInfo info, string? host)
    {
        Key = info.Key;
        Pid = info.Pid;
        ProcessName = info.ProcessName;
        Protocol = info.Protocol;
        Local = Format.Endpoint(info.LocalAddress, info.LocalPort);
        Remote = info.RemotePort == 0 && info.RemoteAddress == "—"
            ? "—"
            : Format.Endpoint(info.RemoteAddress, info.RemotePort);
        RemoteAddress = info.RemoteAddress;
        State = info.State;
        HostName = string.IsNullOrWhiteSpace(host) ? "—" : host;
        SentBytes = info.SentBytes;
        ReceivedBytes = info.ReceivedBytes;
        TotalBytes = info.SentBytes + info.ReceivedBytes;
        SentText = info.SentBytes == 0 ? "—" : Format.Bytes(info.SentBytes);
        RecvText = info.ReceivedBytes == 0 ? "—" : Format.Bytes(info.ReceivedBytes);
        RateText = info.SentRate + info.ReceivedRate > 0
            ? Format.Rate(info.SentRate + info.ReceivedRate)
            : "—";
        LastSeen = info.LastSeen;
        RaiseAll();
    }

    public void SetHost(string? host)
    {
        HostName = string.IsNullOrWhiteSpace(host) ? "—" : host;
        RaiseAll();
    }
}

public sealed class DestinationRow : ObservableObject
{
    public string Key { get; private set; } = "";
    public int Pid { get; private set; }
    public string ProcessName { get; private set; } = "";
    public string Protocol { get; private set; } = "";
    public string Remote { get; private set; } = "";
    public string RemoteAddress { get; private set; } = "";
    public string HostName { get; private set; } = "—";
    public string SentText { get; private set; } = "—";
    public string RecvText { get; private set; } = "—";
    public string RateText { get; private set; } = "—";
    public string LastText { get; private set; } = "—";
    public long SentBytes { get; private set; }
    public long ReceivedBytes { get; private set; }
    public long TotalBytes { get; private set; }
    public DateTime LastSeen { get; private set; }

    public void Update(DestinationInfo info, string? host)
    {
        Key = info.Key;
        Pid = info.Pid;
        ProcessName = info.ProcessName;
        Protocol = info.Protocol;
        Remote = Format.Endpoint(info.RemoteAddress, info.RemotePort);
        RemoteAddress = info.RemoteAddress;
        HostName = string.IsNullOrWhiteSpace(host) ? "—" : host;
        SentBytes = info.SentBytes;
        ReceivedBytes = info.ReceivedBytes;
        TotalBytes = info.SentBytes + info.ReceivedBytes;
        SentText = info.SentBytes == 0 ? "—" : Format.Bytes(info.SentBytes);
        RecvText = info.ReceivedBytes == 0 ? "—" : Format.Bytes(info.ReceivedBytes);
        RateText = info.SentRate + info.ReceivedRate > 0
            ? Format.Rate(info.SentRate + info.ReceivedRate)
            : "—";
        LastSeen = info.LastSeen;
        LastText = info.LastSeen.ToLocalTime().ToString("HH:mm:ss");
        RaiseAll();
    }

    public void SetHost(string? host)
    {
        HostName = string.IsNullOrWhiteSpace(host) ? "—" : host;
        RaiseAll();
    }
}

public sealed class ServiceRow : ObservableObject
{
    public string Name { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public string StateText { get; private set; } = "";
    public string StartType { get; private set; } = "";
    public int ProcessId { get; private set; }
    public bool CanStart { get; private set; }
    public bool CanStop { get; private set; }

    public void Update(ServiceInfo info)
    {
        Name = info.Name;
        DisplayName = info.DisplayName;
        StateText = info.State;
        StartType = info.StartType;
        ProcessId = info.ProcessId;
        CanStart = info.CanStart;
        CanStop = info.CanStop;
        RaiseAll();
    }
}

public sealed class CoreRow : ObservableObject
{
    public int Index { get; private set; }
    public double Usage { get; private set; }
    public string UsageText => double.IsFinite(Usage) ? Format.Percent(Usage) : "—";

    public void Update(int index, double usage)
    {
        if (Index == index && Usage.Equals(usage)) return;
        Index = index;
        Usage = usage;
        RaiseAll();
    }
}

public sealed class MemoryModuleRow
{
    public string Locator { get; init; } = "";
    public string Bank { get; init; } = "";
    public string SizeText { get; init; } = "";
    public string SpeedText { get; init; } = "";
    public string TypeText { get; init; } = "";
    public string Manufacturer { get; init; } = "";
    public string PartNumber { get; init; } = "";
}

public sealed class VolumeRow : ObservableObject
{
    public string Name { get; private set; } = "";
    public string Label { get; private set; } = "";
    public string Type { get; private set; } = "";
    public string TotalText { get; private set; } = "";
    public string FreeText { get; private set; } = "";
    public string UsedText { get; private set; } = "";
    public double UsedPercent { get; private set; }

    public void Update(VolumeInfo info)
    {
        Name = info.Name;
        Label = info.Label;
        Type = info.DriveType;
        TotalText = Format.Bytes(info.TotalBytes);
        FreeText = Format.Bytes(info.FreeBytes);
        UsedText = Format.Percent(info.UsedPercent, 1);
        UsedPercent = info.UsedPercent;
        RaiseAll();
    }
}

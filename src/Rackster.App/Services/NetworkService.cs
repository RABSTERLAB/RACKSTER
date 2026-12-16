using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Rackster.App.Models;
using Rackster.App.Native;

namespace Rackster.App.Services;

public sealed class NetworkService
{
    private readonly object _sync = new();
    private readonly Dictionary<string, (long Sent, long Received, DateTime Wall)> _adapterPrevious = new();

    public NetworkSnapshot Sample(IReadOnlyDictionary<int, string> processNames, TrafficSnapshot traffic)
    {
        lock (_sync)
        {
            var adapters = SampleAdapters(out bool anyRateSample);
            var connections = new List<ConnectionInfo>(256);
            bool available = true;
            string status = "";

            try
            {
                QueryTcp(connections, processNames, traffic);
                QueryUdp(connections, processNames, traffic);
            }
            catch (Exception ex)
            {
                available = false;
                status = ex.Message;
            }

            var destinations = traffic.Destinations
                .Select(d => new DestinationInfo
                {
                    Key = d.Key,
                    Pid = d.Pid,
                    ProcessName = NameFor(processNames, d.Pid),
                    Protocol = d.Protocol,
                    RemoteAddress = d.RemoteAddress,
                    RemotePort = d.RemotePort,
                    SentBytes = d.SentBytes,
                    ReceivedBytes = d.ReceivedBytes,
                    SentRate = d.SentRate,
                    ReceivedRate = d.ReceivedRate,
                    LastSeen = d.LastSeen
                })
                .ToList();

            // Without ETW byte flow (standard user), still expose the IP Helper
            // endpoints as destinations so the screen is not a dead end.
            if (destinations.Count == 0)
            {
                destinations = connections
                    .Where(c => c.RemotePort > 0 && c.RemoteAddress != "—" && !IsLoopback(c.RemoteAddress))
                    .GroupBy(c => new { c.Pid, c.Protocol, c.RemoteAddress, c.RemotePort })
                    .Select(g => new DestinationInfo
                    {
                        Key = $"endpoint|{g.Key.Pid}|{g.Key.Protocol}|{g.Key.RemoteAddress}|{g.Key.RemotePort}",
                        Pid = g.Key.Pid,
                        ProcessName = g.First().ProcessName,
                        Protocol = g.Key.Protocol,
                        RemoteAddress = g.Key.RemoteAddress,
                        RemotePort = g.Key.RemotePort,
                        SentBytes = 0,
                        ReceivedBytes = 0,
                        SentRate = 0,
                        ReceivedRate = 0,
                        LastSeen = g.Max(c => c.LastSeen)
                    })
                    .OrderByDescending(d => d.LastSeen)
                    .ToList();
            }

            return new NetworkSnapshot
            {
                Adapters = adapters,
                Connections = connections,
                Destinations = destinations,
                ConnectionsAvailable = available,
                ConnectionStatus = status,
                FlowActive = traffic.Active,
                FlowStatus = traffic.Status,
                TotalSentBytes = traffic.TotalSentBytes,
                TotalReceivedBytes = traffic.TotalReceivedBytes,
                // Headline throughput = physical adapter link rates — ground truth
                // that never depends on the ETW session. The per-flow ETW capture
                // can come up "active" yet receive zero events on some machines;
                // a silent session must never render "0 B/s" on a busy link.
                // Fall back to the ETW totals when NO adapter produced a real rate
                // sample (stats API failing outright) - adapters.Count > 0 alone
                // summed a wall of failed reads as 0 B/s on a busy link (audit
                // 2026-12-16). A genuinely idle link still sums to a true 0.
                TotalSentRate = anyRateSample ? adapters.Sum(a => a.SentRate) : traffic.TotalSentRate,
                TotalReceivedRate = anyRateSample ? adapters.Sum(a => a.ReceivedRate) : traffic.TotalReceivedRate
            };
        }
    }

    private List<AdapterInfo> SampleAdapters(out bool anyRateSample)
    {
        var result = new List<AdapterInfo>();
        // True once any adapter produced a real delta sample this tick - the
        // headline-rate fallback keys on this, not on adapters.Count (audit
        // 2026-12-16: failed stats reads summed to a wall of zeros).
        anyRateSample = false;
        DateTime now = DateTime.UtcNow;

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                continue;
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.Speed <= 0)
                continue;
            if (ni.Description.Contains("WAN Miniport", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("Pseudo", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("Switch Extension", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("Virtual Adapter", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("QoS Packet Scheduler", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("WFP", StringComparison.OrdinalIgnoreCase) ||
                ni.Description.Contains("Filter Driver", StringComparison.OrdinalIgnoreCase) ||
                ni.Name.Contains("Kernel Debug", StringComparison.OrdinalIgnoreCase))
                continue;

            long sent = 0, received = 0;
            bool statsOk = false;
            try
            {
                var stats = ni.GetIPStatistics();
                sent += stats.BytesSent;
                received += stats.BytesReceived;
                statsOk = true;
            }
            catch { }

            double sentRate = 0, recvRate = 0;
            if (statsOk)
            {
                if (_adapterPrevious.TryGetValue(ni.Id, out var prev))
                {
                    double seconds = (now - prev.Wall).TotalSeconds;
                    if (seconds > 0.05)
                    {
                        sentRate = Math.Max(0, sent - prev.Sent) / seconds;
                        recvRate = Math.Max(0, received - prev.Received) / seconds;
                        anyRateSample = true;
                    }
                }
                // Cache only real samples: storing (0,0) after a failed read makes
                // the NEXT good sample compute its delta from zero -> GB/s spikes.
                _adapterPrevious[ni.Id] = (sent, received, now);
            }

            result.Add(new AdapterInfo
            {
                Id = ni.Id,
                Name = ni.Name,
                Description = ni.Description,
                Status = ni.OperationalStatus.ToString(),
                LinkSpeedBps = ni.Speed > 0 ? ni.Speed : 0,
                SentBytes = sent,
                ReceivedBytes = received,
                SentRate = sentRate,
                ReceivedRate = recvRate
            });
        }

        foreach (var id in _adapterPrevious.Keys.ToList())
        {
            if (!result.Any(a => a.Id == id)) _adapterPrevious.Remove(id);
        }

        return result.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void QueryTcp(List<ConnectionInfo> output, IReadOnlyDictionary<int, string> names, TrafficSnapshot traffic)
    {
        QueryTcpFamily(output, names, traffic, NativeMethods.AF_INET);
        QueryTcpFamily(output, names, traffic, NativeMethods.AF_INET6);
    }

    private void QueryTcpFamily(List<ConnectionInfo> output, IReadOnlyDictionary<int, string> names, TrafficSnapshot traffic, int family)
    {
        int size = 0;
        uint status = NativeMethods.GetExtendedTcpTable(
            IntPtr.Zero, ref size, false, family, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);

        if (status != NativeMethods.ERROR_INSUFFICIENT_BUFFER || size <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            status = NativeMethods.GetExtendedTcpTable(
                buffer, ref size, false, family, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
            if (status != NativeMethods.NO_ERROR) return;

            int count = Marshal.ReadInt32(buffer);
            if (count <= 0) return;

            int offset = 4;
            if (family == NativeMethods.AF_INET)
            {
                int rowSize = Marshal.SizeOf<NativeMethods.MIB_TCPROW_OWNER_PID>();
                // Defensive: a count inconsistent with the table size would read
                // PtrToStructure past the AllocHGlobal block (uncatchable AV).
                if ((long)count * rowSize + 4 > size) return;
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<NativeMethods.MIB_TCPROW_OWNER_PID>(IntPtr.Add(buffer, offset));
                    AddTcpRow(output, names, traffic, "TCP",
                        new IPAddress(BitConverter.GetBytes(row.dwLocalAddr)).ToString(),
                        ToPort(row.dwLocalPort),
                        new IPAddress(BitConverter.GetBytes(row.dwRemoteAddr)).ToString(),
                        ToPort(row.dwRemotePort),
                        row.dwState,
                        unchecked((int)row.dwOwningPid));
                    offset += rowSize;
                }
            }
            else
            {
                int rowSize = Marshal.SizeOf<NativeMethods.MIB_TCP6ROW_OWNER_PID>();
                if ((long)count * rowSize + 4 > size) return;
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<NativeMethods.MIB_TCP6ROW_OWNER_PID>(IntPtr.Add(buffer, offset));
                    AddTcpRow(output, names, traffic, "TCP6",
                        new IPAddress(row.ucLocalAddr).ToString(),
                        ToPort(row.dwLocalPort),
                        new IPAddress(row.ucRemoteAddr).ToString(),
                        ToPort(row.dwRemotePort),
                        row.dwState,
                        unchecked((int)row.dwOwningPid));
                    offset += rowSize;
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void QueryUdp(List<ConnectionInfo> output, IReadOnlyDictionary<int, string> names, TrafficSnapshot traffic)
    {
        QueryUdpFamily(output, names, traffic, NativeMethods.AF_INET);
        QueryUdpFamily(output, names, traffic, NativeMethods.AF_INET6);
    }

    private void QueryUdpFamily(List<ConnectionInfo> output, IReadOnlyDictionary<int, string> names, TrafficSnapshot traffic, int family)
    {
        int size = 0;
        uint status = NativeMethods.GetExtendedUdpTable(
            IntPtr.Zero, ref size, false, family, NativeMethods.UDP_TABLE_OWNER_PID, 0);

        if (status != NativeMethods.ERROR_INSUFFICIENT_BUFFER || size <= 0)
            return;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            status = NativeMethods.GetExtendedUdpTable(
                buffer, ref size, false, family, NativeMethods.UDP_TABLE_OWNER_PID, 0);
            if (status != NativeMethods.NO_ERROR) return;

            int count = Marshal.ReadInt32(buffer);
            if (count <= 0) return;

            int offset = 4;
            DateTime now = DateTime.UtcNow;
            if (family == NativeMethods.AF_INET)
            {
                int rowSize = Marshal.SizeOf<NativeMethods.MIB_UDPROW_OWNER_PID>();
                if ((long)count * rowSize + 4 > size) return;
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<NativeMethods.MIB_UDPROW_OWNER_PID>(IntPtr.Add(buffer, offset));
                    AddUdpRow(output, names, "UDP",
                        new IPAddress(BitConverter.GetBytes(row.dwLocalAddr)).ToString(),
                        ToPort(row.dwLocalPort),
                        unchecked((int)row.dwOwningPid), now);
                    offset += rowSize;
                }
            }
            else
            {
                int rowSize = Marshal.SizeOf<NativeMethods.MIB_UDP6ROW_OWNER_PID>();
                if ((long)count * rowSize + 4 > size) return;
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<NativeMethods.MIB_UDP6ROW_OWNER_PID>(IntPtr.Add(buffer, offset));
                    AddUdpRow(output, names, "UDP6",
                        new IPAddress(row.ucLocalAddr).ToString(),
                        ToPort(row.dwLocalPort),
                        unchecked((int)row.dwOwningPid), now);
                    offset += rowSize;
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void AddTcpRow(
        List<ConnectionInfo> output,
        IReadOnlyDictionary<int, string> names,
        TrafficSnapshot traffic,
        string protocol,
        string localAddress,
        int localPort,
        string remoteAddress,
        int remotePort,
        uint state,
        int pid)
    {
        bool remoteIsAny = remotePort == 0 || remoteAddress == "0.0.0.0" || remoteAddress == "::";
        string key = $"{protocol}|{pid}|{localAddress}|{localPort}|{remoteAddress}|{remotePort}";
        var flow = traffic.Find(pid, protocol.StartsWith("TCP") ? "TCP" : "UDP", remoteAddress, remotePort);

        output.Add(new ConnectionInfo
        {
            Key = key,
            Pid = pid,
            ProcessName = NameFor(names, pid),
            Protocol = protocol,
            LocalAddress = localAddress,
            LocalPort = localPort,
            RemoteAddress = remoteIsAny ? "—" : remoteAddress,
            RemotePort = remoteIsAny ? 0 : remotePort,
            State = TcpStateName(state),
            SentBytes = flow?.SentBytes ?? 0,
            ReceivedBytes = flow?.ReceivedBytes ?? 0,
            SentRate = flow?.SentRate ?? 0,
            ReceivedRate = flow?.ReceivedRate ?? 0,
            LastSeen = flow?.LastSeen ?? DateTime.UtcNow
        });
    }

    private static void AddUdpRow(
        List<ConnectionInfo> output,
        IReadOnlyDictionary<int, string> names,
        string protocol,
        string localAddress,
        int localPort,
        int pid,
        DateTime now)
    {
        output.Add(new ConnectionInfo
        {
            Key = $"{protocol}|{pid}|{localAddress}|{localPort}",
            Pid = pid,
            ProcessName = NameFor(names, pid),
            Protocol = protocol,
            LocalAddress = localAddress,
            LocalPort = localPort,
            RemoteAddress = "—",
            RemotePort = 0,
            State = "Bound",
            SentBytes = 0,
            ReceivedBytes = 0,
            SentRate = 0,
            ReceivedRate = 0,
            LastSeen = now
        });
    }

    private static string NameFor(IReadOnlyDictionary<int, string> names, int pid)
    {
        if (pid == 0) return "System";
        return names.TryGetValue(pid, out var name) ? name : $"PID {pid}";
    }

    private static int ToPort(uint value)
    {
        int p = (int)(value & 0xFFFF);
        return ((p & 0xFF) << 8) | ((p >> 8) & 0xFF);
    }

    private static string TcpStateName(uint state) => state switch
    {
        1 => "Closed",
        2 => "Listen",
        3 => "SynSent",
        4 => "SynReceived",
        5 => "Established",
        6 => "FinWait1",
        7 => "FinWait2",
        8 => "CloseWait",
        9 => "Closing",
        10 => "LastAck",
        11 => "TimeWait",
        12 => "DeleteTCB",
        _ => "Unknown"
    };

    private static bool IsLoopback(string address)
        => address == "127.0.0.1" || address == "::1" || address.StartsWith("127.", StringComparison.Ordinal);
}

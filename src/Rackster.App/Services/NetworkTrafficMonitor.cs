using System.Net;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace Rackster.App.Services;

public sealed class TrafficProcess
{
    public int Pid { get; init; }
    public long SentBytes { get; init; }
    public long ReceivedBytes { get; init; }
    public double SentRate { get; init; }
    public double ReceivedRate { get; init; }
}

public sealed class TrafficDestination
{
    public string Key { get; init; } = "";
    public int Pid { get; init; }
    public string Protocol { get; init; } = "";
    public string RemoteAddress { get; init; } = "";
    public int RemotePort { get; init; }
    public long SentBytes { get; init; }
    public long ReceivedBytes { get; init; }
    public double SentRate { get; init; }
    public double ReceivedRate { get; init; }
    public DateTime LastSeen { get; init; }
}

public sealed class TrafficSnapshot
{
    public bool Active { get; init; }
    public string Status { get; init; } = "";
    public long TotalSentBytes { get; init; }
    public long TotalReceivedBytes { get; init; }
    public double TotalSentRate { get; init; }
    public double TotalReceivedRate { get; init; }
    public IReadOnlyList<TrafficProcess> Processes { get; init; } = Array.Empty<TrafficProcess>();
    public IReadOnlyList<TrafficDestination> Destinations { get; init; } = Array.Empty<TrafficDestination>();

    public TrafficDestination? Find(int pid, string protocol, string remoteAddress, int remotePort)
    {
        foreach (var d in Destinations)
        {
            if (d.Pid == pid && d.Protocol == protocol &&
                d.RemoteAddress == remoteAddress && d.RemotePort == remotePort)
                return d;
        }
        return null;
    }
}

public sealed class NetworkTrafficMonitor : IDisposable
{
    private sealed class DestinationState
    {
        public int Pid;
        public string Protocol = "";
        public string Remote = "";
        public int Port;
        public long Sent;
        public long Received;
        public DateTime LastSeen = DateTime.UtcNow;
    }

    private sealed class ProcessState
    {
        public int Pid;
        public long Sent;
        public long Received;
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, DestinationState> _destinations = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ProcessState> _processes = new();
    private readonly Dictionary<string, (long Sent, long Received)> _previousDest = new(StringComparer.Ordinal);
    private long _totalSent;
    private long _totalReceived;
    private long _prevTotalSent;
    private long _prevTotalReceived;
    private long _flowEvents;
    private DateTime _lastSnapshot = DateTime.UtcNow;

    private TraceEventSession? _session;
    private Thread? _thread;
    private volatile bool _active;
    private string _status = "Not started";

    public bool IsActive => _active;
    public string Status => _status;

    public void Start()
    {
        if (_active) return;
        if (!ElevationService.IsElevated)
        {
            _status = "Administrator elevation is required for ETW flow capture";
            return;
        }

        try
        {
            string name = $"RacksterNet-{Environment.ProcessId}";
            try
            {
                _session = new TraceEventSession(name, null, TraceEventSessionOptions.Create);
            }
            catch
            {
                _session = new TraceEventSession(name, null, TraceEventSessionOptions.Attach);
            }

            _session.EnableProvider("Microsoft-Windows-Kernel-Network", TraceEventLevel.Informational, 0x30);
            _session.Source.AllEvents += OnEvent;

            _thread = new Thread(() =>
            {
                try
                {
                    // Capture the session locally: DisposeSession nulls the field,
                    // and dereferencing it here would NRE into a bogus "reader
                    // stopped" status. Disposing the session is what unblocks
                    // Process() - the catch below then ends the loop cleanly.
                    var session = _session;
                    if (session is not null) session.Source.Process();
                }
                catch (Exception ex)
                {
                    _status = "ETW reader stopped: " + ex.Message;
                    _active = false;
                }
            })
            {
                IsBackground = true,
                Name = "Rackster ETW network consumer",
                Priority = ThreadPriority.BelowNormal
            };
            _thread.Start();
            _active = true;
            _status = "Live: Microsoft-Windows-Kernel-Network (TCP + UDP)";
        }
        catch (Exception ex)
        {
            _status = "Flow capture unavailable: " + FirstLine(ex.Message);
            DisposeSession();
        }
    }

    private void OnEvent(TraceEvent e)
    {
        int id = (int)e.ID;
        if (id is not (10 or 11 or 26 or 27 or 42 or 43 or 58 or 59)) return;

        try
        {
            int pid = ToInt(e.PayloadByName("PID"));
            long size = ToLong(e.PayloadByName("size"));
            if (pid <= 0 || size <= 0) return;

            bool udp = id is 42 or 43 or 58 or 59;
            bool ipv6 = id is 26 or 27 or 58 or 59;
            bool sent = id is 10 or 26 or 42 or 58;
            string protocol = udp ? "UDP" : "TCP";

            string remote;
            int remotePort;
            if (!ipv6)
            {
                uint daddr = ToUInt(e.PayloadByName("daddr"));
                uint saddr = ToUInt(e.PayloadByName("saddr"));
                int dport = FromPortNet(e.PayloadByName("dport"));
                int sport = FromPortNet(e.PayloadByName("sport"));
                remote = FromV4(sent ? daddr : saddr).ToString();
                remotePort = sent ? dport : sport;
            }
            else
            {
                byte[] daddr = ToBytes(e.PayloadByName("daddr"));
                byte[] saddr = ToBytes(e.PayloadByName("saddr"));
                int dport = FromPortNet(e.PayloadByName("dport"));
                int sport = FromPortNet(e.PayloadByName("sport"));
                if ((sent ? daddr : saddr).Length != 16) return;
                remote = new IPAddress(sent ? daddr : saddr).ToString();
                remotePort = sent ? dport : sport;
            }

            if (remotePort <= 0 || remotePort > 65535) return;
            string key = $"{protocol}|{pid}|{remote}|{remotePort}";
            DateTime now = DateTime.UtcNow;

            lock (_sync)
            {
                if (!_destinations.TryGetValue(key, out var dest))
                {
                    dest = new DestinationState
                    {
                        Pid = pid,
                        Protocol = protocol,
                        Remote = remote,
                        Port = remotePort
                    };
                    _destinations[key] = dest;
                }

                if (sent)
                {
                    dest.Sent += size;
                    _totalSent += size;
                }
                else
                {
                    dest.Received += size;
                    _totalReceived += size;
                }
                dest.LastSeen = now;
                _flowEvents++;

                if (!_processes.TryGetValue(pid, out var process))
                {
                    process = new ProcessState { Pid = pid };
                    _processes[pid] = process;
                }
                if (sent) process.Sent += size;
                else process.Received += size;

                if (_destinations.Count > 8192)
                {
                    // Keep the newest 4096 destinations under extreme event churn.
                    // Prune the rate baselines too: the Snapshot() prune loop only
                    // visits keys still in _destinations, so evicted keys leaked
                    // _previousDest entries forever (audit 2026-12-16).
                    foreach (var k in _destinations.OrderBy(d => d.Value.LastSeen).Take(4096).Select(d => d.Key).ToList())
                    {
                        _destinations.Remove(k);
                        _previousDest.Remove(k);
                    }
                }
            }
        }
        catch
        {
            // Malformed event payloads are ignored; the stream continues.
        }
    }

    public TrafficSnapshot Snapshot()
    {
        lock (_sync)
        {
            DateTime now = DateTime.UtcNow;
            // 0.05 s floor: two back-to-back Snapshot() calls must not divide
            // deltas by ~0 and inflate every rate ~1000x (audit 2026-12-16).
            double elapsed = Math.Max(0.05, (now - _lastSnapshot).TotalSeconds);

            foreach (var key in _destinations.Keys.ToList())
            {
                if (now - _destinations[key].LastSeen > TimeSpan.FromMinutes(3))
                {
                    _destinations.Remove(key);
                    _previousDest.Remove(key);   // prune the rate baseline too: unbounded growth + stale-zero rates when a key reappears
                }
            }

            // Prune per-PID accumulators whose destinations are all gone: PID
            // churn over a multi-day session grew _processes without bound
            // (audit 2026-12-16).
            var livePids = new HashSet<int>();
            foreach (var d in _destinations.Values) livePids.Add(d.Pid);
            foreach (var pid in _processes.Keys.ToList())
                if (!livePids.Contains(pid)) _processes.Remove(pid);

            var destinationSnapshot = new List<TrafficDestination>(_destinations.Count);
            foreach (var (key, d) in _destinations)
            {
                bool known = _previousDest.ContainsKey(key);
                _previousDest.TryGetValue(key, out var prev);
                // First sighting: the cumulative byte counts are NOT a rate -
                // a default (0,0) baseline reported the destination's whole
                // lifetime total as this tick's rate (audit 2026-12-16).
                double sentRate = known ? Math.Max(0, d.Sent - prev.Sent) / elapsed : 0;
                double recvRate = known ? Math.Max(0, d.Received - prev.Received) / elapsed : 0;
                _previousDest[key] = (d.Sent, d.Received);

                destinationSnapshot.Add(new TrafficDestination
                {
                    Key = key,
                    Pid = d.Pid,
                    Protocol = d.Protocol,
                    RemoteAddress = d.Remote,
                    RemotePort = d.Port,
                    SentBytes = d.Sent,
                    ReceivedBytes = d.Received,
                    SentRate = sentRate,
                    ReceivedRate = recvRate,
                    LastSeen = d.LastSeen
                });
            }

            var processSnapshot = _processes.Values.Select(p => new TrafficProcess
            {
                Pid = p.Pid,
                SentBytes = p.Sent,
                ReceivedBytes = p.Received,
                SentRate = 0,
                ReceivedRate = 0
            }).ToList();

            // Process rates are derived from the destination rates for the same PID.
            var rateByPid = destinationSnapshot
                .GroupBy(d => d.Pid)
                .ToDictionary(g => g.Key, g => (Sent: g.Sum(x => x.SentRate), Received: g.Sum(x => x.ReceivedRate)));
            for (int i = 0; i < processSnapshot.Count; i++)
            {
                var p = processSnapshot[i];
                if (rateByPid.TryGetValue(p.Pid, out var rate))
                {
                    processSnapshot[i] = new TrafficProcess
                    {
                        Pid = p.Pid,
                        SentBytes = p.SentBytes,
                        ReceivedBytes = p.ReceivedBytes,
                        SentRate = rate.Sent,
                        ReceivedRate = rate.Received
                    };
                }
            }

            double totalSentRate = Math.Max(0, _totalSent - _prevTotalSent) / elapsed;
            double totalReceivedRate = Math.Max(0, _totalReceived - _prevTotalReceived) / elapsed;
            _prevTotalSent = _totalSent;
            _prevTotalReceived = _totalReceived;
            _lastSnapshot = now;

            destinationSnapshot.Sort((a, b) => (b.SentBytes + b.ReceivedBytes).CompareTo(a.SentBytes + a.ReceivedBytes));
            processSnapshot.Sort((a, b) => (b.SentBytes + b.ReceivedBytes).CompareTo(a.SentBytes + a.ReceivedBytes));

            // Honest liveness: a session that came up but never yielded a single
            // usable flow event must not claim "Live" — say what is actually shown.
            string status = _status;
            if (_active && _flowEvents == 0)
                status = "Flow session live — no usable kernel-network events; showing adapter totals";

            return new TrafficSnapshot
            {
                Active = _active,
                Status = status,
                TotalSentBytes = _totalSent,
                TotalReceivedBytes = _totalReceived,
                TotalSentRate = totalSentRate,
                TotalReceivedRate = totalReceivedRate,
                Processes = processSnapshot,
                Destinations = destinationSnapshot
            };
        }
    }

    private void DisposeSession()
    {
        _active = false;
        // Dispose unblocks the consumer's Process() (it errors and the thread's
        // catch exits), THEN join - the reverse could wait on a Process() that
        // only Dispose can release. Locals avoid racing the field null-out.
        var session = _session;
        _session = null;
        try { session?.Dispose(); } catch { }
        var thread = _thread;
        _thread = null;
        try { thread?.Join(1500); } catch { }
    }

    public void Dispose()
    {
        DisposeSession();
    }

    private static IPAddress FromV4(uint value) => new(BitConverter.GetBytes(value));

    // Kernel-Network delivers IPv4 addresses as network-order uints -
    // BitConverter.GetBytes flips them back into network byte order for
    // IPAddress (same convention NetworkService uses for MIB rows). Ports are
    // network-order ushorts TOO (NetworkService.ToPort byte-swaps them for the
    // same reason) - read raw, 443 renders as 47873.
    private static int FromPortNet(object? value)
    {
        int p = ToInt(value) & 0xFFFF;
        return ((p & 0xFF) << 8) | ((p >> 8) & 0xFF);
    }

    private static int ToInt(object? value) => value is null ? 0 : Convert.ToInt32(value);
    private static long ToLong(object? value) => value is null ? 0 : Convert.ToInt64(value);
    private static uint ToUInt(object? value) => value is null ? 0 : Convert.ToUInt32(value);

    private static byte[] ToBytes(object? value)
    {
        if (value is byte[] bytes) return bytes;
        if (value is Array array)
        {
            var result = new byte[array.Length];
            for (int i = 0; i < array.Length; i++) result[i] = Convert.ToByte(array.GetValue(i));
            return result;
        }
        return Array.Empty<byte>();
    }

    private static string FirstLine(string s)
    {
        int idx = s.IndexOf('\n');
        return idx >= 0 ? s[..idx] : s;
    }
}

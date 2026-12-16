using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Rackster.App.Services;

public sealed class ReverseDnsService
{
    private readonly ConcurrentDictionary<string, string?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _pending = new(StringComparer.OrdinalIgnoreCase);
    // Failures back off per-address instead of caching a blank forever (audit
    // 2026-12-16) - and instead of retrying at the 1 Hz snapshot cadence.
    private readonly ConcurrentDictionary<string, DateTime> _failedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(4, 4);

    public event Action<string, string?>? Resolved;

    public string? GetCached(string address)
    {
        if (_cache.TryGetValue(address, out var name)) return name;
        return null;
    }

    public void Request(string address)
    {
        if (string.IsNullOrWhiteSpace(address) || address == "—") return;
        if (!IPAddress.TryParse(address, out var ip)) return;
        if (IsPrivateOrLoopback(ip)) return;

        // A failed lookup backs off for 60 s instead of caching a blank for the
        // whole process lifetime (audit 2026-12-16: one transient resolver
        // hiccup pinned an empty hostname forever).
        if (_failedAt.TryGetValue(address, out DateTime failedAt) &&
            (DateTime.UtcNow - failedAt).TotalSeconds < 60) return;

        // Atomic claim: check-then-act let two concurrent requests both start
        // the same lookup (audit 2026-12-16). TryAdd doubles as the dedup.
        if (!_pending.TryAdd(address, true)) return;

        _ = Task.Run(async () =>
        {
            string? name = null;
            bool gotGate = false;
            try
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                gotGate = true;
                var task = Dns.GetHostEntryAsync(address);
                var completed = await Task.WhenAny(task, Task.Delay(1500)).ConfigureAwait(false);
                if (completed == task && task.IsCompletedSuccessfully)
                {
                    var entry = await task.ConfigureAwait(false);
                    name = entry.HostName;
                }
            }
            catch
            {
                name = null;
            }
            finally
            {
                if (gotGate) _gate.Release();
                _pending.TryRemove(address, out _);
            }

            // Only successes are cached; failures record the backoff stamp.
            if (name is not null) _cache[address] = name;
            else _failedAt[address] = DateTime.UtcNow;

            // Guarded tail on a fire-and-forget task: a throwing subscriber
            // must not surface as an unobserved task exception (audit 2026-12-16).
            try { Resolved?.Invoke(address, name); }
            catch { /* subscriber failure is not ours to own */ }
        });
    }

    private static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) ||
                   (bytes[0] == 169 && bytes[1] == 254) ||
                   bytes[0] == 0;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true;
            var bytes = ip.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC; // unique-local fc00::/7
        }

        return false;
    }
}

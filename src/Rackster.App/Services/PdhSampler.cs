using Rackster.App.Native;

namespace Rackster.App.Services;

public sealed class PdhSampler : IDisposable
{
    private IntPtr _query = IntPtr.Zero;
    private readonly Dictionary<string, IntPtr> _counters = new(StringComparer.OrdinalIgnoreCase);

    public bool Initialize(params (string Key, string Path)[] counters)
    {
        if (_query == IntPtr.Zero)
        {
            uint openStatus = NativeMethods.PdhOpenQueryW(null, IntPtr.Zero, out _query);
            if (openStatus != 0)
            {
                _query = IntPtr.Zero;
                return false;
            }
        }

        foreach (var (key, path) in counters)
        {
            if (_counters.ContainsKey(key)) continue;
            uint status = NativeMethods.PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out IntPtr counter);
            if (status == 0)
                _counters[key] = counter;
        }

        if (_counters.Count == 0)
        {
            // No usable counters: drop the empty query so a retry starts clean
            // instead of reporting "initialized" for a permanently dead sampler.
            NativeMethods.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            return false;
        }
        return true;
    }

    public bool Available => _counters.Count > 0;

    public Dictionary<string, double> Collect()
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (_query == IntPtr.Zero) return result;

        if (NativeMethods.PdhCollectQueryData(_query) != 0) return result;

        foreach (var (key, counter) in _counters)
        {
            uint status = NativeMethods.PdhGetFormattedCounterValue(
                counter, NativeMethods.PDH_FMT_DOUBLE, out _, out var value);

            if (status == 0 && value.CStatus <= 1)
                result[key] = value.doubleValue;
        }
        return result;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            NativeMethods.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
        _counters.Clear();
    }
}

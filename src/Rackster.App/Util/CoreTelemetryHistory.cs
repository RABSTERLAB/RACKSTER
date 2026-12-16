namespace Rackster.App.Util;

/// <summary>Shared per-logical-processor samples. Published rows are owned here
/// and never edited. A fixed-size ring keeps display consumers independent of
/// collector buffers, missing readings, and changes in processor count.</summary>
internal sealed class CoreTelemetryHistory
{
    private readonly double[][] _ring;
    private int _next;
    private int _count;
    private int _width;

    internal CoreTelemetryHistory(int depth) => _ring = new double[Math.Max(1, depth)][];

    internal readonly record struct Snapshot(double[] Values, double[][] History, int Reporting, int Busy,
        double Average, int PeakIndex, double Peak);

    internal static bool HasReading(double value) => double.IsFinite(value) && value >= 0 && value <= 100;

    internal Snapshot Publish(ReadOnlySpan<double> source)
    {
        if (source.Length != _width)
        {
            Reset();
            _width = source.Length;
        }

        var values = new double[source.Length];
        double total = 0, peak = -1;
        int reporting = 0, busy = 0, peakIndex = -1;
        for (int i = 0; i < source.Length; i++)
        {
            double value = source[i];
            if (!HasReading(value))
            {
                values[i] = double.NaN;
                continue;
            }

            values[i] = value;
            total += value;
            reporting++;
            if (value > 10) busy++;
            if (value > peak) { peak = value; peakIndex = i; }
        }

        if (reporting == 0)
        {
            // The display must not keep showing old readings as current.
            Reset();
            return new(values, [], 0, 0, double.NaN, -1, double.NaN);
        }

        _ring[_next] = values;
        _next = (_next + 1) % _ring.Length;
        _count = Math.Min(_count + 1, _ring.Length);
        var history = new double[_count][];
        int first = _next - _count;
        if (first < 0) first += _ring.Length;
        for (int i = 0; i < history.Length; i++)
            history[i] = _ring[(first + i) % _ring.Length];
        return new(values, history, reporting, busy, total / reporting, peakIndex, peak);
    }

    private void Reset()
    {
        if (_count > 0) Array.Clear(_ring);
        _next = 0;
        _count = 0;
    }
}


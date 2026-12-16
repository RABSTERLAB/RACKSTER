namespace Rackster.App.Util;

public sealed class RingBuffer
{
    private readonly double[] _data;
    private int _next;
    private int _count;

    public RingBuffer(int capacity)
    {
        _data = new double[Math.Max(2, capacity)];
    }

    public void Add(double value)
    {
        _data[_next] = value;
        _next = (_next + 1) % _data.Length;
        if (_count < _data.Length) _count++;
    }

    public double[] Snapshot()
    {
        var result = new double[_count];
        int start = (_next - _count + _data.Length) % _data.Length;
        for (int i = 0; i < _count; i++)
            result[i] = _data[(start + i) % _data.Length];
        return result;
    }

    public void Clear()
    {
        _next = 0;
        _count = 0;
    }
}

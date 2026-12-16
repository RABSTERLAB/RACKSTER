using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public abstract class PageViewModelBase : ObservableObject
{
    public abstract string Title { get; }
    public abstract string Subtitle { get; }

    private string _message = "";
    public string Message
    {
        get => _message;
        set => SetProperty(ref _message, value);
    }

    public void SetMessage(string message)
    {
        Message = message;
    }
}

public sealed class NavItem
{
    public string Name { get; init; } = "";
    public string Kicker { get; init; } = "";
    public string IconData { get; init; } = "";
    public PageViewModelBase Page { get; init; } = null!;

    public override string ToString() => Name;
}

public sealed class MetricCardViewModel : ObservableObject
{
    private readonly Util.RingBuffer _history = new(120);
    private string _valueText = "—";
    private string _unitText = "";
    private string _subText = "";
    private double[] _values = Array.Empty<double>();
    private double _progress;
    private double _secondaryProgress;
    private double _tertiaryProgress;

    public string Title { get; init; } = "";
    public string ValueText
    {
        get => _valueText;
        set => SetProperty(ref _valueText, value);
    }
    public string UnitText
    {
        get => _unitText;
        set => SetProperty(ref _unitText, value);
    }
    public string SubText
    {
        get => _subText;
        set => SetProperty(ref _subText, value);
    }
    public double[] Values
    {
        get => _values;
        set => SetProperty(ref _values, value);
    }
    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }
    public double SecondaryProgress
    {
        get => _secondaryProgress;
        private set => SetProperty(ref _secondaryProgress, value);
    }
    public double TertiaryProgress
    {
        get => _tertiaryProgress;
        private set => SetProperty(ref _tertiaryProgress, value);
    }

    private double _peak;
    /// <summary>Highest reading in the 120-sample ring buffer (~2 minutes at
    /// the 1 Hz cadence) — the notch position for the segmented-bar variant's
    /// peak-hold indicator. (Doc fix 2026-12-16: the comment said 60 s; the
    /// buffer is 120.)</summary>
    public double Peak { get => _peak; private set => SetProperty(ref _peak, value); }

    public void Push(double value)
    {
        _history.Add(value);
        var snap = _history.Snapshot();
        Values = snap;
        double peak = 0;
        foreach (double v in snap) if (double.IsFinite(v) && v > peak) peak = v;
        Peak = peak;
    }

    public void Update(string value, string unit, string sub, double historyValue, double progress, double secondary = 0, double tertiary = 0)
    {
        ValueText = value;
        UnitText = unit;
        SubText = sub;
        Progress = Math.Clamp(progress, 0, 100);
        SecondaryProgress = Math.Clamp(secondary, 0, 100);
        TertiaryProgress = Math.Clamp(tertiary, 0, 100);
        Push(historyValue);
    }
}

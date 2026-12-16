using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using Rackster.App.Models;
using Rackster.App.Services;

namespace Rackster.App.ViewModels;

public sealed class ServicesViewModel : PageViewModelBase
{
    private readonly ServiceManager _service;
    private readonly Dictionary<string, ServiceRow> _rows = new();
    private readonly ICollectionView _view;
    private string _searchText = "";
    private ServiceRow? _selected;

    public override string Title => "Services";
    public override string Subtitle => "Windows service state, startup policy and control actions";

    public ObservableCollection<ServiceRow> Services { get; } = new();
    public ICollectionView View => _view;
    public ServiceRow? SelectedService { get => _selected; set => SetProperty(ref _selected, value); }
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value)) _view.Refresh();
        }
    }
    public int Count => Services.Count;
    public string CountText => $"{Count} services";

    private double[] _serviceStateParts = new double[3];
    private string _runningCountText = "—";
    private string _runningText = "";
    private string _stoppedText = "";
    private string _otherText = "";
    public double[] ServiceStateParts { get => _serviceStateParts; private set => SetProperty(ref _serviceStateParts, value); }
    public string RunningCountText { get => _runningCountText; private set => SetProperty(ref _runningCountText, value); }
    public string RunningText { get => _runningText; private set => SetProperty(ref _runningText, value); }
    public string StoppedText { get => _stoppedText; private set => SetProperty(ref _stoppedText, value); }
    public string OtherText { get => _otherText; private set => SetProperty(ref _otherText, value); }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public ServicesViewModel(ServiceManager service)
    {
        _service = service;
        _view = CollectionViewSource.GetDefaultView(Services);
        _view.Filter = Filter;
        _view.SortDescriptions.Add(new SortDescription(nameof(ServiceRow.DisplayName), ListSortDirection.Ascending));

        StartCommand = new RelayCommand(p => Run(p, true));
        StopCommand = new RelayCommand(p => Run(p, false));
        RefreshCommand = new RelayCommand(() =>
        {
            Apply(_service.Snapshot());
            SetMessage("Service list refreshed.");
        });
    }

    private bool Filter(object item)
    {
        if (item is not ServiceRow row) return false;
        if (_searchText.Length == 0) return true;
        return row.DisplayName.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
               row.Name.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
               row.StateText.Contains(_searchText, StringComparison.OrdinalIgnoreCase);
    }

    public void Apply(IReadOnlyList<ServiceInfo> services)
    {
        // A transient SCM failure yields an empty list — keep the last known
        // state instead of wiping the page down to "0 services".
        if (services.Count == 0 && Services.Count > 0)
        {
            SetMessage("Service list unavailable — keeping last known state.");
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in services)
        {
            seen.Add(info.Name);
            if (!_rows.TryGetValue(info.Name, out var row))
            {
                row = new ServiceRow();
                _rows[info.Name] = row;
                Services.Add(row);
            }
            row.Update(info);
        }

        foreach (var name in _rows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Services.Remove(_rows[name]);
            _rows.Remove(name);
        }

        _view.Refresh();

        int running = services.Count(s => s.State == "Running");
        int stopped = services.Count(s => s.State == "Stopped");
        int other = services.Count - running - stopped;
        ServiceStateParts = new double[] { running, stopped, other };
        RunningCountText = running.ToString();
        RunningText = $"{running} RUNNING";
        StoppedText = $"{stopped} STOPPED";
        OtherText = $"{other} PENDING / PAUSED";

        Raise(nameof(Count));
        Raise(nameof(CountText));
    }

    private void Run(object? parameter, bool start)
    {
        var row = parameter as ServiceRow ?? SelectedService;
        if (row is null)
        {
            SetMessage("Select a service first.");
            return;
        }

        if (!start)
        {
            // Stopping a service is destructive and can cascade to dependents —
            // require an explicit confirm before touching the SCM.
            var answer = MessageBox.Show(
                $"Stop service '{row.DisplayName}' ({row.Name})?\n\nServices that depend on it may stop or fail.",
                "Confirm stop", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                SetMessage("Stop cancelled.");
                return;
            }
        }

        var result = start ? _service.Start(row.Name) : _service.Stop(row.Name);
        SetMessage(result.Message);
        Apply(_service.Snapshot());
    }
}

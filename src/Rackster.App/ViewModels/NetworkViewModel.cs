using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using Rackster.App.Models;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App.ViewModels;

public sealed class NetworkViewModel : PageViewModelBase
{
    private readonly ReverseDnsService _dns;
    private readonly Dispatcher _dispatcher;
    private readonly RingBuffer _rateHistory = new(120);
    private readonly RingBuffer _sendHistory = new(120);
    private readonly RingBuffer _recvHistory = new(120);
    private readonly Dictionary<string, AdapterRow> _adapterRows = new();
    private readonly Dictionary<string, ConnectionRow> _connectionRows = new();
    private readonly Dictionary<string, DestinationRow> _destinationRows = new();
    private readonly ICollectionView _connectionsView;
    private readonly ICollectionView _destinationsView;

    private string _searchText = "";
    private bool _resolveNames = true;
    private string _flowStatus = "";
    private string _connectionsStatus = "";
    private bool _flowActive;
    private string _sentRateText = "—";
    private string _recvRateText = "—";
    private string _totalSentText = "—";
    private string _totalRecvText = "—";
    private double[] _rateValues = Array.Empty<double>();

    public double[] RateValues { get => _rateValues; private set => SetProperty(ref _rateValues, value); }

    private double[] _sendValues = Array.Empty<double>();
    private double[] _recvValues = Array.Empty<double>();
    public double[] SendValues { get => _sendValues; private set => SetProperty(ref _sendValues, value); }
    public double[] RecvValues { get => _recvValues; private set => SetProperty(ref _recvValues, value); }

    public override string Title => "Network";
    public override string Subtitle => "Outgoing connections, destinations and per-process byte flow";

    public ObservableCollection<AdapterRow> Adapters { get; } = new();
    public ObservableCollection<ConnectionRow> Connections { get; } = new();
    public ObservableCollection<DestinationRow> Destinations { get; } = new();

    public ICollectionView ConnectionsView => _connectionsView;
    public ICollectionView DestinationsView => _destinationsView;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                _connectionsView.Refresh();
                _destinationsView.Refresh();
            }
        }
    }
    public bool ResolveNames
    {
        get => _resolveNames;
        set
        {
            if (!SetProperty(ref _resolveNames, value)) return;
            if (value)
            {
                foreach (var row in _connectionRows.Values) _dns.Request(row.RemoteAddress);
                foreach (var row in _destinationRows.Values) _dns.Request(row.RemoteAddress);
            }
            RefreshHostText();
        }
    }
    public string FlowStatus { get => _flowStatus; private set => SetProperty(ref _flowStatus, value); }
    public string ConnectionsStatus { get => _connectionsStatus; private set => SetProperty(ref _connectionsStatus, value); }
    public bool FlowActive { get => _flowActive; private set => SetProperty(ref _flowActive, value); }
    public string SentRateText { get => _sentRateText; private set => SetProperty(ref _sentRateText, value); }
    public string RecvRateText { get => _recvRateText; private set => SetProperty(ref _recvRateText, value); }
    public string TotalSentText { get => _totalSentText; private set => SetProperty(ref _totalSentText, value); }
    public string TotalRecvText { get => _totalRecvText; private set => SetProperty(ref _totalRecvText, value); }
    public string ConnectionCountText => $"{Connections.Count} active endpoints";
    public string DestinationCountText => $"{Destinations.Count} observed destinations";

    public NetworkViewModel(ReverseDnsService dns, Dispatcher dispatcher)
    {
        _dns = dns;
        _dispatcher = dispatcher;
        _dns.Resolved += OnResolved;

        _connectionsView = CollectionViewSource.GetDefaultView(Connections);
        _connectionsView.Filter = FilterConnection;
        _connectionsView.SortDescriptions.Add(new SortDescription(nameof(ConnectionRow.ProcessName), ListSortDirection.Ascending));

        _destinationsView = CollectionViewSource.GetDefaultView(Destinations);
        _destinationsView.Filter = FilterDestination;
        _destinationsView.SortDescriptions.Add(new SortDescription(nameof(DestinationRow.TotalBytes), ListSortDirection.Descending));
    }

    private bool FilterConnection(object item)
    {
        if (item is not ConnectionRow row) return false;
        if (_searchText.Length == 0) return true;
        return Contains(row.ProcessName) || Contains(row.Remote) || Contains(row.HostName) ||
               Contains(row.Protocol) || row.Pid.ToString().Contains(_searchText, StringComparison.Ordinal);
    }

    private bool FilterDestination(object item)
    {
        if (item is not DestinationRow row) return false;
        if (_searchText.Length == 0) return true;
        return Contains(row.ProcessName) || Contains(row.Remote) || Contains(row.HostName) ||
               Contains(row.Protocol) || row.Pid.ToString().Contains(_searchText, StringComparison.Ordinal);
    }

    private bool Contains(string value) => value.Contains(_searchText, StringComparison.OrdinalIgnoreCase);

    public void Apply(NetworkSnapshot snapshot)
    {
        UpdateAdapters(snapshot.Adapters);
        UpdateConnections(snapshot.Connections);
        UpdateDestinations(snapshot.Destinations);

        FlowActive = snapshot.FlowActive;
        FlowStatus = snapshot.FlowStatus;
        ConnectionsStatus = snapshot.ConnectionsAvailable
            ? (snapshot.Connections.Count == 0 ? "No active endpoints returned" : "IP Helper endpoint table")
            : snapshot.ConnectionStatus;
        double sent = snapshot.TotalSentRate;
        double recv = snapshot.TotalReceivedRate;
        if (!snapshot.FlowActive)
        {
            sent = snapshot.Adapters.Sum(a => a.SentRate);
            recv = snapshot.Adapters.Sum(a => a.ReceivedRate);
        }
        bool hasRate = snapshot.FlowActive || snapshot.Adapters.Count > 0;
        SentRateText = hasRate ? Format.Rate(sent) : "—";
        RecvRateText = hasRate ? Format.Rate(recv) : "—";
        TotalSentText = snapshot.FlowActive ? Format.Bytes(snapshot.TotalSentBytes) : "—";
        TotalRecvText = snapshot.FlowActive ? Format.Bytes(snapshot.TotalReceivedBytes) : "—";
        _rateHistory.Add(sent + recv);
        RateValues = _rateHistory.Snapshot();
        _sendHistory.Add(sent);
        _recvHistory.Add(recv);
        SendValues = _sendHistory.Snapshot();
        RecvValues = _recvHistory.Snapshot();

        _connectionsView.Refresh();
        _destinationsView.Refresh();
        Raise(nameof(ConnectionCountText));
        Raise(nameof(DestinationCountText));
    }

    private void UpdateAdapters(IReadOnlyList<AdapterInfo> adapters)
    {
        var seen = new HashSet<string>();
        foreach (var info in adapters)
        {
            seen.Add(info.Id);
            if (!_adapterRows.TryGetValue(info.Id, out var row))
            {
                row = new AdapterRow();
                _adapterRows[info.Id] = row;
                Adapters.Add(row);
            }
            row.Update(info);
        }

        foreach (var id in _adapterRows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Adapters.Remove(_adapterRows[id]);
            _adapterRows.Remove(id);
        }
    }

    private void UpdateConnections(IReadOnlyList<ConnectionInfo> connections)
    {
        var seen = new HashSet<string>();
        foreach (var info in connections)
        {
            seen.Add(info.Key);
            if (!_connectionRows.TryGetValue(info.Key, out var row))
            {
                row = new ConnectionRow();
                _connectionRows[info.Key] = row;
                Connections.Add(row);
            }

            // Honour the ResolveNames toggle: don't re-populate hostnames from the cache
            // when the user turned resolution off (otherwise the toggle is undone every tick).
            string? host = _resolveNames ? _dns.GetCached(info.RemoteAddress) : null;
            row.Update(info, host);
            if (_resolveNames) _dns.Request(info.RemoteAddress);
        }

        foreach (var key in _connectionRows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Connections.Remove(_connectionRows[key]);
            _connectionRows.Remove(key);
        }
    }

    private void UpdateDestinations(IReadOnlyList<DestinationInfo> destinations)
    {
        var seen = new HashSet<string>();
        foreach (var info in destinations)
        {
            seen.Add(info.Key);
            if (!_destinationRows.TryGetValue(info.Key, out var row))
            {
                row = new DestinationRow();
                _destinationRows[info.Key] = row;
                Destinations.Add(row);
            }

            string? host = _resolveNames ? _dns.GetCached(info.RemoteAddress) : null;
            row.Update(info, host);
            if (_resolveNames) _dns.Request(info.RemoteAddress);
        }

        foreach (var key in _destinationRows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            Destinations.Remove(_destinationRows[key]);
            _destinationRows.Remove(key);
        }
    }

    private void RefreshHostText()
    {
        foreach (var row in _connectionRows.Values)
            row.SetHost(_resolveNames ? _dns.GetCached(row.RemoteAddress) : null);
        foreach (var row in _destinationRows.Values)
            row.SetHost(_resolveNames ? _dns.GetCached(row.RemoteAddress) : null);
    }

    private void OnResolved(string address, string? host)
    {
        // BeginInvoke: never block the resolver's pool thread on the UI queue,
        // and never throw into the rDNS continuation if the dispatcher is gone.
        try
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_resolveNames) return;
                foreach (var row in _connectionRows.Values)
                    if (string.Equals(row.RemoteAddress, address, StringComparison.OrdinalIgnoreCase))
                        row.SetHost(host);
                foreach (var row in _destinationRows.Values)
                    if (string.Equals(row.RemoteAddress, address, StringComparison.OrdinalIgnoreCase))
                        row.SetHost(host);
            });
        }
        catch (ObjectDisposedException) { /* shutting down */ }
        catch (TaskCanceledException) { /* shutting down */ }
    }
}

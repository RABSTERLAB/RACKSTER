using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using Rackster.App.Models;
using Rackster.App.Native;
using Rackster.App.Services;

namespace Rackster.App.ViewModels;

public sealed class PriorityOption
{
    public string Label { get; init; } = "";
    public uint Class { get; init; }

    // See RefreshOption.ToString: keeps the closed ComboBox showing the label.
    public override string ToString() => Label;
}

public sealed class ProcessesViewModel : PageViewModelBase
{
    private readonly ProcessService _service;
    private readonly Dictionary<(int Pid, long CreateTime), ProcessRow> _rows = new();
    private readonly HashSet<(int Pid, long CreateTime)> _expanded = new();
    private readonly ICollectionView _view;
    private ProcessRow? _selected;
    private string _searchText = "";
    private bool _treeMode;
    private PriorityOption? _selectedPriority;

    public override string Title => "Processes";
    public override string Subtitle => "Process tree, CPU and memory attribution, task actions";

    private readonly ProcessProjection _processes = new();
    public ObservableCollection<ProcessRow> Processes => _processes;
    public ICollectionView View => _view;
    public ProcessRow? SelectedProcess
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            Raise(nameof(SelectionText));
            EndTaskCommand.RaiseCanExecuteChanged();
            SuspendCommand.RaiseCanExecuteChanged();
            ResumeCommand.RaiseCanExecuteChanged();
            ApplyPriorityCommand.RaiseCanExecuteChanged();
        }
    }
    public string SelectionText => SelectedProcess is { } row
        ? $"{row.Name}  ·  PID {row.Pid}"
        : "Select a process to enable actions.";
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? "")) return;
            if (TreeMode) RebuildTree();
            else _view.Refresh();
            RaiseViewStats();
        }
    }
    public bool TreeMode
    {
        get => _treeMode;
        set
        {
            if (SetProperty(ref _treeMode, value))
            {
                CanSort = !value;
                Raise(nameof(CanSort));
                RebuildTree();
                RaiseViewStats();
            }
        }
    }
    public bool CanSort { get; private set; } = true;
    public int Count => _rows.Count;
    public int ShownCount => _view is ListCollectionView list ? list.Count : _view.Cast<object>().Count();
    public string CountText => ShownCount == Count ? $"{Count:N0} processes" : $"{ShownCount:N0} of {Count:N0} shown";
    public bool IsEmpty => _view.IsEmpty;
    public string EmptyText => string.IsNullOrWhiteSpace(SearchText)
        ? "Waiting for process data."
        : "No matching processes. Try another name or PID.";

    private void RaiseViewStats()
    {
        Raise(nameof(Count));
        Raise(nameof(CountText));
        Raise(nameof(IsEmpty));
        Raise(nameof(EmptyText));
    }

    private double[] _topCpuValues = Array.Empty<double>();
    private string[] _topCpuLabels = Array.Empty<string>();
    public double[] TopCpuValues { get => _topCpuValues; private set => SetProperty(ref _topCpuValues, value); }
    public string[] TopCpuLabels { get => _topCpuLabels; private set => SetProperty(ref _topCpuLabels, value); }
    public PriorityOption? SelectedPriority
    {
        get => _selectedPriority;
        set
        {
            if (SetProperty(ref _selectedPriority, value))
                ApplyPriorityCommand.RaiseCanExecuteChanged();
        }
    }

    public IReadOnlyList<PriorityOption> PriorityOptions { get; } = new[]
    {
        new PriorityOption { Label = "Idle", Class = NativeMethods.IDLE_PRIORITY_CLASS },
        new PriorityOption { Label = "Below normal", Class = NativeMethods.BELOW_NORMAL_PRIORITY_CLASS },
        new PriorityOption { Label = "Normal", Class = NativeMethods.NORMAL_PRIORITY_CLASS },
        new PriorityOption { Label = "Above normal", Class = NativeMethods.ABOVE_NORMAL_PRIORITY_CLASS },
        new PriorityOption { Label = "High", Class = NativeMethods.HIGH_PRIORITY_CLASS },
        new PriorityOption { Label = "Realtime", Class = NativeMethods.REALTIME_PRIORITY_CLASS }
    };

    public RelayCommand EndTaskCommand { get; }
    public RelayCommand SuspendCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand ApplyPriorityCommand { get; }
    public RelayCommand ToggleExpandCommand { get; }

    public ProcessesViewModel(ProcessService service)
    {
        _service = service;
        _view = CollectionViewSource.GetDefaultView(Processes);
        _view.Filter = Filter;
        _view.SortDescriptions.Add(new SortDescription(nameof(ProcessRow.CpuPercent), ListSortDirection.Descending));
        _selectedPriority = PriorityOptions[2];

        EndTaskCommand = new RelayCommand(p => Run(row =>
        {
            if (IsCritical(row))
                return new ActionResult(false, $"Refusing to end critical system process '{row.Name}' (PID {row.Pid}).");
            var answer = MessageBox.Show(
                $"End '{row.Name}' (PID {row.Pid})?\n\nAny unsaved data in that process will be lost.",
                "Confirm end task", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return answer == MessageBoxResult.Yes
                ? _service.Terminate(row.Pid, row.CreateTime)
                : new ActionResult(false, "End task cancelled.");
        }, p), CanModifyProcess);
        SuspendCommand = new RelayCommand(p => Run(row =>
        {
            if (IsCritical(row))
                return new ActionResult(false, $"Refusing to suspend critical system process '{row.Name}' (PID {row.Pid}).");
            var answer = MessageBox.Show(
                $"Suspend '{row.Name}' (PID {row.Pid})?\n\nThe process stays frozen until resumed.",
                "Confirm suspend", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return answer == MessageBoxResult.Yes
                ? _service.Suspend(row.Pid, row.CreateTime)
                : new ActionResult(false, "Suspend cancelled.");
        }, p), CanModifyProcess);
        ResumeCommand = new RelayCommand(p => Run(row => _service.Resume(row.Pid, row.CreateTime), p), CanModifyProcess);
        ApplyPriorityCommand = new RelayCommand(_ => ApplyPriority(), _ => SelectedPriority is not null && CanModifyProcess(null));
        ToggleExpandCommand = new RelayCommand(p =>
        {
            if (p is not ProcessRow row) return;
            if (!string.IsNullOrWhiteSpace(SearchText)) return; // search reveals matching branches
            var key = (row.Pid, row.CreateTime);
            if (!_expanded.Remove(key)) _expanded.Add(key);
            RebuildTree();
            RaiseViewStats();
        });
    }

    private bool Filter(object item)
    {
        if (item is not ProcessRow row) return false;
        if (TreeMode) return true; // RebuildTree includes matches and their ancestors.
        return Matches(row, _searchText.Trim());
    }

    private static bool Matches(ProcessRow row, string query) =>
        query.Length == 0 || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        row.Pid.ToString().Contains(query, StringComparison.Ordinal);

    public void Apply(IReadOnlyList<ProcessInfo> processes)
    {
        // A transient NtQuerySystemInformation failure yields an EMPTY list,
        // not "no processes": treating it as authoritative wiped the whole
        // table, every expansion state and the selection (audit 2026-12-16).
        // Real machines always enumerate hundreds - an empty sweep against a
        // populated table is a failed sweep; keep the last good rows.
        if (processes.Count == 0 && _rows.Count > 0) return;

        var seen = new HashSet<(int, long)>();

        foreach (var info in processes)
        {
            var key = (info.Pid, info.CreateTime);
            seen.Add(key);
            if (_rows.TryGetValue(key, out var row))
            {
                if (TreeMode)
                    row.Update(info, row.Depth, row.HasChildren, row.IsExpanded);
                else
                    row.Update(info, 0, false, false);
            }
            else
            {
                row = new ProcessRow();
                row.Update(info, 0, false, false);
                _rows[key] = row;
                if (!TreeMode) Processes.Add(row);
            }
        }

        foreach (var key in _rows.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            if (!TreeMode) Processes.Remove(_rows[key]);
            _rows.Remove(key);
            _expanded.Remove(key);
        }

        if (TreeMode)
            RebuildTree();
        else
            _view.Refresh();

        var top = processes.Where(p => p.Pid > 4).OrderByDescending(p => p.CpuPercent).Take(8).ToList();
        TopCpuValues = top.Select(p => p.CpuPercent).ToArray();
        TopCpuLabels = top.Select(p => p.Name).ToArray();

        RaiseViewStats();
    }

    private void RebuildTree()
    {
        var selected = SelectedProcess;
        if (!TreeMode)
        {
            // Rebuild from the snapshot, not the visible (partly collapsed) tree.
            foreach (var row in _rows.Values)
                row.SetTreeState(0, false, false);
            _processes.ReplaceRows(_rows.Values);
            if (_view.SortDescriptions.Count == 0)
                _view.SortDescriptions.Add(new SortDescription(nameof(ProcessRow.CpuPercent), ListSortDirection.Descending));
        }
        else
        {
            if (_view.SortDescriptions.Count != 0) _view.SortDescriptions.Clear();
            _processes.ReplaceRows(BuildTree());
        }
        if (selected is not null)
            SelectedProcess = _view.Contains(selected) ? selected : null;
    }

    private sealed class ProcessProjection : ObservableCollection<ProcessRow>
    {
        public void ReplaceRows(IEnumerable<ProcessRow> ordered)
        {
            // Preserve scrolling, selection and focus when a tick changes only
            // telemetry. Notify WPF once, not once per row, when structure changes.
            if (this.SequenceEqual(ordered)) return;
            CheckReentrancy();
            Items.Clear();
            foreach (var row in ordered) Items.Add(row);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
                System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    private List<ProcessRow> BuildTree()
    {
        // A PID can be reused. An inherited PID that now belongs to a different,
        // newer process is not a parent. Break any equal-timestamp cycle instead
        // of hiding all members or recursing on malformed data.
        var byPid = new Dictionary<int, ProcessRow>();
        foreach (var row in _rows.Values)
            if (!byPid.TryGetValue(row.Pid, out var known) || row.CreateTime > known.CreateTime)
                byPid[row.Pid] = row;

        var parents = new Dictionary<ProcessRow, ProcessRow>();
        var children = new Dictionary<ProcessRow, List<ProcessRow>>();
        var roots = new List<ProcessRow>();
        foreach (var row in _rows.Values)
        {
            if (!byPid.TryGetValue(row.ParentPid, out var parent) ||
                parent.Pid == row.Pid || parent.CreateTime > row.CreateTime ||
                WouldCreateCycle(row, parent))
            {
                roots.Add(row);
                continue;
            }
            parents[row] = parent;
            if (!children.TryGetValue(parent, out var list))
                children[parent] = list = new List<ProcessRow>();
            list.Add(row);
        }

        bool WouldCreateCycle(ProcessRow row, ProcessRow ancestor)
        {
            while (true)
            {
                if (ReferenceEquals(row, ancestor)) return true;
                if (!parents.TryGetValue(ancestor, out var next)) return false;
                ancestor = next;
            }
        }

        string query = _searchText.Trim();
        HashSet<ProcessRow>? included = null;
        if (query.Length != 0)
        {
            included = new HashSet<ProcessRow>();
            foreach (var match in _rows.Values.Where(r => Matches(r, query)))
            {
                var current = match;
                while (included.Add(current) && parents.TryGetValue(current, out var parent))
                    current = parent;
            }
        }

        var ordered = new List<ProcessRow>(_rows.Count);
        var pending = new Stack<(ProcessRow Row, int Depth)>();
        PushOrdered(roots, 0);
        while (pending.TryPop(out var item))
        {
            var (row, depth) = item;
            children.TryGetValue(row, out var childList);
            bool hasChildren = childList?.Any(c => included is null || included.Contains(c)) == true;
            bool expanded = hasChildren && (included is not null || _expanded.Contains((row.Pid, row.CreateTime)));
            row.SetTreeState(depth, hasChildren, expanded);
            ordered.Add(row);
            if (expanded && childList is not null) PushOrdered(childList, depth + 1);
        }
        return ordered;

        void PushOrdered(IEnumerable<ProcessRow> list, int depth)
        {
            foreach (var child in list.Where(r => included is null || included.Contains(r))
                         .OrderByDescending(r => r.Name, StringComparer.OrdinalIgnoreCase)
                         .ThenByDescending(r => r.Pid)
                         .ThenByDescending(r => r.CreateTime))
                pending.Push((child, depth));
        }
    }

    // Processes whose termination or suspension destabilizes the whole machine.
    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "System Idle Process", "Registry", "csrss", "wininit",
        "services", "lsass", "smss", "winlogon"
    };

    private static bool IsCritical(ProcessRow row)
    {
        if (row.Pid <= 4) return true;
        string name = row.Name;
        int slash = Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/'));
        if (slash >= 0 && slash < name.Length - 1) name = name[(slash + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return CriticalProcessNames.Contains(name);
    }

    private bool CanModifyProcess(object? parameter) =>
        (parameter as ProcessRow ?? SelectedProcess) is { CreateTime: > 0 } row && !IsCritical(row);

    private void Run(Func<ProcessRow, ActionResult> action, object? parameter)
    {
        var row = parameter as ProcessRow ?? SelectedProcess;
        if (row is null)
        {
            SetMessage("Select a process first.");
            return;
        }

        var result = action(row);
        SetMessage(result.Message);
    }

    private void ApplyPriority()
    {
        var row = SelectedProcess;
        var priority = SelectedPriority;
        if (row is null)
        {
            SetMessage("Select a process first.");
            return;
        }
        if (priority is null) return;

        // Same critical-process guard EndTask/Suspend use: raising csrss/lsass/
        // the idle process to Realtime can starve system threads and hang the
        // machine - and this app runs elevated.
        if (IsCritical(row))
        {
            SetMessage($"Refusing to change priority of critical system process '{row.Name}' (PID {row.Pid}).");
            return;
        }
        if (priority.Class == NativeMethods.REALTIME_PRIORITY_CLASS)
        {
            var answer = MessageBox.Show(
                $"Set '{row.Name}' (PID {row.Pid}) to REALTIME?\n\nA realtime process can starve system threads and hang the machine.",
                "Confirm realtime priority", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                SetMessage("Priority change cancelled.");
                return;
            }
        }

        var result = _service.SetPriority(row.Pid, row.CreateTime, priority.Class, priority.Label);
        SetMessage(result.Message);
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Data;
using TaskManager.Core.Mvvm;
using TaskManager.Core.Services;

namespace TaskManager.Core.ViewModels;

public sealed class ProcessListViewModel : ObservableObject
{
    private readonly IDesktopService _desktop;
    private readonly ListCollectionView _view;
    private readonly System.Windows.Threading.DispatcherTimer _searchTimer = new(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly ObservableCollection<ProcessItemViewModel> _items = new();
    private readonly Dictionary<(int, long), ProcessItemViewModel> _byKey = new();
    private int _generation, _summaryTotal = -1, _summaryVisible = -1;
    private string _searchText = "";
    private ProcessItemViewModel? _selected;
    private string _selectedPath = "", _selectedParent = "", _summary = "";

    public ProcessListViewModel(IDesktopService desktop)
    {
        _desktop = desktop;
        _searchTimer.Tick += (_, _) => ApplySearch();
        // A typed comparer (CustomSort) instead of SortDescriptions: SortDescriptions compare through property-path
        // reflection, which made every search keystroke and sort change spend ~50 ms in the collection view.
        var view = new ListCollectionView(_items)
        {
            Filter = static o => ((ProcessItemViewModel)o).IsSearchMatch,
            CustomSort = new ProcessComparer(nameof(ProcessItemViewModel.Cpu), ListSortDirection.Descending),
        };
        // Live shaping: rows whose sort key changes move (the busiest processes stay on top while sampling), and the
        // search filter is a row property, so typing only removes or adds the rows that change instead of resetting
        // the whole grid. Only the current sort key is tracked (each tracked property costs a binding per row).
        view.LiveFilteringProperties.Add(nameof(ProcessItemViewModel.IsSearchMatch));
        view.IsLiveFiltering = true;
        SetLiveSorting(view, nameof(ProcessItemViewModel.Cpu));
        view.IsLiveSorting = true;
        View = _view = view;
        EndTaskCommand = new RelayCommand(EndTask, () => Selected != null);
        ShowInExplorerCommand = new RelayCommand(() => { if (_selectedImage != null) _desktop.ShowInExplorer(_selectedImage); }, () => _selectedImage != null);
        CopyDetailsCommand = new RelayCommand(() => _desktop.SetClipboardText(DetailsText()), () => Selected != null);
        ClearSearchCommand = new RelayCommand(() => SearchText = "");
    }

    public ICollectionView View { get; }
    public string SortMember => ((ProcessComparer)_view.CustomSort).Member;
    public ListSortDirection SortDirection => ((ProcessComparer)_view.CustomSort).Direction;

    /// <summary>Sorts by a row property (a column's SortMemberPath); ties keep the busiest processes first.</summary>
    public void SortBy(string member, ListSortDirection direction)
    {
        if (!ProcessComparer.Supports(member)) return;
        using (_view.DeferRefresh())
        {
            SetLiveSorting(_view, member);
            _view.CustomSort = new ProcessComparer(member, direction);
        }
        OnPropertyChanged(nameof(SortMember));
        OnPropertyChanged(nameof(SortDirection));
    }
    public RelayCommand EndTaskCommand { get; }
    public RelayCommand ShowInExplorerCommand { get; }
    public RelayCommand CopyDetailsCommand { get; }
    public RelayCommand ClearSearchCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? "")) return;
            // Typing is coalesced: the filter is applied 100 ms after the last keystroke (clearing applies at once),
            // so fast typing never waits for the grid.
            _searchTimer.Stop();
            if (_searchText.Length == 0) ApplySearch(); else _searchTimer.Start();
        }
    }

    public ProcessItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            // The image path, or null when it cannot be read (access denied, exited): then the placeholder is shown
            // and "open file location" is unavailable.
            _selectedImage = value == null ? null : SystemSampler.ImagePath(value.Id);
            SelectedPath = value == null ? "" : _selectedImage ?? "(取得できません: アクセス拒否または終了済み)";
            SelectedParent = value == null ? "" : ParentName(value);
            OnPropertyChanged(nameof(DetailsVisibility));
            OnPropertyChanged(nameof(PlaceholderVisibility));
            EndTaskCommand.RaiseCanExecuteChanged();
            ShowInExplorerCommand.RaiseCanExecuteChanged();
            CopyDetailsCommand.RaiseCanExecuteChanged();
        }
    }

    private string? _selectedImage;
    public string SelectedPath { get => _selectedPath; private set => SetProperty(ref _selectedPath, value); }
    public string SelectedParent { get => _selectedParent; private set => SetProperty(ref _selectedParent, value); }
    public Visibility DetailsVisibility => Selected == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PlaceholderVisibility => Selected == null ? Visibility.Visible : Visibility.Collapsed;
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public int Count => _items.Count;

    /// <summary>
    /// Merges a snapshot into the list without per-tick allocations: rows are found by (PID, creation time), keep
    /// their own previous counters, and are stamped with a generation number so exited processes are found in one
    /// pass (no "seen" set). Returns the I/O bytes per second of all processes.
    /// </summary>
    internal double Apply(SystemSnapshot current, double elapsedSeconds, long totalPhysical)
    {
        double cpuScale = elapsedSeconds <= 0 ? 0 : 100.0 / (elapsedSeconds * 1e7 * SystemSampler.LogicalProcessors);
        int generation = ++_generation;
        long io = 0;
        foreach (ref readonly var sample in current.Processes)
        {
            var key = (sample.Id, sample.CreateTime);
            if (!_byKey.TryGetValue(key, out var item))
            {
                item = new ProcessItemViewModel(sample);
                item.IsSearchMatch = Matches(item);
                _byKey[key] = item;
                item.Update(sample, cpuScale, elapsedSeconds, totalPhysical);
                _items.Add(item);
            }
            else io += item.Update(sample, cpuScale, elapsedSeconds, totalPhysical);
            item.Generation = generation;
        }
        if (_byKey.Count != current.Processes.Length)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var item = _items[i];
                if (item.Generation == generation) continue;
                _byKey.Remove((item.Id, item.CreateTime));
                _items.RemoveAt(i);
                if (ReferenceEquals(item, Selected)) Selected = null;
            }
        }
        UpdateSummary();
        return elapsedSeconds > 0 ? io / elapsedSeconds : 0;
    }

    internal void RefreshBrushes()
    {
        foreach (var item in _items) item.RefreshBrushes();
    }

    private static void SetLiveSorting(ListCollectionView view, string member)
    {
        view.LiveSortingProperties.Clear();
        view.LiveSortingProperties.Add(member);
        if (member != nameof(ProcessItemViewModel.PrivateWorkingSet)) view.LiveSortingProperties.Add(nameof(ProcessItemViewModel.PrivateWorkingSet));   // tie-breaker
    }

    /// <summary>Compares rows by one property without reflection; ties by memory, then PID, so the order is stable.</summary>
    private sealed class ProcessComparer : System.Collections.IComparer
    {
        public static readonly string[] Keys = ["Cpu", "PrivateWorkingSet", "IoRate", "Threads", "Handles", "Name", "Id", "Priority", "SessionId"];
        private readonly int _key, _sign;
        public string Member { get; }
        public ListSortDirection Direction { get; }

        public ProcessComparer(string member, ListSortDirection direction)
        {
            Member = member;
            Direction = direction;
            _key = Array.IndexOf(Keys, member);
            _sign = direction == ListSortDirection.Ascending ? 1 : -1;
        }

        public static bool Supports(string member) => Array.IndexOf(Keys, member) >= 0;

        public int Compare(object? x, object? y)
        {
            var a = (ProcessItemViewModel)x!;
            var b = (ProcessItemViewModel)y!;
            int c = _key switch
            {
                0 => a.Cpu.CompareTo(b.Cpu),
                1 => a.PrivateWorkingSet.CompareTo(b.PrivateWorkingSet),
                2 => a.IoRate.CompareTo(b.IoRate),
                3 => a.Threads.CompareTo(b.Threads),
                4 => a.Handles.CompareTo(b.Handles),
                5 => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
                6 => a.Id.CompareTo(b.Id),
                7 => a.Priority.CompareTo(b.Priority),
                _ => a.SessionId.CompareTo(b.SessionId),
            };
            if (c != 0) return c * _sign;
            c = b.PrivateWorkingSet.CompareTo(a.PrivateWorkingSet);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        }
    }

    private void ApplySearch()
    {
        _searchTimer.Stop();
        foreach (var item in _items) item.IsSearchMatch = Matches(item);
        _summaryVisible = -1;
        UpdateSummary();
    }

    private bool Matches(object o)
    {
        if (_searchText.Length == 0) return true;
        var item = (ProcessItemViewModel)o;
        if (item.Name.Contains(_searchText, StringComparison.OrdinalIgnoreCase)) return true;
        Span<char> id = stackalloc char[11];
        return item.Id.TryFormat(id, out int written) && id[..written].StartsWith(_searchText.AsSpan(), StringComparison.Ordinal);
    }

    private void UpdateSummary()
    {
        int visible = _items.Count;
        if (_searchText.Length != 0)
        {
            visible = 0;
            foreach (var item in _items) if (item.IsSearchMatch) visible++;
        }
        if (visible == _summaryVisible && _items.Count == _summaryTotal) return;
        _summaryVisible = visible;
        _summaryTotal = _items.Count;
        OnPropertyChanged(nameof(Count));
        Summary = _searchText.Length == 0 ? $"プロセス {_items.Count:N0} 件" : $"プロセス {visible:N0} / {_items.Count:N0} 件 (\"{_searchText}\")";
    }

    private string ParentName(ProcessItemViewModel item)
    {
        foreach (var candidate in _items)
            if (candidate.Id == item.ParentId && candidate.CreateTime <= item.CreateTime) return $"{candidate.Name} ({candidate.Id})";
        return item.ParentId == 0 ? "—" : $"終了済み ({item.ParentId})";
    }

    private void EndTask()
    {
        var item = Selected;
        if (item == null) return;
        if (item.Id == Environment.ProcessId) { _desktop.ShowError("このタスク マネージャー自身は終了できません。\nウィンドウを閉じてください。", "タスクの終了"); return; }
        if (!_desktop.Confirm($"{item.Name} (PID {item.Id}) を終了しますか?\n保存されていないデータは失われます。", "タスクの終了", "終了する")) return;
        // Sampling continued while the dialog was open: the process may have exited (and its ID been reused).
        if (!_byKey.ContainsKey((item.Id, item.CreateTime))) { _desktop.ShowError($"{item.Name} (PID {item.Id}) は既に終了しています。", "タスクの終了"); return; }
        try { SystemSampler.Terminate(item.Id, item.CreateTime); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _desktop.ShowError($"{item.Name} を終了できませんでした。\n{ex.Message}", "タスクの終了");
        }
    }

    private string DetailsText()
    {
        var p = Selected!;
        var b = new StringBuilder();
        b.AppendLine($"名前: {p.Name}");
        b.AppendLine($"PID: {p.Id}");
        b.AppendLine($"親プロセス: {SelectedParent}");
        b.AppendLine($"パス: {SelectedPath}");
        b.AppendLine($"開始: {p.StartTimeText}");
        b.AppendLine($"CPU: {p.CpuText}");
        b.AppendLine($"メモリ (プライベート ワーキング セット): {p.MemoryText}");
        b.AppendLine($"ワーキング セット: {p.WorkingSetText}");
        b.AppendLine($"コミット サイズ: {p.PrivateBytesText}");
        b.AppendLine($"スレッド: {p.Threads}、ハンドル: {p.Handles}、優先度: {p.PriorityText}、セッション: {p.SessionId}");
        return b.ToString();
    }
}

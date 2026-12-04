using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using TaskManager.Core.Mvvm;
using TaskManager.Core.Services;

namespace TaskManager.Core.ViewModels;

public sealed record IntervalOption(string Label, TimeSpan Interval)
{
    public override string ToString() => Label;
}

public sealed class MainViewModel : ObservableObject
{
    private readonly SystemSampler _sampler = new();
    private readonly DispatcherTimer _timer;
    private SystemSnapshot? _previous;
    private IntervalOption _interval;
    private bool _isPaused, _sampling;
    private string _status = "取得中…", _startupBadge = "起動 計測中…";

    private readonly IThemeService _theme;

    public MainViewModel(IDesktopService desktop, IThemeService theme)
    {
        _theme = theme;
        ToggleThemeCommand = new RelayCommand(() => _theme.Apply(_theme.Current == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark));
        Processes = new ProcessListViewModel(desktop);
        _theme.Changed += (_, _) => { Processes.RefreshBrushes(); OnPropertyChanged(nameof(ThemeText)); OnPropertyChanged(nameof(ThemeGlyph)); };
        Performance = new PerformanceViewModel();
        Startup = new StartupComparisonViewModel(desktop);
        Intervals = [new("0.5 秒", TimeSpan.FromMilliseconds(500)), new("1 秒", TimeSpan.FromSeconds(1)), new("2 秒", TimeSpan.FromSeconds(2)), new("5 秒", TimeSpan.FromSeconds(5))];
        _interval = Intervals[1];
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = _interval.Interval };
        _timer.Tick += async (_, _) => await SampleAsync();
        TogglePauseCommand = new RelayCommand(() => IsPaused = !IsPaused);
        RefreshCommand = new RelayCommand(async () => await SampleAsync());
        StartupProbe.Completed += (_, _) => UpdateStartupBadge();
        UpdateStartupBadge();
        ImplementationBrush = StartupProbe.Implementation == "FAML" ? Frozen(0x00, 0x78, 0xD4) : Frozen(0x6B, 0x6B, 0x6B);
    }

    public ProcessListViewModel Processes { get; }
    public PerformanceViewModel Performance { get; }
    public StartupComparisonViewModel Startup { get; }
    public IReadOnlyList<IntervalOption> Intervals { get; }
    public RelayCommand TogglePauseCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public string ThemeText => _theme.Current == AppTheme.Dark ? "ライト テーマ" : "ダーク テーマ";
    public string ThemeGlyph => _theme.Current == AppTheme.Dark ? "\uE706" : "\uE708";   // Brightness / QuietHours (moon)

    public string Implementation => StartupProbe.Implementation;
    public string Title => $"タスク マネージャー ({Implementation} 版)";
    public Brush ImplementationBrush { get; }

    public IntervalOption SelectedInterval
    {
        get => _interval;
        set { if (value != null && SetProperty(ref _interval, value)) _timer.Interval = value.Interval; }
    }

    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (!SetProperty(ref _isPaused, value)) return;
            _timer.IsEnabled = !value;
            OnPropertyChanged(nameof(PauseText));
            OnPropertyChanged(nameof(PauseGlyph));
            Status = value ? "一時停止中" : Status;
        }
    }

    public string PauseText => IsPaused ? "再開" : "一時停止";
    public string PauseGlyph => IsPaused ? "\uE768" : "\uE769";   // Play / Pause
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string StartupBadge { get => _startupBadge; private set => SetProperty(ref _startupBadge, value); }

    /// <summary>Starts sampling; the first snapshot is taken off the UI thread so it never delays the first frame.</summary>
    public void Start()
    {
        if (!IsPaused) _timer.Start();   // Pause may have been pressed before the application became idle
        _ = SampleAsync();
    }

    public void Stop() => _timer.Stop();

    private async Task SampleAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            long started = Stopwatch.GetTimestamp();
            var snapshot = await Task.Run(_sampler.Capture);
            double captureMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            double elapsed = _previous == null ? 0 : (snapshot.Timestamp - _previous.Timestamp) / (double)Stopwatch.Frequency;
            long applying = Stopwatch.GetTimestamp();
            double io = Processes.Apply(snapshot, elapsed, snapshot.Memory.TotalPhysical);
            Performance.Apply(_previous, snapshot, io);
            _previous = snapshot;
            double applyMs = Stopwatch.GetElapsedTime(applying).TotalMilliseconds;
            if (!IsPaused) Status = $"更新 {DateTime.Now:HH:mm:ss} · 取得 {captureMs:0.0} ms · 反映 {applyMs:0.00} ms · CPU {Performance.CpuText} · メモリ {Performance.MemoryPercentText}";
        }
        catch (Exception ex) { Status = "取得に失敗しました: " + ex.Message; }
        finally { _sampling = false; }
    }

    private void UpdateStartupBadge()
    {
        if (StartupProbe.Current is { } m) StartupBadge = $"起動 {m.ProcessToFirstFrame:0} ms";
    }

    private static Brush Frozen(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }
}

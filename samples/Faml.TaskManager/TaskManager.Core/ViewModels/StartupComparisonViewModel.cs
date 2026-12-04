using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using TaskManager.Core.Mvvm;
using TaskManager.Core.Services;

namespace TaskManager.Core.ViewModels;

public sealed class MetricRowViewModel
{
    private const double BarWidth = 320;
    private static readonly Brush Better = Frozen(0x2A, 0x9D, 0x4B), Worse = Frozen(0xD1, 0x34, 0x38), Neutral = Frozen(0x8A, 0x8A, 0x8A);

    public MetricRowViewModel(MetricComparison c)
    {
        string f = c.Metric.Unit == "" ? "0" : "0.0";
        string unit = c.Metric.Unit == "" ? "" : " " + c.Metric.Unit;
        Label = c.Metric.Label;
        Description = c.Metric.Description;
        FamlText = c.Faml.Median.ToString(f) + unit;
        XamlText = c.Xaml.Median.ToString(f) + unit;
        FamlDetail = $"p90 {c.Faml.P90.ToString(f)} · 最小 {c.Faml.Min.ToString(f)} · σ {c.Faml.StdDev.ToString(f)}";
        XamlDetail = $"p90 {c.Xaml.P90.ToString(f)} · 最小 {c.Xaml.Min.ToString(f)} · σ {c.Xaml.StdDev.ToString(f)}";
        double max = Math.Max(Math.Max(c.Faml.Median, c.Xaml.Median), 1e-9);
        FamlBarWidth = Math.Max(2, BarWidth * c.Faml.Median / max);
        XamlBarWidth = Math.Max(2, BarWidth * c.Xaml.Median / max);
        double diff = c.Faml.Median - c.Xaml.Median;
        bool negligible = Math.Abs(c.Reduction) < 0.02;
        string signed = diff.ToString("+" + f + ";-" + f) + unit;
        DeltaText = negligible ? $"差なし ({signed})" : diff < 0 ? $"FAML が {c.Reduction:0.0%} 削減 ({signed})" : $"FAML が {-c.Reduction:0.0%} 増加 ({signed})";
        DeltaBrush = negligible ? Neutral : diff < 0 ? Better : Worse;
    }

    public string Label { get; }
    public string Description { get; }
    public string FamlText { get; }
    public string XamlText { get; }
    public string FamlDetail { get; }
    public string XamlDetail { get; }
    public double FamlBarWidth { get; }
    public double XamlBarWidth { get; }
    public string DeltaText { get; }
    public Brush DeltaBrush { get; }

    private static Brush Frozen(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }
}

public sealed class StartupComparisonViewModel : ObservableObject
{
    private readonly IDesktopService _desktop;
    private BenchmarkMode _selectedMode;
    private int _selectedRuns = 10;
    private double _progress;
    private string _progressText = "", _headline = "", _subHeadline = "", _modeStatus = "";
    private BenchmarkReport? _report;

    public StartupComparisonViewModel(IDesktopService desktop)
    {
        _desktop = desktop;
        Modes = BenchmarkMode.Defaults();
        _selectedMode = Modes[0];
        RunCommand = new AsyncRelayCommand(RunAsync, () => SelectedMode.IsAvailable);
        CopyCommand = new RelayCommand(() => _desktop.SetClipboardText(_report!.ToMarkdown()), () => _report != null);
        UpdateModeStatus();
        StartupProbe.Completed += (_, _) => OnCurrentChanged();
        OnCurrentChanged();
    }

    public IReadOnlyList<BenchmarkMode> Modes { get; }
    public IReadOnlyList<int> RunOptions { get; } = [5, 10, 20, 30];
    public AsyncRelayCommand RunCommand { get; }
    public RelayCommand CancelCommand => RunCommand.CancelCommand;
    public RelayCommand CopyCommand { get; }
    public ObservableCollection<MetricRowViewModel> Rows { get; } = new();

    public BenchmarkMode SelectedMode
    {
        get => _selectedMode;
        set { if (value != null && SetProperty(ref _selectedMode, value)) { UpdateModeStatus(); RunCommand.RaiseCanExecuteChanged(); } }
    }
    public int SelectedRuns { get => _selectedRuns; set => SetProperty(ref _selectedRuns, value); }
    public string ModeStatus { get => _modeStatus; private set => SetProperty(ref _modeStatus, value); }
    public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }
    public string ProgressText { get => _progressText; private set => SetProperty(ref _progressText, value); }
    public string Headline { get => _headline; private set => SetProperty(ref _headline, value); }
    public string SubHeadline { get => _subHeadline; private set => SetProperty(ref _subHeadline, value); }
    public Visibility ResultsVisibility => _report == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PlaceholderVisibility => _report == null ? Visibility.Visible : Visibility.Collapsed;

    // This process (the build that is running now)
    public string CurrentImplementation => StartupProbe.Implementation;
    public string CurrentFirstFrame => Ms(m => m.ProcessToFirstFrame);
    public string CurrentRuntime => Ms(m => m.RuntimeStartup);
    public string CurrentIdle => Ms(m => m.ProcessToIdle);
    public string CurrentAppInitialize => Ms(m => m.AppInitialize);
    public string CurrentWindowInitialize => Ms(m => m.WindowInitialize);
    public string CurrentShow => Ms(m => m.ShowToFirstFrame);
    public string CurrentAssemblies => StartupProbe.Current is { } m ? $"{m.AssemblyCount} 個 (System.Xaml: {(m.SystemXamlLoaded ? "読み込み済み" : "未読み込み")})" : "計測中…";
    public string CurrentAllocated => StartupProbe.Current is { } m ? (m.AllocatedBytes / 1048576.0).ToString("0.0") + " MB" : "計測中…";

    private static string Ms(Func<StartupMetrics, double> select) => StartupProbe.Current is { } m ? select(m).ToString("0.0") + " ms" : "計測中…";

    private void OnCurrentChanged()
    {
        foreach (var name in new[] { nameof(CurrentFirstFrame), nameof(CurrentIdle), nameof(CurrentRuntime), nameof(CurrentAppInitialize), nameof(CurrentWindowInitialize), nameof(CurrentShow), nameof(CurrentAssemblies), nameof(CurrentAllocated) })
            OnPropertyChanged(name);
    }

    private void UpdateModeStatus() => ModeStatus = SelectedMode.IsAvailable
        ? $"比較対象: {SelectedMode.FamlPath} と {SelectedMode.XamlPath}"
        : "比較対象が見つかりません。samples\\Faml.TaskManager\\Measure-Startup.ps1 でビルドしてください" + (SelectedMode.Key == "r2r" ? " (-ReadyToRun)。" : "。");

    private async Task RunAsync(CancellationToken cancellation)
    {
        var mode = SelectedMode;
        int runs = SelectedRuns;
        Progress = 0;
        var progress = new Progress<BenchmarkProgress>(p => { Progress = p.Total == 0 ? 0 : p.Completed * 100.0 / p.Total; ProgressText = p.Message; });
        try
        {
            var report = await Task.Run(() => StartupBenchmark.RunAsync(mode, runs, 2, progress, cancellation), cancellation);
            Show(report);
            ProgressText = $"完了: {report.Finished:HH:mm:ss}";
        }
        catch (OperationCanceledException) { ProgressText = "取り消しました。"; throw; }
        catch (Exception ex) { ProgressText = "失敗しました。"; _desktop.ShowError("起動時間を比較できませんでした。\n" + ex.Message, "起動時間の比較"); }
    }

    private void Show(BenchmarkReport report)
    {
        _report = report;
        Rows.Clear();
        foreach (var c in report.Comparisons) Rows.Add(new MetricRowViewModel(c));
        var first = report.Comparisons.First(c => c.Metric.Key == "firstFrame");
        var window = report.Comparisons.First(c => c.Metric.Key == "window");
        double saved = first.Xaml.Median - first.Faml.Median;
        Headline = saved > 0
            ? $"FAML は初回フレームまで {saved:0} ms ({first.Reduction:0.0%}) 速く表示されました"
            : $"この計測では FAML の初回フレームは XAML より {-saved:0} ms 遅くなりました";
        SubHeadline = $"UI ツリー構築 (MainWindow.InitializeComponent): FAML {window.Faml.Median:0.0} ms / XAML {window.Xaml.Median:0.0} ms ({window.Reduction:+0.0%;-0.0%} 削減) · {report.Mode.Label} · 各 {report.Runs} 回の中央値";
        OnPropertyChanged(nameof(ResultsVisibility));
        OnPropertyChanged(nameof(PlaceholderVisibility));
        CopyCommand.RaiseCanExecuteChanged();
    }
}

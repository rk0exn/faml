using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TaskManager.Core.Services;

public sealed record BenchmarkMode(string Key, string Label, string FamlPath, string XamlPath, string Runtime = "")
{
    public bool IsAvailable => File.Exists(FamlPath) && File.Exists(XamlPath);
    public override string ToString() => Label;

    /// <summary>Release builds (JIT), ReadyToRun publishes and the .NET Framework 4.8.1 builds, from the paths baked in by TaskManager.Apps.props.</summary>
    public static IReadOnlyList<BenchmarkMode> Defaults(Assembly? assembly = null)
    {
        var metadata = (assembly ?? Assembly.GetEntryAssembly() ?? typeof(BenchmarkMode).Assembly)
            .GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value ?? "");
        string Get(string key) => metadata.TryGetValue(key, out var value) ? value : "";
        // The measured applications' runtime (not the benchmark's own): .NET of the JIT/ReadyToRun builds, or 4.8.1.
        string net = Get("TaskManager.DotNet") is { Length: > 3 } tfm && tfm.StartsWith("net", StringComparison.Ordinal) ? ".NET " + tfm.Substring(3) : ".NET";
        return
        [
            new("jit", "Release ビルド (JIT)", Get("TaskManager.FamlBuild"), Get("TaskManager.XamlBuild"), net),
            new("r2r", "ReadyToRun 発行 (事前コンパイル)", Get("TaskManager.FamlReadyToRun"), Get("TaskManager.XamlReadyToRun"), net),
            new("net481", ".NET Framework 4.8.1 ビルド", Get("TaskManager.FamlNet481"), Get("TaskManager.XamlNet481"), ".NET Framework 4.8.1"),
        ];
    }
}

/// <summary>
/// Launch conditions. By default the runtime tuning variables a developer may have set (for example
/// COMPLUS_ReadyToRun=0, which disables the precompiled framework code and slows WPF startup several times) are removed
/// from the child processes, so both builds start as they do for users; <see cref="InheritRuntimeSettings"/> keeps them.
/// <see cref="FamlEnvironment"/> is applied to the FAML build only (for example FAML_WARMUP=0, FAML_DEFER=0).
/// </summary>
public sealed record BenchmarkOptions(bool InheritRuntimeSettings = false, IReadOnlyDictionary<string, string>? FamlEnvironment = null)
{
    public static readonly string[] RuntimeSettings =
    [
        "ReadyToRun", "TieredCompilation", "TC_QuickJit", "TC_QuickJitForLoops", "TieredPGO", "ZapDisable", "JitStress", "OSR_HitLimit",
    ];

    public static IEnumerable<string> FindRuntimeSettings() =>
        Environment.GetEnvironmentVariables().Keys.Cast<string>()
            .Where(k => RuntimeSettings.Any(s => k.Equals("DOTNET_" + s, StringComparison.OrdinalIgnoreCase) || k.Equals("COMPlus_" + s, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
}

public readonly record struct BenchmarkProgress(int Completed, int Total, string Message);

public sealed record Statistics(double Median, double Mean, double Min, double Max, double P90, double StdDev)
{
    public static Statistics Of(IEnumerable<double> source)
    {
        var v = source.OrderBy(x => x).ToArray();
        if (v.Length == 0) return new(0, 0, 0, 0, 0, 0);
        double mean = v.Average();
        double Percentile(double p) { double r = p * (v.Length - 1); int lo = (int)Math.Floor(r), hi = (int)Math.Ceiling(r); return v[lo] + (v[hi] - v[lo]) * (r - lo); }
        return new(Percentile(0.5), mean, v[0], v[^1], Percentile(0.9), Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / v.Length));
    }
}

/// <summary>One compared quantity; lower is better for all of them.</summary>
public sealed record BenchmarkMetric(string Key, string Label, string Description, string Unit, Func<StartupMetrics, double> Select)
{
    public static IReadOnlyList<BenchmarkMetric> All { get; } =
    [
        new("firstFrame", "初回フレームまで", "プロセス開始 → ContentRendered (利用者が待つ時間)", "ms", m => m.ProcessToFirstFrame),
        new("idle", "UI 完成まで", "プロセス開始 → 保留中の構築 (faml:Defer) を含めて UI が完成しアイドルになるまで", "ms", m => m.ProcessToIdle),
        new("window", "MainWindow.InitializeComponent", "ウィンドウの UI ツリー構築 (FAML: 生成 C#、XAML: BAML 解析)", "ms", m => m.WindowInitialize),
        new("app", "App 初期化", "App() → OnStartup (アプリ リソース、スタイル、テンプレート)", "ms", m => m.AppInitialize),
        new("show", "表示 → 初回フレーム", "ViewModel 接続、テンプレート適用、レイアウト、描画", "ms", m => m.ShowToFirstFrame),
        new("runtime", "ランタイム起動 (基準)", "プロセス開始 → App() (.NET ホスト。両者で同一のはず)", "ms", m => m.RuntimeStartup),
        new("alloc", "マネージド割り当て", "初回フレームまでの割り当て総量", "MB", m => m.AllocatedBytes / 1048576.0),
        new("assemblies", "読み込みアセンブリ数", "初回フレーム時点", "", m => m.AssemblyCount),
    ];
}

public sealed record MetricComparison(BenchmarkMetric Metric, Statistics Faml, Statistics Xaml)
{
    /// <summary>Relative reduction of the FAML median against XAML (positive: FAML is lower).</summary>
    public double Reduction => Xaml.Median <= 0 ? 0 : (Xaml.Median - Faml.Median) / Xaml.Median;
}

public sealed record BenchmarkReport(BenchmarkMode Mode, int Runs, int Warmup, IReadOnlyList<StartupMetrics> Faml, IReadOnlyList<StartupMetrics> Xaml, DateTime Finished, BenchmarkOptions Options)
{
    public IReadOnlyList<MetricComparison> Comparisons { get; } = BenchmarkMetric.All
        .Select(m => new MetricComparison(m, Statistics.Of(Faml.Select(m.Select)), Statistics.Of(Xaml.Select(m.Select)))).ToArray();

    public string ToMarkdown()
    {
        var c = CultureInfo.InvariantCulture;
        var b = new StringBuilder();
        b.AppendLine($"### FAML vs XAML 起動時間 — {Mode.Label}");
        b.AppendLine();
        b.AppendLine(string.Format(c, "{0:yyyy-MM-dd HH:mm}、{1}、{2}、論理プロセッサ {3}。各 {4} 回 (ウォームアップ {5} 回を除外、交互に起動)。値は中央値 (括弧内は p90)。",
            Finished, Mode.Runtime.Length > 0 ? Mode.Runtime : ".NET", Environment.OSVersion.VersionString, SystemSampler.LogicalProcessors, Runs, Warmup));
        b.AppendLine();
        b.AppendLine("| 指標 | FAML | XAML | 差 (FAML − XAML) | 削減率 |");
        b.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        foreach (var r in Comparisons)
        {
            string f = r.Metric.Unit == "" ? "0" : "0.0";
            b.AppendLine(string.Format(c, "| {0} | {1} ({2}) {6} | {3} ({4}) {6} | {5} {6} | {7:+0.0%;-0.0%;0.0%} |",
                r.Metric.Label, r.Faml.Median.ToString(f, c), r.Faml.P90.ToString(f, c), r.Xaml.Median.ToString(f, c), r.Xaml.P90.ToString(f, c),
                (r.Faml.Median - r.Xaml.Median).ToString("+" + f + ";-" + f + ";" + f, c), r.Metric.Unit, r.Reduction).Replace("  |", " |"));
        }
        var removed = BenchmarkOptions.FindRuntimeSettings().Select(k => $"{k}={Environment.GetEnvironmentVariable(k)}").ToArray();
        if (removed.Length > 0)
            b.AppendLine(Options.InheritRuntimeSettings ? $"> 注意: 実行時設定 {string.Join(", ", removed)} を引き継いで計測しました (標準の条件ではありません)。" : $"> 実行時設定 {string.Join(", ", removed)} は子プロセスでは解除し、標準の条件で計測しました。");
        if (Options.FamlEnvironment is { Count: > 0 } env)
            b.AppendLine($"> FAML 版のみ: {string.Join(", ", env.Select(e => e.Key + "=" + e.Value))}");
        if (removed.Length > 0 || Options.FamlEnvironment is { Count: > 0 }) b.AppendLine();
        bool xamlLoaded = Faml.Any(m => m.SystemXamlLoaded);
        b.AppendLine();
        b.AppendLine($"System.Xaml の読み込み: FAML {(xamlLoaded ? "あり" : "なし")}、XAML {(Xaml.Any(m => m.SystemXamlLoaded) ? "あり" : "なし")}。");
        return b.ToString();
    }
}

/// <summary>
/// Starts the FAML and the XAML build alternately (A B, B A, ...) with --startup-probe, so drift in machine load
/// affects both equally, discards the warm-up launches, and collects the metrics each process reports.
/// </summary>
public static class StartupBenchmark
{
    public static async Task<BenchmarkReport> RunAsync(BenchmarkMode mode, int runs, int warmup, IProgress<BenchmarkProgress>? progress, CancellationToken cancellation, BenchmarkOptions? options = null)
    {
        options ??= new BenchmarkOptions();
        if (!mode.IsAvailable) throw new FileNotFoundException($"Build both applications first ({mode.FamlPath}, {mode.XamlPath}).");
        var faml = new List<StartupMetrics>();
        var xaml = new List<StartupMetrics>();
        int total = (runs + warmup) * 2, done = 0;
        string directory = Path.Combine(Path.GetTempPath(), "faml-taskmanager-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            for (int i = 0; i < runs + warmup; i++)
            {
                var order = i % 2 == 0 ? new[] { ("FAML", mode.FamlPath, faml), ("XAML", mode.XamlPath, xaml) } : new[] { ("XAML", mode.XamlPath, xaml), ("FAML", mode.FamlPath, faml) };
                foreach (var (name, path, results) in order)
                {
                    cancellation.ThrowIfCancellationRequested();
                    progress?.Report(new(done, total, i < warmup ? $"ウォームアップ {i + 1}/{warmup}: {name}" : $"計測 {i - warmup + 1}/{runs}: {name}"));
                    var metrics = await LaunchAsync(path, Path.Combine(directory, $"{name}-{i}.json"), options, name == "FAML", cancellation);
                    if (i >= warmup) results.Add(metrics);
                    progress?.Report(new(++done, total, $"{name}: 初回フレーム {metrics.ProcessToFirstFrame:0.0} ms"));
                    await Task.Delay(250, cancellation);
                }
            }
        }
        finally
        {
            try { Directory.Delete(directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return new BenchmarkReport(mode, runs, warmup, faml, xaml, DateTime.Now, options);
    }

    private static async Task<StartupMetrics> LaunchAsync(string path, string output, BenchmarkOptions options, bool faml, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! };
        if (!options.InheritRuntimeSettings)
            foreach (var key in BenchmarkOptions.FindRuntimeSettings()) start.Environment.Remove(key);
        if (faml && options.FamlEnvironment != null)
            foreach (var (key, value) in options.FamlEnvironment) start.Environment[key] = value;
        start.ArgumentList.Add("--startup-probe");
        start.ArgumentList.Add(output);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {path}.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }   // exited or exiting
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(path)} did not report its startup within 60 seconds.");
        }
        if (!File.Exists(output)) throw new InvalidOperationException($"{Path.GetFileName(path)} exited ({process.ExitCode}) without startup metrics.");
        return StartupProbe.Read(output);
    }
}

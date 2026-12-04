using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace TaskManager.Core.Services;

/// <summary>Startup timings of one process (milliseconds unless stated otherwise).</summary>
public sealed record StartupMetrics(
    string Implementation,
    double ProcessToFirstFrame,
    double RuntimeStartup,
    double AppInitialize,
    double WindowInitialize,
    double ShowToFirstFrame,
    double ProcessToIdle,
    long AllocatedBytes,
    int AssemblyCount,
    bool SystemXamlLoaded,
    long WorkingSet);

/// <summary>
/// Records the startup milestones of the running application. The same calls are made by the FAML and the XAML
/// build (shared code-behind), so the only difference between the two measurements is how the UI tree is built.
///   process start ─ App() ─ OnStartup ─ MainWindow.InitializeComponent ─ ContentRendered (first frame)
///   ─ ApplicationIdle (all queued work done, including FAML's deferred subtrees: the UI is complete)
/// </summary>
public static class StartupProbe
{
    private static long _appCreated, _startup, _windowStart, _windowEnd, _firstFrame;
    private static DateTime _processStartUtc;
    private static DateTime _appCreatedUtc;

    /// <summary>"FAML" or "XAML", from the entry assembly's TaskManager.Implementation metadata.</summary>
    public static string Implementation { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "TaskManager.Implementation")?.Value ?? "?";

    /// <summary>Set by <c>--startup-probe &lt;file&gt;</c>: write the metrics there after the first frame and exit.</summary>
    public static string? ProbeOutputPath { get; private set; }

    public static StartupMetrics? Current { get; private set; }
    public static event EventHandler? Completed;

    public static void AppCreated(string[] args)
    {
        _appCreated = Stopwatch.GetTimestamp();
        _appCreatedUtc = DateTime.UtcNow;
#if NETFRAMEWORK
        // .NET Framework counts allocations per AppDomain once monitoring is on (GC.GetTotalAllocatedBytes polyfill).
        AppDomain.MonitoringIsEnabled = true;
#endif
        using (var process = Process.GetCurrentProcess()) _processStartUtc = process.StartTime.ToUniversalTime();
        int index = Array.IndexOf(args, "--startup-probe");
        if (index >= 0 && index + 1 < args.Length) ProbeOutputPath = args[index + 1];
    }

    public static void StartupBegins() => _startup = Stopwatch.GetTimestamp();
    public static void WindowInitializing() => _windowStart = Stopwatch.GetTimestamp();
    public static void WindowInitialized() => _windowEnd = Stopwatch.GetTimestamp();

    public static void FirstFrame()
    {
        if (_firstFrame == 0) _firstFrame = Stopwatch.GetTimestamp();
    }

    /// <summary>Called at ApplicationIdle after the first frame: completes the metrics (and the probe file).</summary>
    public static void Idle()
    {
        if (Current != null) return;
        long now = Stopwatch.GetTimestamp();
        double runtime = (_appCreatedUtc - _processStartUtc).TotalMilliseconds;
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        using var process = Process.GetCurrentProcess();
        Current = new StartupMetrics(
            Implementation,
            runtime + Ms(_appCreated, _firstFrame),
            runtime,
            Ms(_appCreated, _startup),
            Ms(_windowStart, _windowEnd),
            Ms(_windowEnd, _firstFrame),
            runtime + Ms(_appCreated, now),
            GC.GetTotalAllocatedBytes(),
            assemblies.Length,
            assemblies.Any(a => a.GetName().Name == "System.Xaml"),
            process.WorkingSet64);
        if (ProbeOutputPath != null) File.WriteAllText(ProbeOutputPath, JsonSerializer.Serialize(Current));
        Completed?.Invoke(null, EventArgs.Empty);
    }

    public static StartupMetrics Read(string path) =>
        JsonSerializer.Deserialize<StartupMetrics>(File.ReadAllText(path)) ?? throw new InvalidDataException($"No startup metrics in {path}.");

    private static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;
}

using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace Faml.Benchmark;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--worker")
            return Worker(args);

        int count = args.Length == 0 ? 1000 : int.Parse(args[0], CultureInfo.InvariantCulture);
        if (count < 1 || count > 100000)
            throw new ArgumentOutOfRangeException(nameof(args), "Count must be between 1 and 100000.");

        Console.WriteLine($".NET {Environment.Version}; {Environment.OSVersion}; {Environment.ProcessorCount} logical processors");
        Console.WriteLine($"Independent process per implementation; {count} measured instances, 100 warm-up instances.");
        Console.WriteLine("First construction excludes process startup; warm timing excludes later Close(). No windows are shown.");
        Console.WriteLine("Allocated bytes are current-thread managed allocations only. This is one small tree, not a general performance claim.");
        foreach (string implementation in new[] { "FAML", "XAML" })
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            start.ArgumentList.Add("--worker");
            start.ArgumentList.Add(implementation);
            start.ArgumentList.Add(count.ToString(CultureInfo.InvariantCulture));
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start benchmark worker.");
            process.WaitForExit();
            if (process.ExitCode != 0) return process.ExitCode;
        }
        return 0;
    }

    private static int Worker(string[] args)
    {
        string implementation = args[1];
        int count = int.Parse(args[2], CultureInfo.InvariantCulture);
        Func<Window> factory = implementation switch
        {
            "FAML" => static () => new FamlWindow(),
            "XAML" => static () => new XamlWindow(),
            _ => throw new ArgumentException("Unknown implementation.")
        };

        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        Window first = factory();
        long firstTicks = Stopwatch.GetTimestamp() - started;
        long firstBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Validate(first);
        first.Close();

        for (int i = 0; i < 100; i++) factory().Close();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var windows = new Window[count];
        before = GC.GetAllocatedBytesForCurrentThread();
        started = Stopwatch.GetTimestamp();
        for (int i = 0; i < windows.Length; i++) windows[i] = factory();
        long warmTicks = Stopwatch.GetTimestamp() - started;
        long warmBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        foreach (var window in windows) window.Close();

        Console.WriteLine(FormattableString.Invariant($"{implementation}: first {firstTicks * 1000.0 / Stopwatch.Frequency:F3} ms, {firstBytes:N0} bytes; warm {warmTicks * 1000.0 / Stopwatch.Frequency:F3} ms total, {warmTicks * 1_000_000.0 / Stopwatch.Frequency / count:F3} us/instance, {warmBytes / (double)count:N0} bytes/instance"));
        return 0;
    }

    private static void Validate(Window window)
    {
        if (window.Title != "Benchmark" || window.Width != 640 || window.Height != 480 ||
            window.Content is not Grid { Children.Count: 1 } grid ||
            grid.Children[0] is not TextBlock { Text: "Hello, World!" })
            throw new InvalidOperationException("Generated tree does not match the benchmark specification.");
    }
}

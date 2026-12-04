using System;
using System.Diagnostics;
using TaskManager.Core.Services;
using TaskManager.Core.ViewModels;

namespace TaskManager.StartupBench;

/// <summary>Measures one sampling cycle of the task manager core: kernel snapshot, then the view model update.</summary>
internal static class CoreBenchmark
{
    private sealed class NoDesktop : IDesktopService
    {
        public bool Confirm(string message, string title, string confirmText = "OK") => false;
        public void ShowError(string message, string title) { }
        public void SetClipboardText(string text) { }
        public void ShowInExplorer(string path) { }
    }

    public static void Run(int iterations)
    {
        var sampler = new SystemSampler();
        var processes = new ProcessListViewModel(new NoDesktop());
        var performance = new PerformanceViewModel();
        SystemSnapshot? previous = null;
        for (int i = 0; i < 50; i++) Cycle();   // warm-up (JIT tiering, buffers, caches)
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();

        long captureTicks = 0, applyTicks = 0, captureBytes = 0, applyBytes = 0;
        int gen0 = GC.CollectionCount(0), count = 0;
        for (int i = 0; i < iterations; i++)
        {
            long b0 = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
            var snapshot = sampler.Capture();
            long t1 = Stopwatch.GetTimestamp(), b1 = GC.GetAllocatedBytesForCurrentThread();
            Apply(snapshot);
            long t2 = Stopwatch.GetTimestamp(), b2 = GC.GetAllocatedBytesForCurrentThread();
            captureTicks += t1 - t0; applyTicks += t2 - t1; captureBytes += b1 - b0; applyBytes += b2 - b1;
            count = processes.Count;
        }
        double us(long ticks) => ticks * 1e6 / Stopwatch.Frequency / iterations;
        Console.WriteLine($"Core cycle, {iterations} iterations, {count} processes, {Environment.ProcessorCount} logical processors:");
        Console.WriteLine($"  capture (kernel snapshot) : {us(captureTicks),8:0.0} us/cycle, {captureBytes / iterations,9:N0} B/cycle");
        Console.WriteLine($"  apply (view models)       : {us(applyTicks),8:0.0} us/cycle, {applyBytes / iterations,9:N0} B/cycle");
        Console.WriteLine($"  total                     : {us(captureTicks + applyTicks),8:0.0} us/cycle, {(captureBytes + applyBytes) / iterations,9:N0} B/cycle, gen0 GCs {GC.CollectionCount(0) - gen0}");

        void Cycle() => Apply(sampler.Capture());
        void Apply(SystemSnapshot snapshot)
        {
            double elapsed = previous == null ? 0 : Math.Max(1e-3, (snapshot.Timestamp - previous.Timestamp) / (double)Stopwatch.Frequency);
            double io = processes.Apply(snapshot, elapsed, snapshot.Memory.TotalPhysical);
            performance.Apply(previous, snapshot, io);
            previous = snapshot;
        }
    }
}

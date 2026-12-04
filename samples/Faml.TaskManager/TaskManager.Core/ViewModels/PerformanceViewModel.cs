using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Microsoft.Win32;
using TaskManager.Core.Mvvm;
using TaskManager.Core.Services;

namespace TaskManager.Core.ViewModels;

public sealed class CoreViewModel : ObservableObject
{
    private string _usageText = "0%";

    public CoreViewModel(int index) => Label = $"CPU {index}";
    public string Label { get; }
    public SampleHistory Values { get; } = new();
    public string UsageText { get => _usageText; private set => SetProperty(ref _usageText, value); }

    internal void Add(double usage)
    {
        Values.Add(usage);
        UsageText = Format.WholePercent(usage);
    }
}

public sealed class PerformanceViewModel : ObservableObject
{
    private double _cpuUsage, _ioMaximum = 1;
    private string _cpuText = "", _memoryText = "", _memoryPercentText = "", _ioText = "", _inUse = "", _available = "", _committed = "",
        _cached = "", _pagedPool = "", _nonPagedPool = "", _processes = "", _threads = "", _handles = "", _uptime = "";

    public PerformanceViewModel()
    {
        for (int i = 0; i < SystemSampler.LogicalProcessors; i++) Cores.Add(new CoreViewModel(i));
        CoreColumns = SystemSampler.LogicalProcessors <= 4 ? SystemSampler.LogicalProcessors : SystemSampler.LogicalProcessors <= 16 ? 8 : 16;
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        CpuName = (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "CPU";
        BaseSpeedText = key?.GetValue("~MHz") is int mhz ? (mhz / 1000.0).ToString("0.00") + " GHz" : "—";
        LogicalProcessorsText = SystemSampler.LogicalProcessors.ToString();
    }

    public ObservableCollection<CoreViewModel> Cores { get; } = new();
    public int CoreColumns { get; }
    public string CpuName { get; }
    public string BaseSpeedText { get; }
    public string LogicalProcessorsText { get; }

    public double CpuUsage { get => _cpuUsage; private set => SetProperty(ref _cpuUsage, value); }
    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }
    public SampleHistory CpuValues { get; } = new();
    public string MemoryText { get => _memoryText; private set => SetProperty(ref _memoryText, value); }
    public string MemoryPercentText { get => _memoryPercentText; private set => SetProperty(ref _memoryPercentText, value); }
    public SampleHistory MemoryValues { get; } = new();
    public string IoText { get => _ioText; private set => SetProperty(ref _ioText, value); }
    public SampleHistory IoValues { get; } = new();
    public double IoMaximum { get => _ioMaximum; private set => SetProperty(ref _ioMaximum, value); }
    public string InUseText { get => _inUse; private set => SetProperty(ref _inUse, value); }
    public string AvailableText { get => _available; private set => SetProperty(ref _available, value); }
    public string CommittedText { get => _committed; private set => SetProperty(ref _committed, value); }
    public string CachedText { get => _cached; private set => SetProperty(ref _cached, value); }
    public string PagedPoolText { get => _pagedPool; private set => SetProperty(ref _pagedPool, value); }
    public string NonPagedPoolText { get => _nonPagedPool; private set => SetProperty(ref _nonPagedPool, value); }
    public string ProcessesText { get => _processes; private set => SetProperty(ref _processes, value); }
    public string ThreadsText { get => _threads; private set => SetProperty(ref _threads, value); }
    public string HandlesText { get => _handles; private set => SetProperty(ref _handles, value); }
    public string UptimeText { get => _uptime; private set => SetProperty(ref _uptime, value); }

    internal void Apply(SystemSnapshot? previous, SystemSnapshot current, double ioBytesPerSecond)
    {
        if (previous != null)
        {
            CpuUsage = CpuTimes.Usage(previous.Total, current.Total);
            var before = previous.Cores;
            var now = current.Cores;
            for (int i = 0; i < Cores.Count && i < now.Length && i < before.Length; i++)
                Cores[i].Add(CpuTimes.Usage(before[i], now[i]));
            IoValues.Add(ioBytesPerSecond);
            IoMaximum = IoValues.Max(1024 * 1024);
            IoText = Format.Rate(ioBytesPerSecond);
            // CPU usage is a delta: the first snapshot has none (no 0% point, like the per-core and I/O graphs).
            CpuText = Format.Percent(CpuUsage);
            CpuValues.Add(CpuUsage);
        }

        var m = current.Memory;
        long used = m.TotalPhysical - m.AvailablePhysical;
        MemoryValues.Add(m.TotalPhysical > 0 ? used * 100.0 / m.TotalPhysical : 0);
        MemoryText = $"{Format.Bytes(used)} / {Format.Bytes(m.TotalPhysical)}";
        MemoryPercentText = $"{m.Load}%";
        InUseText = Format.Bytes(used);
        AvailableText = Format.Bytes(m.AvailablePhysical);
        CommittedText = $"{Format.Bytes(m.CommitTotal)} / {Format.Bytes(m.CommitLimit)}";
        CachedText = Format.Bytes(m.SystemCache);
        PagedPoolText = Format.Bytes(m.PagedPool);
        NonPagedPoolText = Format.Bytes(m.NonPagedPool);
        ProcessesText = Format.Number(current.ProcessCount);
        ThreadsText = Format.Number(current.ThreadCount);
        HandlesText = Format.Number(current.HandleCount);
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        UptimeText = $"{(int)up.TotalDays}:{up.Hours:00}:{up.Minutes:00}:{up.Seconds:00}";
    }
}

using System;
using System.Windows.Media;
using TaskManager.Core.Mvvm;
using TaskManager.Core.Services;

namespace TaskManager.Core.ViewModels;

public sealed class ProcessItemViewModel : ObservableObject
{
    private double _cpu, _ioRate;
    private long _privateWorkingSet, _workingSet, _privateBytes, _memoryKey = long.MinValue, _ioKey = -1;
    private int _threads, _handles, _priority = -1, _cpuTenths = -1, _cpuLevel, _memoryLevel;
    private string _cpuText = "", _memoryText = "", _ioText = "", _priorityText = "";
    private long _lastCpuTime = -1, _lastIoBytes;

    public ProcessItemViewModel(in ProcessSample sample)
    {
        Id = sample.Id;
        Name = sample.Name;
        CreateTime = sample.CreateTime;
        ParentId = sample.ParentId;
        SessionId = sample.SessionId;
        StartTimeText = sample.CreateTime > 0 ? DateTime.FromFileTime(sample.CreateTime).ToString("yyyy/MM/dd HH:mm:ss") : "—";
    }

    public int Id { get; }
    public string Name { get; }
    public long CreateTime { get; }
    public int ParentId { get; }
    public int SessionId { get; }
    public string StartTimeText { get; }
    internal int Generation { get; set; }
    private bool _isSearchMatch = true;
    /// <summary>Whether the row matches the search text; the list filters on it live (no view refresh per keystroke).</summary>
    public bool IsSearchMatch { get => _isSearchMatch; internal set => SetProperty(ref _isSearchMatch, value); }

    public double Cpu { get => _cpu; private set => SetProperty(ref _cpu, value); }
    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }
    public Brush CpuBrush => Format.Heat(_cpuLevel);
    public long PrivateWorkingSet { get => _privateWorkingSet; private set => SetProperty(ref _privateWorkingSet, value); }
    public string MemoryText { get => _memoryText; private set => SetProperty(ref _memoryText, value); }
    public Brush MemoryBrush => Format.Heat(_memoryLevel);
    public long WorkingSet { get => _workingSet; private set { if (SetProperty(ref _workingSet, value)) OnPropertyChanged(nameof(WorkingSetText)); } }
    public long PrivateBytes { get => _privateBytes; private set { if (SetProperty(ref _privateBytes, value)) OnPropertyChanged(nameof(PrivateBytesText)); } }
    public int Threads { get => _threads; private set => SetProperty(ref _threads, value); }
    public int Handles { get => _handles; private set => SetProperty(ref _handles, value); }
    public int Priority { get => _priority; private set { if (SetProperty(ref _priority, value)) PriorityText = PriorityName(value); } }
    public string PriorityText { get => _priorityText; private set => SetProperty(ref _priorityText, value); }
    public double IoRate { get => _ioRate; private set => SetProperty(ref _ioRate, value); }
    public string IoText { get => _ioText; private set => SetProperty(ref _ioText, value); }
    public string WorkingSetText => Format.Bytes(WorkingSet);
    public string PrivateBytesText => Format.Bytes(PrivateBytes);

    /// <summary>Applies a new sample; returns the I/O bytes transferred since the previous one.</summary>
    internal long Update(in ProcessSample sample, double cpuScale, double elapsedSeconds, long totalPhysical)
    {
        double cpu = 0;
        long io = 0;
        if (_lastCpuTime >= 0 && elapsedSeconds > 0)
        {
            cpu = Math.Clamp((sample.CpuTime - _lastCpuTime) * cpuScale, 0, 100);
            io = Math.Max(0, sample.IoBytes - _lastIoBytes);
        }
        _lastCpuTime = sample.CpuTime;
        _lastIoBytes = sample.IoBytes;

        int tenths = Format.Tenths(cpu);
        if (tenths != _cpuTenths)
        {
            _cpuTenths = tenths;
            Cpu = tenths / 10.0;
            CpuText = Format.Percent(tenths);
            SetLevel(ref _cpuLevel, Format.HeatLevel(cpu / 100), nameof(CpuBrush));
        }
        PrivateWorkingSet = sample.PrivateWorkingSet;
        long memoryKey = Format.BytesKey(sample.PrivateWorkingSet);
        if (memoryKey != _memoryKey)
        {
            _memoryKey = memoryKey;
            MemoryText = Format.Bytes(sample.PrivateWorkingSet);
            SetLevel(ref _memoryLevel, Format.HeatLevel(totalPhysical > 0 ? sample.PrivateWorkingSet * 20.0 / totalPhysical : 0), nameof(MemoryBrush));
        }
        WorkingSet = sample.WorkingSet;
        PrivateBytes = sample.PrivateBytes;
        Threads = sample.Threads;
        Handles = sample.Handles;
        Priority = sample.BasePriority;
        double rate = elapsedSeconds > 0 ? io / elapsedSeconds : 0;
        long ioKey = (long)(rate * 10 / (1L << 20));
        if (ioKey != _ioKey) { _ioKey = ioKey; IoRate = ioKey / 10.0; IoText = Format.Rate(rate); }
        return io;
    }

    /// <summary>Re-reads the heat brushes after a theme change.</summary>
    internal void RefreshBrushes()
    {
        OnPropertyChanged(nameof(CpuBrush));
        OnPropertyChanged(nameof(MemoryBrush));
    }

    private void SetLevel(ref int field, int level, string property)
    {
        if (field == level) return;
        field = level;
        OnPropertyChanged(property);
    }

    private static string PriorityName(int basePriority) => basePriority switch
    {
        >= 24 => "リアルタイム",
        >= 13 => "高",
        >= 10 => "通常以上",
        >= 8 => "通常",
        >= 6 => "通常以下",
        _ => "低",
    };
}

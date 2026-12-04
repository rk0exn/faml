using System;

namespace TaskManager.Core.Services;

/// <summary>One process as reported by the kernel in a single system snapshot.</summary>
public readonly record struct ProcessSample(
    int Id, int ParentId, string Name, long CreateTime, long CpuTime,
    long WorkingSet, long PrivateWorkingSet, long PrivateBytes,
    int Threads, int Handles, int BasePriority, int SessionId, long IoBytes);

public readonly record struct CpuTimes(long Idle, long Busy)
{
    /// <summary>Busy share (0-100) between two samples.</summary>
    public static double Usage(CpuTimes previous, CpuTimes current)
    {
        long idle = current.Idle - previous.Idle, busy = current.Busy - previous.Busy, total = idle + busy;
        return total <= 0 ? 0 : Math.Clamp(busy * 100.0 / total, 0, 100);
    }
}

public readonly record struct MemorySample(
    long TotalPhysical, long AvailablePhysical, long CommitTotal, long CommitLimit,
    long SystemCache, long PagedPool, long NonPagedPool, int Load);

/// <summary>
/// A system snapshot. <see cref="Processes"/> and <see cref="Cores"/> live in buffers the sampler reuses: they stay
/// valid until the second-next <see cref="SystemSampler.Capture"/> (the previous and the current snapshot are both
/// intact, which is all a delta computation needs).
/// </summary>
public sealed class SystemSnapshot(long timestamp, ArraySegment<ProcessSample> processes, CpuTimes total, ArraySegment<CpuTimes> cores,
    MemorySample memory, int processCount, int threadCount, int handleCount)
{
    public long Timestamp { get; } = timestamp;
    public ReadOnlySpan<ProcessSample> Processes => processes;
    public CpuTimes Total { get; } = total;
    public ReadOnlySpan<CpuTimes> Cores => cores;
    public MemorySample Memory { get; } = memory;
    public int ProcessCount { get; } = processCount;
    public int ThreadCount { get; } = threadCount;
    public int HandleCount { get; } = handleCount;
}

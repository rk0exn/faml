using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using TaskManager.Core.Native;

namespace TaskManager.Core.Services;

/// <summary>
/// Reads every process in one NtQuerySystemInformation call, as Windows Task Manager does: no process handle is
/// opened, so protected and elevated processes are included. The kernel call itself is the floor of the cost; the
/// managed side is allocation-free in steady state:
///   - the kernel writes into an unmanaged, 64-byte aligned buffer (NativeMemory) that is reused and only grows;
///   - SYSTEM_PROCESS_INFORMATION entries are read in place through a struct pointer;
///   - per-processor counters are read into a stackalloc buffer;
///   - samples go to two reusable arrays used alternately (previous and current snapshot stay intact);
///   - image names are interned, so an unchanged process never allocates a string again.
/// </summary>
public sealed unsafe class SystemSampler : IDisposable
{
    private const int MaxStackProcessors = 256;
    private byte* _buffer;
    private int _bufferSize = 1 << 20;
    private ProcessSample[] _samplesA = new ProcessSample[512], _samplesB = new ProcessSample[512];
    private readonly CpuTimes[] _coresA = new CpuTimes[LogicalProcessors], _coresB = new CpuTimes[LogicalProcessors];
    private bool _flip;
    private readonly NameTable _names = new();

    public SystemSampler()
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("The task manager requires a 64-bit process.");
        _buffer = (byte*)NativeMemory.AlignedAlloc((nuint)_bufferSize, 64);
    }

    /// <summary>
    /// The machine's logical processors. Not Environment.ProcessorCount: that follows the process's CPU affinity, job
    /// limits and DOTNET_PROCESSOR_COUNT, and would scale every process's CPU share and the core graphs wrongly.
    /// </summary>
    public static int LogicalProcessors { get; } = Math.Max(1, Math.Max(NativeMethods.GetActiveProcessorCount(NativeMethods.AllProcessorGroups), Environment.ProcessorCount));

    public SystemSnapshot Capture()
    {
        ObjectDisposedException.ThrowIf(_buffer == null, this);
        long timestamp = Stopwatch.GetTimestamp();
        // The arrays of the other snapshot are written; _flip changes only when the capture succeeds, so a failed
        // capture never overwrites the previous snapshot (still in use for the deltas).
        bool flip = !_flip;
        ref var samples = ref flip ? ref _samplesA : ref _samplesB;
        int count = ReadProcesses(ref samples, out int threads, out int handles);
        NativeMethods.GetSystemTimes(out long idle, out long kernel, out long user);
        var memoryStatus = new NativeMethods.MemoryStatusEx { Length = sizeof(NativeMethods.MemoryStatusEx) };
        NativeMethods.GlobalMemoryStatusEx(ref memoryStatus);
        NativeMethods.GetPerformanceInfo(out var perf, sizeof(NativeMethods.PerformanceInformation));
        long page = (long)perf.PageSize;
        var memory = new MemorySample((long)memoryStatus.TotalPhys, (long)memoryStatus.AvailPhys,
            (long)perf.CommitTotal * page, (long)perf.CommitLimit * page, (long)perf.SystemCache * page,
            (long)perf.KernelPaged * page, (long)perf.KernelNonpaged * page, memoryStatus.MemoryLoad);
        var cores = flip ? _coresA : _coresB;
        int coreCount = ReadCores(cores);
        _flip = flip;
        return new SystemSnapshot(timestamp, new ArraySegment<ProcessSample>(samples, 0, count), new CpuTimes(idle, kernel + user - idle),
            new ArraySegment<CpuTimes>(cores, 0, coreCount), memory, count, threads, handles);
    }

    private int ReadProcesses(ref ProcessSample[] samples, out int threads, out int handles)
    {
        int status;
        while ((status = NativeMethods.NtQuerySystemInformation(NativeMethods.SystemProcessInformation, _buffer, _bufferSize, out int needed)) == NativeMethods.StatusInfoLengthMismatch)
        {
            NativeMemory.AlignedFree(_buffer);
            _buffer = null;   // never left pointing at freed memory if the allocation below throws
            _bufferSize = Math.Max(needed, _bufferSize) * 2;
            _buffer = (byte*)NativeMemory.AlignedAlloc((nuint)_bufferSize, 64);
        }
        if (status != 0) throw new InvalidOperationException($"NtQuerySystemInformation failed (0x{status:X8}).");

        int count = 0;
        threads = handles = 0;
        for (byte* p = _buffer; ; )
        {
            var info = (NativeMethods.SystemProcessInformation64*)p;
            int id = (int)info->UniqueProcessId;
            threads += info->NumberOfThreads;
            handles += info->HandleCount;
            if (id != 0)
            {
                if (count == samples.Length) Array.Resize(ref samples, samples.Length * 2);
                samples[count++] = new ProcessSample(id, (int)info->InheritedFromUniqueProcessId,
                    _names.Get((char*)info->ImageNameBuffer, info->ImageNameLength / 2), info->CreateTime,
                    info->UserTime + info->KernelTime, (long)info->WorkingSetSize, info->WorkingSetPrivateSize,
                    (long)info->PrivatePageCount, info->NumberOfThreads, info->HandleCount, info->BasePriority, info->SessionId,
                    info->ReadTransferCount + info->WriteTransferCount + info->OtherTransferCount);
            }
            if (info->NextEntryOffset == 0) break;
            p += info->NextEntryOffset;
        }
        return count;
    }

    private static int ReadCores(CpuTimes[] cores)
    {
        int count = Math.Min(cores.Length, MaxStackProcessors);
        int size = count * sizeof(NativeMethods.ProcessorPerformance);
        var raw = stackalloc NativeMethods.ProcessorPerformance[count];
        if (NativeMethods.NtQuerySystemInformation(NativeMethods.SystemProcessorPerformanceInformation, raw, size, out int returned) != 0) return 0;
        count = Math.Min(count, returned / sizeof(NativeMethods.ProcessorPerformance));
        for (int i = 0; i < count; i++) cores[i] = new CpuTimes(raw[i].IdleTime, raw[i].KernelTime + raw[i].UserTime - raw[i].IdleTime);
        return count;
    }

    public static string? ImagePath(int processId)
    {
        IntPtr handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            const int Capacity = 1024;
            char* buffer = stackalloc char[Capacity];
            int size = Capacity;
            if (NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size)) return new string(buffer, 0, size);
            if (Marshal.GetLastWin32Error() != NativeMethods.ErrorInsufficientBuffer) return null;
            // A long path (the application is long-path aware): up to the extended-length limit.
            var large = new char[32768];
            size = large.Length;
            fixed (char* p = large)
                return NativeMethods.QueryFullProcessImageName(handle, 0, p, ref size) ? new string(p, 0, size) : null;
        }
        finally { NativeMethods.CloseHandle(handle); }
    }

    /// <summary>
    /// Terminates the process with this ID only if it is still the process created at <paramref name="createTime"/>:
    /// a process ID is reused once its process exits, and the user confirmed ending the original one.
    /// </summary>
    public static void Terminate(int processId, long createTime)
    {
        IntPtr handle = NativeMethods.OpenProcess(NativeMethods.ProcessTerminate | NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!NativeMethods.GetProcessTimes(handle, out long created, out _, out _, out _)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if (created != createTime) throw new InvalidOperationException("プロセスは既に終了しています (同じ PID が別のプロセスに再利用されました)。");
            if (!NativeMethods.TerminateProcess(handle, 1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { NativeMethods.CloseHandle(handle); }
    }

    public void Dispose()
    {
        if (_buffer == null) return;
        NativeMemory.AlignedFree(_buffer);
        _buffer = null;
        GC.SuppressFinalize(this);
    }

    ~SystemSampler() { if (_buffer != null) NativeMemory.AlignedFree(_buffer); }

    /// <summary>Open-addressing intern table for image names, compared in place against the kernel's UTF-16 buffer.</summary>
    private sealed class NameTable
    {
        private string?[] _slots = new string?[1024];
        private int _count;

        public string Get(char* chars, int length)
        {
            if (length == 0 || chars == null) return "System";
            var span = new ReadOnlySpan<char>(chars, length);
            int mask = _slots.Length - 1, i = string.GetHashCode(span) & mask;
            for (; _slots[i] is { } name; i = (i + 1) & mask)
                if (span.SequenceEqual(name)) return name;
            var created = span.ToString();
            _slots[i] = created;
            if (++_count * 2 > _slots.Length) Grow();
            return created;
        }

        private void Grow()
        {
            var old = _slots;
            _slots = new string?[old.Length * 2];
            int mask = _slots.Length - 1;
            foreach (var name in old)
            {
                if (name == null) continue;
                int i = string.GetHashCode(name.AsSpan()) & mask;
                while (_slots[i] != null) i = (i + 1) & mask;
                _slots[i] = name;
            }
        }
    }
}

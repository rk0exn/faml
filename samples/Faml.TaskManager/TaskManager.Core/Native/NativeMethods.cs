using System;
using System.Runtime.InteropServices;

namespace TaskManager.Core.Native;

internal static unsafe class NativeMethods
{
    public const int SystemProcessorPerformanceInformation = 8;
    public const int SystemProcessInformation = 5;
    public const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    public const int ProcessQueryLimitedInformation = 0x1000;
    public const int ProcessTerminate = 0x0001;

    [DllImport("ntdll.dll")]
    public static extern int NtQuerySystemInformation(int informationClass, void* information, int length, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", EntryPoint = "K32GetPerformanceInfo", SetLastError = true)]
    public static extern bool GetPerformanceInfo(out PerformanceInformation information, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(int access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool QueryFullProcessImageName(IntPtr process, int flags, char* name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessTimes(IntPtr process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    // Processors of every group, whatever the process's affinity or job limits (Environment.ProcessorCount follows those).
    public const ushort AllProcessorGroups = 0xFFFF;
    [DllImport("kernel32.dll")]
    public static extern int GetActiveProcessorCount(ushort groupNumber);

    public const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx
    {
        public int Length;
        public int MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PerformanceInformation
    {
        public int Size;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public int HandleCount;
        public int ProcessCount;
        public int ThreadCount;
    }

    // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION (48 bytes on 64-bit Windows).
    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessorPerformance
    {
        public long IdleTime;
        public long KernelTime;   // includes idle time
        public long UserTime;
        public long DpcTime;
        public long InterruptTime;
        public int InterruptCount;
        private int _padding;
    }

    // SYSTEM_PROCESS_INFORMATION, 64-bit layout (followed by NumberOfThreads SYSTEM_THREAD_INFORMATION entries).
    [StructLayout(LayoutKind.Explicit)]
    public struct SystemProcessInformation64
    {
        [FieldOffset(0)] public int NextEntryOffset;
        [FieldOffset(4)] public int NumberOfThreads;
        [FieldOffset(8)] public long WorkingSetPrivateSize;
        [FieldOffset(32)] public long CreateTime;
        [FieldOffset(40)] public long UserTime;
        [FieldOffset(48)] public long KernelTime;
        [FieldOffset(56)] public ushort ImageNameLength;      // bytes
        [FieldOffset(64)] public IntPtr ImageNameBuffer;
        [FieldOffset(72)] public int BasePriority;
        [FieldOffset(80)] public IntPtr UniqueProcessId;
        [FieldOffset(88)] public IntPtr InheritedFromUniqueProcessId;
        [FieldOffset(96)] public int HandleCount;
        [FieldOffset(100)] public int SessionId;
        [FieldOffset(144)] public nuint WorkingSetSize;
        [FieldOffset(200)] public nuint PrivatePageCount;
        [FieldOffset(232)] public long ReadTransferCount;
        [FieldOffset(240)] public long WriteTransferCount;
        [FieldOffset(248)] public long OtherTransferCount;
    }
}

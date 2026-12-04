#if NETFRAMEWORK
// .NET Framework 4.8.1 build: the .NET APIs the task manager uses, supplied with C# 14 extension members so the shared
// code compiles unchanged on both frameworks (System.Memory and Microsoft.Bcl.Memory supply Span, Index and Range).
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace System.Runtime.CompilerServices
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    internal static class IsExternalInit { }
}

namespace System.Runtime.InteropServices
{
    /// <summary>NativeMemory.AlignedAlloc/AlignedFree over the process heap (the original pointer precedes the block).</summary>
    internal static unsafe class NativeMemory
    {
        public static void* AlignedAlloc(nuint byteCount, nuint alignment)
        {
            nint raw = Marshal.AllocHGlobal((nint)(byteCount + alignment + (nuint)sizeof(nint)));
            nuint aligned = ((nuint)raw + (nuint)sizeof(nint) + alignment - 1) & ~(alignment - 1);
            ((nint*)aligned)[-1] = raw;
            return (void*)aligned;
        }

        public static void AlignedFree(void* ptr)
        {
            if (ptr != null) Marshal.FreeHGlobal(((nint*)ptr)[-1]);
        }
    }
}

namespace TaskManager.Core
{
    internal static class NetFrameworkExtensions
    {
        extension(Math)
        {
            public static double Clamp(double value, double min, double max) => value < min ? min : value > max ? max : value;
            public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        }

        extension(Stopwatch)
        {
            public static TimeSpan GetElapsedTime(long startingTimestamp) =>
                TimeSpan.FromTicks((long)((Stopwatch.GetTimestamp() - startingTimestamp) * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency)));
        }

        extension(Environment)
        {
            public static int ProcessId { get { using var p = Process.GetCurrentProcess(); return p.Id; } }
        }

        extension(GC)
        {
            // Allocations since StartupProbe enabled AppDomain resource monitoring (.NET Framework has no process-wide counter).
            public static long GetTotalAllocatedBytes() => AppDomain.MonitoringIsEnabled ? AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize : 0;
        }

        extension(ObjectDisposedException)
        {
            public static void ThrowIf(bool condition, object instance)
            {
                if (condition) throw new ObjectDisposedException(instance.GetType().FullName);
            }
        }

        extension(string)
        {
            public static int GetHashCode(ReadOnlySpan<char> value)
            {
                // FNV-1a: deterministic, adequate for the intern table.
                uint hash = 2166136261;
                foreach (char c in value) hash = (hash ^ c) * 16777619;
                return (int)hash;
            }
        }

        extension(string text)
        {
            public bool Contains(string value, StringComparison comparison) => text.IndexOf(value, comparison) >= 0;
        }

        extension(long value)
        {
            public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
                Copy(value.ToString(format.IsEmpty ? null : format.ToString(), provider ?? CultureInfo.CurrentCulture), destination, out charsWritten);
        }

        extension(int value)
        {
            public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null) =>
                Copy(value.ToString(format.IsEmpty ? null : format.ToString(), provider ?? CultureInfo.CurrentCulture), destination, out charsWritten);
        }

        extension(Environment)
        {
            public static long TickCount64 => (long)GetTickCount64();
        }

        public static void Deconstruct<TKey, TValue>(this System.Collections.Generic.KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
        {
            key = pair.Key;
            value = pair.Value;
        }

        // ProcessStartInfo.ArgumentList: each Add appends one argument to Arguments, quoted as CommandLineToArgvW reads it.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ProcessStartInfo, ArgumentCollection> Arguments = new();

        extension(ProcessStartInfo start)
        {
            public System.Collections.ObjectModel.Collection<string> ArgumentList => Arguments.GetValue(start, s => new ArgumentCollection(s));
        }

        private sealed class ArgumentCollection(ProcessStartInfo start) : System.Collections.ObjectModel.Collection<string>
        {
            // Every change rewrites Arguments, as the real ArgumentList is the command line's only source.
            protected override void InsertItem(int index, string item) { base.InsertItem(index, item); Update(); }
            protected override void SetItem(int index, string item) { base.SetItem(index, item); Update(); }
            protected override void RemoveItem(int index) { base.RemoveItem(index); Update(); }
            protected override void ClearItems() { base.ClearItems(); Update(); }
            private void Update() => start.Arguments = string.Join(" ", this.Select(Quote));

            private static string Quote(string argument)
            {
                if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0) return argument;
                var b = new System.Text.StringBuilder("\"");
                int slashes = 0;
                foreach (char c in argument)
                {
                    if (c == '\\') { slashes++; continue; }
                    b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                    slashes = 0;
                }
                return b.Append('\\', slashes * 2).Append('"').ToString();
            }
        }

        extension(Process process)
        {
            public async System.Threading.Tasks.Task WaitForExitAsync(System.Threading.CancellationToken cancellation = default)
            {
                var done = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler exited = (_, _) => done.TrySetResult(true);
                process.EnableRaisingEvents = true;
                process.Exited += exited;
                try
                {
                    if (process.HasExited) done.TrySetResult(true);
                    using (cancellation.Register(() => done.TrySetCanceled(cancellation))) await done.Task.ConfigureAwait(false);
                }
                finally { process.Exited -= exited; }
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private static bool Copy(string text, Span<char> destination, out int charsWritten)
        {
            charsWritten = 0;
            if (text.Length > destination.Length) return false;
            text.AsSpan().CopyTo(destination);
            charsWritten = text.Length;
            return true;
        }
    }
}
#endif

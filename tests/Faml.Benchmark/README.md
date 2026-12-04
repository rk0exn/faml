# Small construction benchmark

Run on Windows with the .NET 10 or .NET 11 SDK installed (the benchmark targets the newest .NET the SDK builds):

```powershell
dotnet run --project tests/Faml.Benchmark/Faml.Benchmark.csproj -c Release -- 1000
```

Each implementation runs in its own fresh process on an STA thread. The first
measurement times one window constructor, including WPF and implementation
initialization inside that constructor, but excludes process startup. After 100
warm-up instances and a collection, the benchmark times 1,000 constructors.
It retains those windows until timing ends and then closes them. No window is
shown. Allocation measurements count managed allocations on the current thread
only. Each first tree is checked for the same title, size, and children.

This is a small, uncontrolled local microbenchmark of one simple tree. Startup
and warm measurements are different workloads, and results vary with hardware,
JIT, runtime, operating system, and other activity. They do not establish a
general XAML versus FAML performance guarantee. XAML is the normal WPF compiled
XAML/BAML path; FAML generates C# at build time.

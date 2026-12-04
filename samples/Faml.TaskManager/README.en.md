# FAML Task Manager: startup time, FAML vs XAML (FAML v1.3.0)

English | [日本語](README.md)

A task manager for WPF built with MVVM. The UI is written once in FAML; the same app is built two ways (FAML and XAML), each for .NET and .NET Framework 4.8.1, so the startup time of FAML and XAML can be compared directly on both runtimes.

| Project | Contents |
| --- | --- |
| `TaskManager.Core` | ViewModels (MVVM), system sampling, the graph control `SparklineGraph`, the title-bar grid `GridNx`, the theme and icon services, and the startup measurement. |
| `TaskManager.Faml` | FAML build. `App.faml` and `MainWindow.faml` are turned into C# at build time (no BAML). |
| `TaskManager.Xaml` | XAML build. A normal WPF project (BAML parsed at run time). Its `.xaml` files are generated from the FAML views by `Sync-XamlTwin.ps1` (with the Visual Studio extension's own XAML-compatible conversion, `FamlXamlSyntax.cs`), so do not edit them by hand. |
| `Shared` | Code-behind shared by both builds (`App.cs`, `MainWindow.cs`). |
| `TaskManager.StartupBench` | Command-line comparison tool (startup comparison and the core micro-benchmark). |
| `TaskManager.Core\Compat` | .NET Framework 4.8.1 build only: the newer .NET APIs the shared code uses, supplied as C# 14 extension members (`extension(Math) { Clamp }`, `extension(Stopwatch) { GetElapsedTime }` and so on), so the code is identical on both runtimes. |

The two builds share the same ViewModels, code-behind and markup. They differ only in how the UI tree is built, so the measured difference comes from FAML alone.

## Features

- **Processes:** all processes in one `NtQuerySystemInformation` call, the same method Windows Task Manager uses. Protected processes are included and no process handle is opened. Shows CPU and memory (private working set) as a heat map, plus I/O, threads, handles, priority and session. Supports incremental search (name or PID), sorting that follows changing values (live shaping), a details pane, ending a task (with confirmation), opening the file location and copying details.
- **Performance:** CPU (overall and 60-sample history per logical processor), memory (in use, available, committed, cached, paged and non-paged pool) and total I/O. The graphs are drawn by `SparklineGraph` in `OnRender`, with no visual tree per sample.
- **Startup time (FAML vs XAML):** the startup breakdown of the running process, and a comparison that launches the FAML and XAML builds alternately (Release builds, ReadyToRun publishes or the .NET Framework 4.8.1 builds; results can be copied as Markdown).
- **Title bar:** a custom title bar built on `GridNx` with `WindowChrome`. Drag, double-click to maximize, and the Windows 11 Snap Layouts flyout on the maximize button.
- **Themes:** light and dark. The Windows app mode is followed at startup, and the toolbar switches theme at run time. Every color goes through `DynamicResource`, so templates follow the switch too. `--theme light|dark` picks one at startup.
- **Icons:** WinUI 3 glyphs. Segoe Fluent Icons is used if installed, otherwise Segoe MDL2 Assets. If neither is installed, decorative icons are hidden, caption buttons fall back to text, and the app keeps running. Detection reads the font registration in the registry, so the cost is negligible.
- **Custom controls:** ComboBox (its own template in both themes), Button, TabItem, DataGrid, a slim ScrollBar, and the context menu: ContextMenu, MenuItem and Separator have their own templates (a rounded, shadowed surface; each item a Grid with an icon column, the header and the key gesture), so the system menu's white icon gutter no longer shows in the dark theme.
- **Keys:** F5 refresh, Pause to pause or resume, Del to end a task.
- **Dialogs:** no `MessageBox`. Confirmations and errors use `MessageDialog` (written in FAML, `TaskManager.Faml\MessageDialog.faml`; the XAML build gets the generated twin): the same title bar, palette and buttons as the main window in both themes, a warning or error glyph, a heading and details, a red primary button for destructive actions, Enter / Esc, and the system sound. `TaskManager.Core` stays free of windows: the app passes the dialog to `DesktopService` as a delegate.
- **Application manifest (`Shared\App.manifest`, both builds and both runtimes):** Common Controls v6, per-monitor DPI awareness v2 (`PerMonitorV2`, verified at run time with `GetDpiAwarenessContextForProcess`), and `longPathAware`.

## Running

```powershell
dotnet run --project samples/Faml.TaskManager/TaskManager.Faml -c Release
dotnet run --project samples/Faml.TaskManager/TaskManager.Xaml -c Release
```

## Measuring startup

```powershell
pwsh samples/Faml.TaskManager/Measure-Startup.ps1 -ReadyToRun -Net481 -Runs 20 -Core 1000
```

What the script does:
- Checks that the XAML views match the FAML views.
- Builds both builds in Release (and with `-ReadyToRun`, also publishes them with ReadyToRun; `-Net481` also measures the .NET Framework 4.8.1 builds).
- Launches them alternately (FAML→XAML, then XAML→FAML, and so on), discarding the first two rounds as warm-up.
- Collects the values each process reports when it renders its first frame (`--startup-probe`).

The "Startup time" tab inside the app uses the same comparison.

| Metric | What is measured |
| --- | --- |
| Time to first frame | Process start → `ContentRendered`, the time the user waits. |
| `MainWindow.InitializeComponent` | Building the window's UI tree (FAML: generated C#; XAML: BAML parsing). |
| App initialization | `App()` → `OnStartup` (app resources, styles, templates). |
| Show → first frame | ViewModel hookup, template application, layout and rendering. |
| Runtime startup | Process start → `App()`. The .NET host only, so it should be the same for both; serves as the baseline. |

## Results (2026-12-03, FAML v1.3.0)

Conditions:
- .NET 11.0.0 and .NET Framework 4.8.1, Windows 11 (10.0.26300), AMD Ryzen 7 7735HS (16 logical processors).
- 20 launches per build, in alternating order, after discarding 2 warm-up rounds.
- Medians in milliseconds (raw reports: `results/v1.3-final/`).
- `COMPLUS_ReadyToRun=0` was set in this machine's user environment. That setting disables the precompiled framework code and makes WPF startup about 3.5 times slower, so the benchmark removes it in the child processes and measures under standard conditions.

| Runtime / build | FAML: first frame | XAML: first frame | Difference | FAML: UI complete | XAML: UI complete |
| --- | ---: | ---: | ---: | ---: | ---: |
| .NET 11, Release build (JIT) | **758.6** | 885.2 | **−126.7 (−14.3%)** | **826.1** | 916.0 |
| .NET 11, ReadyToRun publish | **740.0** | 856.5 | **−116.6 (−13.6%)** | **803.5** | 886.0 |
| .NET Framework 4.8.1 | **516.7** | 524.4 | −7.7 (−1.5%) | 567.9 | 558.4 |

Breakdown (.NET 11 JIT / .NET Framework 4.8.1):

| Phase | FAML | XAML | Difference |
| --- | ---: | ---: | ---: |
| App initialization | 23.2 / 21.1 | 59.9 / 23.6 | **−61% / −11%** |
| `MainWindow.InitializeComponent` | 231.4 / 119.1 | 272.1 / 139.8 | **−15% / −15%** |
| Show → first frame | 303.1 / 230.1 | 333.0 / 247.8 | **−9% / −7%** |
| Runtime startup (baseline) | 187.2 / 103.4 | 183.5 / 94.1 | +4 / +9 ms |

How the gap was widened (each step measured with 10–12 alternating launches before it was kept):

| FAML build | .NET 11: first frame | .NET 11: App init | .NET Framework: first frame | .NET Framework: App init |
| --- | ---: | ---: | ---: | ---: |
| v1.3 preview: `faml:Async` builds everything, the UI thread waits | 830 | 77 | 576 | 104 |
| Lazy resources only (no background thread) | 868 | 29 | 558 | 17 |
| **Lazy resources + non-blocking background prebuild (final `faml:Async`)** | **784** | **23** | **523** | **18** |
| XAML (reference) | 916 | 62 | 540 | 24 |

Measures tried and rejected (slower):
- Running the class constructors of every type the markup uses on a background thread (the compiler knows the list): no gain on .NET 11; on .NET Framework, runtime startup +22 ms and window construction +17 ms from contention.
- Pre-JIT of the application class and its resource builders: .NET Framework first frame +95 ms (the background JIT competes with the UI thread compiling the same methods).
- On .NET Framework, `FAML_WARMUP=0` (+30 ms first frame, +106 ms UI complete) and `FAML_ASYNC=0` (+38 ms) confirm that both techniques pay off there too.

Observations:
- **FAML now wins every phase it controls.** App initialization beats XAML because resources are created on first lookup by compiled methods (XAML defers them too, but parses BAML when they are used), and the ones the UI needs first are usually prebuilt, frozen, by the time it asks.
- **On .NET Framework the lead is small.** Window construction and rendering are 15% and 7% faster, but .NET Framework has no tiered compilation, so every generated method is compiled fully optimized; that JIT cost offsets most of the gain. The UI-complete time is 9.5 ms behind.
- Runtime startup (the baseline) differs by 4–9 ms: the FAML build is a larger assembly and starts its background threads in `Main`.
- Most of the remaining ~0.75 s (.NET 11) is fixed WPF initialization (runtime, theme, fonts, first-time type initialization) that neither FAML nor XAML controls.

### Core speedup (sampling cycle, `--core 1000`)

| | Kernel snapshot | ViewModel update | Allocation per cycle | Gen0 GCs (1,000 cycles) |
| --- | ---: | ---: | ---: | ---: |
| Before (managed arrays, LINQ/Dictionary, string per tick) | 3.9 ms | 183–246 µs | 129 KB | 15 |
| After (`NativeMemory`, `stackalloc`, `unsafe`, reuse, cached strings) | 4.0 ms | 65–80 µs | 1.2–1.4 KB | 0 |

The kernel snapshot is time spent inside `NtQuerySystemInformation` itself. It is the floor for any implementation, including Windows Task Manager.


## Asynchronous and lazy tree construction (FAML v1.3.0)

| Technique | Where it is used here | Disable with |
| --- | --- | --- |
| Lazy resources: each resource is compiled into its own method and created on first lookup | Every resource dictionary (automatic) | — |
| `faml:Async`: a background thread prebuilds the App resources (frozen / sealed) and hands each one over; the UI thread never waits | `App.faml` `<ResourceDictionary faml:Async="True">` | `FAML_ASYNC=0` |
| `faml:Defer`: build hidden subtrees after the first frame | The contents of the "Performance" and "Startup time" tabs | `FAML_DEFER=0` |
| Parallel pre-JIT of the generated code | Automatic (generated `Main`) | `FAML_WARMUP=0` |

The XAML build uses the same markup but ignores `faml:` (`mc:Ignorable`). To isolate the effect of each technique, pass `--faml-env FAML_ASYNC=0` (and so on) to `TaskManager.StartupBench`.

## What FAML changes

- **No runtime markup parsing.** XAML reads BAML at run time and builds objects through the reflection-based `System.Xaml` object writer. FAML compiles the same markup into ordinary C# WPF API calls (`new`, property assignments, `SetBinding`, `FrameworkElementFactory`) at build time.
- **Markup becomes compiled code.** The UI construction code can be precompiled with ReadyToRun along with the app, whereas XAML always pays for parsing at run time.
- **Errors at build time.** The compiler resolves every type and member from the reference assemblies, so unknown properties, types and invalid values are FAML build errors.
- **Static knowledge of the whole UI.** Because the compiler knows every resource, type and literal at build time, it can compile resources into lazily run methods and prebuild them in parallel — things a runtime parser can only do after reading the markup.
- **Syntax.** FAML forms such as `@!Binding(Path, Mode:TwoWay)!` and `@xmlns`, with XAML-compatible syntax also accepted.

## FAML compiler changes made for this sample

These are general improvements; they are not specific to this sample.

- **Reflection-based compilation (v1.3.0):** types, properties, events, content properties, collections and literal conversions are resolved from the reference assemblies (MetadataLoadContext in the command-line compiler, Roslyn in the source generator), and the generated C# uses no reflection and no `TypeDescriptor`. This replaced the per-type tables of the earlier versions.
- **Collections in templates:** `Grid.ColumnDefinitions` and the like inside a `ControlTemplate` (used by this sample's `MenuItem` template) are applied to each template instance by a generated initializer.
- **Lazy resources** and the non-blocking `faml:Async` described above.
- Binding options `UpdateSourceTrigger`, `IsAsync` and `RelativeSource` (`TemplatedParent` / `Self`, also in the form `RelativeSource={RelativeSource ...}`).
- Fix for `dotnet publish` of the source tree: the generator and compiler references are marked `Private="false"`, and the RID is no longer passed to them.

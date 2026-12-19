# FAML

English | [日本語](README.md)

FAML is a WPF-only prototype that generates UI trees from an XML-based markup at build time. Within its supported scope, it translates `.faml` into C# or F#, performs no FAML/XAML parsing at run time, and creates objects through the WPF API. The framework's own run-time processing, such as WPF Binding, remains.

**FAML is not a complete implementation of WPF XAML.** Unsupported syntax and projects produce errors. Before using it to migrate an existing app, build and test that app.

## v1.6.0 (latest stable release: [v1.6.0](https://github.com/rk0exn/faml/releases/tag/v1.6.0))

The final release of v1.6.0, with the features of v1.6.0-beta.1 and a security update of its dependencies. The `main` branch has the stable releases only; prereleases are developed on the `dev` branch and published as prereleases on GitHub Releases.

- **Security update (v1.6.0):** the .NET libraries the tools use (`System.Text.Json`, `System.Reflection.MetadataLoadContext` and others) are updated from 10.0.15 to 10.0.16, which fixes .NET denial-of-service vulnerabilities announced after v1.6.0-beta.1 ([CVE-2026-128145](https://github.com/advisories/GHSA-jhxf-6qff-p2jg), [CVE-2026-136570](https://github.com/advisories/GHSA-mr7c-36pq-2g89), both of high severity). They affected the `System.Text.Json` bundled with the .NET Framework 4.8 tools (`x2fmigrate.exe`, `x2cc.exe`). The .NET 10 / 11 tools use the libraries of the installed .NET runtime: updating to .NET 10.0.16 / 11.0.1 or later is recommended.
- **Full F# support (v1.6.0-beta.1):** the `.faml` files of an F# project are compiled to F# with every FAML feature of C# (resources, styles, triggers, templates, Binding, events, `x:Name`, attached properties, text and inline content, `faml:Defer`, `faml:Async`, the project's own types). `FamlBackend=wpf-fsharp` is the default of F# projects. The F# code-behind derives from the generated base class (`MainWindowBase`) and implements the markup's event handlers with `override` ([details](#f-support)). The F# builder prototype (`MainWindowFaml.initialize`) is gone.
- **X2CC (XAML to C# Converter) (v1.6.0-beta.1):** a new tool that converts WPF XAML to C# partial classes that build the same object tree with WPF API calls. The output depends on WPF only (no FAML library); files or whole projects can be converted ([details](#x2cc-xaml-to-c-converter)). `.faml` and the FAML compiler keep growing, but FAML is expected to move to the direct conversion of XAML to C# (X2CC) in the future.
- **Generated-file locations (v1.6.0-beta.1):** generated files (`obj/.../faml/<backend>/`) are separated by the folder in the project (the `Link` of a linked file): `.faml` files of the same name in different folders never share an output.

## v1.5.0

- **Final release and MIT License (v1.5.0):** the final release of v1.5.0, with the features of v1.5.0-rc.2.1. FAML is published under the MIT License; the deliverables carry `LICENSE` and the notices of the bundled third-party components (`THIRD-PARTY-NOTICES.md`) ([License](#license)).
- **Author (v1.5.0-rc.2.1):** the NuGet package authors, the assemblies' company and copyright, and the VSIX publisher are now `rk0exn`. The features are those of v1.5.0-rc.2.
- **Security fixes (v1.5.0-rc.2):** two flaws in the QuickLook plugin's preview safety checks let a crafted `.faml` file make outside connections just by being previewed. Color values `ContextColor <URI> …` (which load a color profile; with a UNC path Windows sends the user's credentials) and markup extensions written with non-ASCII prefixes (`{é:Static …}` and other extensions that are not allowed) are now removed. Update the QuickLook plugin if you use it ([details](src/QuickLook.Plugin.FAMLViewer/README.en.md#preview-safety)).
- **Release candidate (v1.5.0-rc.1):** the features are those of v1.5.0-beta.3. Verification uses only inputs from this repository, and GitHub Actions runs all 14 checks of `tests/run-all.ps1` ([verification](#verification)).
- **Japanese and English (v1.5.0-beta.3):** the messages of the compiler, the source generator, x2fmigrate, the build, the Visual Studio extension and the QuickLook plugin are available in Japanese and English. Japanese is the default; English is used when the UI language is English ([details](#display-language)). The READMEs are also available in both languages.
- **Icon (v1.5.0-beta.3):** the VSIX and the NuGet package have a new, simple icon.
- **Fix (v1.5.0-beta.3):** the .NET Framework 4.8 standalone compiler (`Faml.Compiler.exe` without `--references`) failed with "Metadata image doesn't represent an assembly". DLLs in the framework directory that are not assemblies are now skipped.
- **Existing WPF apps become FAML as they are:** just reference `WPFExtension.FAMLFramework`, and x2fmigrate converts the XAML of a regular WPF project to FAML at build time and compiles it. The `.xaml` files, the code-behind and editing in Visual Studio stay exactly as in regular WPF. In the XAML build of TaskManager, adding the reference alone made startup on .NET 11 (to the first frame) 13% faster, matching the build rewritten by hand in FAML ([details](#existing-wpf-apps-automatic-xaml-upgrade), [measurements](docs/RESULTS.md)).
- **No more editions:** the N10 / N11 / NGlobal distinction is gone. One package (`WPFExtension.FAMLFramework`) and one extension support WPF on .NET 10 / .NET 11 and .NET Framework 4.8 / 4.8.1 ([details](#faml-tool-runtimes-and-deliverables)).
- **.NET Framework tools included:** the package contains .NET Framework 4.8 builds of the compiler and x2fmigrate. FAML compilation and the automatic XAML upgrade work even without a .NET 10 / 11 SDK (for example, when an old-style .NET Framework project is built with Visual Studio's MSBuild). The tools are chosen with `FamlToolDotNetVersion` (`10` / `11` / `Framework` / `Auto`).
- **Compiler:** supports element text content (`<TextBlock>こんにちは</TextBlock>`, `<Button>OK</Button>`, mixed with inline elements), `x:ClassModifier` and `x:FieldModifier`.

## Existing WPF apps (automatic XAML upgrade)

When `WPFExtension.FAMLFramework` is added (including as a transitive reference) to a regular WPF project (C#, SDK-style or old-style with `PackageReference`; .NET 10 / 11, .NET Framework 4.8 / 4.8.1), every build works as follows.

1. x2fmigrate converts the project's XAML (`Page`, `ApplicationDefinition`) to FAML in `obj\…\faml\xaml\`, and the FAML compiler compiles it in the same process. Only changed files are processed; if nothing changed, nothing runs.
2. The converted files are removed from WPF's markup compilation (BAML), and the generated C# is compiled instead. XAML is no longer parsed at run time.
3. Files that cannot be converted safely are compiled as regular XAML.

```xml
<ItemGroup>
  <PackageReference Include="WPFExtension.FAMLFramework" Version="1.6.0" />
</ItemGroup>
```

- **Editing is the same as regular WPF:** the project's `.xaml` files and code-behind (`InitializeComponent`, `x:Name` fields, event handlers) are used as they are. Visual Studio's XAML editor, designer and IntelliSense use the design-time build, so the conversion does not affect them.
- **Files kept as XAML:** the following files stay BAML. The decisions are recorded in `obj\…\faml\xaml\report.txt`, and files kept for syntax reasons are also shown in the build output.
  - Files without `x:Class`, and files whose root is a `ResourceDictionary` (they are loaded from a URI through `Source` or `LoadComponent`).
  - Files whose name appears in other XAML or in a C# string literal (they may be loaded from a URI through `Frame.Source`, `NavigationService` or `LoadComponent`).
  - Files containing syntax FAML does not support (such as `x:Uid`). If `App.xaml` stays XAML, the window of its `StartupUri` also stays XAML.
- **`StartupUri`:** in a converted `App.xaml`, `StartupUri` becomes code that creates the target class directly (`faml:Startup`).
- **Disabling:** for the whole project, `<FamlUpgradeXaml>false</FamlUpgradeXaml>`; per file, `<Page Update="Views\Legacy.xaml" FamlUpgrade="false" />`.
- **Limitations:** XAML Hot Reload does not apply to converted files (if you need it, disable the upgrade for the `Debug` configuration only). Files loaded from URIs built at run time (for example, by string concatenation) cannot be detected; mark them with `FamlUpgrade="false"`. F# projects are not covered.

To keep `.faml` sources and develop in FAML syntax, migrate with [x2fmigrate](#x2fmigrate), described below.

## Support status

WinUI 3, UWP and Avalonia have their own ahead-of-time compilation (XAML compilers and the like), so they are out of scope; FAML focuses on WPF.

| Backend | Current scope |
| --- | --- |
| WPF / C# | Any WPF or third-party type resolved from the metadata of the reference assemblies (controls, names, events, Binding, resources, styles, triggers, animations, templates and so on). Supports .NET 10 (`net10.0-windows`), .NET 11 (`net11.0-windows`), .NET Framework 4.8 (`net48`) and 4.8.1 (`net481`). Not fully compatible with arbitrary XAML. |
| WPF / F# | The scope of C# (since v1.6.0): the C# backend's code translated to F#, with the F# code-behind derived from the generated base class ([F# support](#f-support)). Automatic migration of existing F# XAML code-behind is not supported. |

### Reflection-based type resolution (v1.3.0)

The compiler has no per-type tables. It inspects the project's reference assemblies with reflection and generates reflection-free C# from them. The command-line compiler reads metadata only with `System.Reflection.MetadataLoadContext` (it runs no code and reads both .NET and .NET Framework reference assemblies); the source generator gets the same information from the Roslyn compilation (and can also resolve the project's own types). Builds take longer, but everything below follows WPF's rules.

- **Types:** XML namespaces through `[XmlnsDefinition]` (the WPF namespaces, library URIs such as `http://schemas.modernwpf.com/2019`) and `clr-namespace:`.
- **Members:** CLR properties, dependency properties, attached properties (`SetX`/`GetX`) and events (including routed and attached events). Names that do not exist are build errors.
- **Child elements:** follow `[ContentProperty]`: added if it is a collection, assigned otherwise (`IAddChild` is also used). Collections in property elements (`IList`, `IDictionary`) are also determined from the type.
- **Literals:** converted by the property type and `[TypeConverter]` (the property's takes precedence). Lengths (`Auto`, `px`/`in`/`cm`/`pt`), `Thickness`, `GridLength`, colors, brushes, fonts, enums (including flag combinations), numbers, `TimeSpan`, `Duration`, commands and more are turned into constants and constructors at build time; other converters are called directly as `new XConverter().ConvertFromInvariantString(...)`. The generated code uses neither `TypeDescriptor` nor reflection.
- **Markup extensions:** `{x:Static}`, `{x:Type}`, `{x:Null}`, `{StaticResource}`, `{DynamicResource}`, `{TemplateBinding}` and `{Binding}`. Resource keys can also be `{x:Type}`, `{x:Static}` or `ResourceKey=` (`BasedOn="{StaticResource {x:Type Button}}"`). As in XAML, `{StaticResource}` searches the enclosing elements, styles, templates and dictionaries, then the application, then the theme. `Binding` accepts every option (`StringFormat`, `Converter`, `ConverterParameter`, `Source`, `FallbackValue`, `TargetNullValue`, `Delay`, `RelativeSource` such as `FindAncestor`, and so on), with nested markup extensions, `'...'` quoting and `{}` escaping. Text content (`<sys:Double x:Key="Size">14</sys:Double>`) is also supported, and whitespace is normalized as in XAML (except with `xml:space="preserve"`).
- **Relative paths:** relative paths of images, fonts (`./Fonts/#Name`), `ResourceDictionary.Source` and so on are resolved, as in XAML, against the markup's own URI (`pack://application:,,,/<assembly>;component/<folder>/`).
- **Names:** the `Name` attribute is treated as `x:Name` only on types with `[RuntimeNameProperty]` (such as `FrameworkElement`). Even if an `x:Name` matches a base-class member, assignments to the root element target the base-class member. Namespaces listed in `mc:Ignorable` (such as `PresentationOptions:Freeze`), `xml:lang` (`Language`) and `xml:space` are also handled as in XAML.
- **Templates:** what `FrameworkElementFactory` cannot handle (collections such as `Grid.ColumnDefinitions`, `Resources`, CLR properties and events) is generated as a per-element initializer and applied to each instance the template creates.

The build passes the list of reference assemblies (`--references`) to the command-line compiler. When run directly, it uses the installed WPF runtime. For literals of types in the same project (which the command-line compiler cannot see), the C# compiler fixes the property type as before, and the value is converted at run time by that type's `TypeConverter`. WPF's `StartupUri` supports only simple file names such as `MainWindow.xaml` in the same CLR namespace, and the generated code creates the window directly (`faml:Startup="Namespace.Class"` can name any class). Element text content (`<Button>OK</Button>`, `<TextBlock>こんにちは <Bold>世界</Bold></TextBlock>`) is set to the content property (`Text` for `TextBlock`, `Run` inside inline elements) with the same whitespace rules as XAML.

## WPF example

Requires Windows and the .NET 10 SDK or .NET 11 SDK.

```powershell
dotnet build samples/Faml.Sample/Faml.Sample.csproj
dotnet run --project samples/Faml.Sample/Faml.Sample.csproj
```

```xml
<Window
  @xmlns "http://schemas.microsoft.com/winfx/2006/xaml/presentation"
  @xmlns:x "http://schemas.microsoft.com/winfx/2006/xaml"
  x:Class="ExampleApp.MainWindow" Title="MainWindow" Height="450" Width="800">
  <WindowChrome.WindowChrome>
    <WindowChrome CaptionHeight="32" GlassFrameThickness="0" UseAeroCaptionButtons="True" />
  </WindowChrome.WindowChrome>
  <Grid>
    <TextBlock Text="@!Binding(Title, Mode:OneWay)!" />
    <TextBlock Text="Hello, World! @@ChatGPT!" />
  </Grid>
</Window>
```

Regular `xmlns="..."` and XAML-style `{Binding ...}` within the supported scope are also accepted. `@xmlns:local !(this.namespace)` stands for the CLR namespace of `x:Class`, and `@xmlns:extra !ExtraControl.Wpf` for the CLR namespace `ExtraControl.Wpf`. Add the required assembly references in the consuming project. `@@` stands for `@` in a literal attribute value. A line break written directly inside a literal attribute value is kept as a line break (since v1.3.0, CRLF, LF and CR all become LF). XML and XAML turn it into a space, but FAML displays it as written. Line breaks inside markup extensions (`{...}`) and `@!Binding(...)!` are part of the expression's formatting and are treated as spaces, as before. Conversion to XAML-compatible syntax turns them into `&#10;`. The generated WPF C# is in `obj/<Configuration>/<target framework>/faml/wpf/`.

### Third-party controls

The WPF backend handles controls such as ModernWpf (ModernWpfUI) and WebView2 through generic rules that depend on no particular library.

- Types can be specified with `clr-namespace:`, such as `xmlns:ui="clr-namespace:ModernWpf.Controls;assembly=ModernWpf.Controls"`, or with an XmlnsDefinition URI, such as `http://schemas.modernwpf.com/2019`.
- As in XAML, `BeginInit`/`EndInit` is called on objects that implement `ISupportInitialize` (required by ModernWpf's `ThemeResources`, for example).
- `<Application.Resources><ResourceDictionary>` and `ResourceDictionary.MergedDictionaries` are supported.
- Children of unknown panels and similar elements are added through `IAddChild`.
- Events, properties and literal conversions are determined from metadata as described above. The `Value` of `Setter`/`Trigger`/`Condition` is converted with the type of the dependency property (with `TargetName`, `Property` is resolved on that element's type).

To create the package, run `dotnet pack src/WPFExtension.FAMLFramework/WPFExtension.FAMLFramework.csproj -c Release` and reference `WPFExtension.FAMLFramework` from a WPF project. `.faml` files are detected automatically. To turn this off, set `EnableDefaultFamlItems=false` and list `<Faml Include="..." />`. Writing the same class in both `.xaml` and `.faml` duplicates the generated code. `.xaml` files remaining in the project are subject to the automatic upgrade described above. The generated C# compiles with C# 7.3 and later.

### FAML tool runtimes and deliverables

Since v1.5.0 there are no editions (N10 / N11 / NGlobal, from v1.2.0 to v1.4.0). The package `WPFExtension.FAMLFramework` (`1.6.0`) contains the WPF library (`net10.0-windows`, `net11.0-windows`, `net481`, `net48`) and three sets of FAML tools. It works with WPF on .NET 10 / 11 and .NET Framework 4.8 / 4.8.1.

| `FamlToolDotNetVersion` | Tools (in the package) | Requires | Source generator |
| --- | --- | --- | --- |
| `11` | `tools/net11.0` (compiler, source generator, x2fmigrate) | .NET 11 SDK | Yes |
| `10` | `tools/net10.0` (same) | .NET 10 SDK or later | Yes |
| `Framework` | `tools/net48` (.NET Framework 4.8 executables of the compiler and x2fmigrate) | .NET Framework 4.8 or later (no .NET SDK needed) | No (generated files) |

- **Choosing the tools:** set it in the project file (or `Directory.Build.props`, or with `-p:`). With `Auto` (or when not set), a build with the .NET 11 SDK uses `11`, the .NET 10 SDK uses `10`, and without a .NET SDK (old-style projects, SDKs of .NET 9 or earlier) `Framework` is used. If the SDK for the chosen tools is missing, the build fails with an error that explains why. The three sets of tools generate the same code (`tests/Faml.CompilerChecks` checks this for every `.faml` in the repository).
- **Project template:** "FAML WPF Application" asks for .NET 10 / .NET 11 in a dialog when the project is created (the latest installed SDK is selected by default). The chosen .NET is set as the target framework and as `FamlToolDotNetVersion`.
- **Deliverables:** distributed through GitHub Releases (VSIX, NuGet package, command-line tools, QuickLook plugin).
- **Versions:** derived from `FamlReleaseVersion` (`1.6.0`) and `FamlVersionSuffix` (empty for the final release; `beta.1` and so on for prereleases) in `Directory.Build.props`. The NuGet package is `1.6.0`, the assemblies are `1.6.0.0` and the VSIX is `1.6.0.1000`. VSIX versions are numeric only, so `beta.N` becomes `1.6.0.N`, `rc.N` and `rc.N.M` become `1.6.0.(100+10N+M)` and the final release `1.6.0.1000`, so that later prereleases and the final release can update installed extensions (v1.6.0-beta.1 is `1.6.0.1`, v1.5.0 is `1.5.0.1000`; v1.4.0 is `1.4.0.10` / `.11` / `.100`).
- The standalone command-line tools (`Faml.Compiler`, `x2fmigrate`, [X2CC](src/X2CC/README.en.md)'s `x2cc`) are distributed as a .NET 10 build (runs on a newer major version if .NET 10 is not installed; `RollForward=Major`) and a .NET Framework 4.8 build.
- In the source tree, the compiler, the source generator, x2fmigrate and the WPF library are built for both .NET 10 and .NET 11 (only .NET 10 with the .NET 10 SDK), and the compiler and x2fmigrate are also built for .NET Framework 4.8. Tests and samples target the latest .NET the SDK can build (`FamlToolTargetFramework`). Creating the package requires the .NET 11 SDK.
- Past deliverables: v1.0.0 predates .NET Framework 4.8 support, v1.1.0 is .NET 11 only, v1.2.0 predates asynchronous tree construction, v1.3.0 predates the IntelliSense improvements and the .NET selection, and v1.4.0 predates the automatic XAML upgrade (v1.2.0 to v1.4.0 have deliverables per edition).

### Asynchronous tree construction (v1.3.0)

WPF elements are bound to the UI thread, so a window's tree itself cannot be built on another thread. v1.3.0 defers or parallelizes the C# FAML generates in the following four ways, reducing the work the UI thread does before the first frame.

| Technique | How to use | What it does | Disable with |
| --- | --- | --- | --- |
| Lazy resources | Automatic (every item of a resource dictionary) | Compiles each resource into its own method and creates it on first lookup (`ResourceDictionary.OnGettingValue`). This matches XAML's deferred resources (BAML DeferrableContent), but the resources are built by compiled code instead of parsed BAML. Unused resources cost nothing. Items containing names (`x:Name`) are created immediately. | — |
| Background resource prebuild | `<ResourceDictionary faml:Async="True">` (`Application.Resources`) | The UI thread installs the lazy dictionary immediately and never waits. Before the generated `Main` creates the `Application`, it starts a dedicated thread that builds the same items in document order, freezes Freezables and seals styles and templates, and hands them to the UI thread one at a time (sealed and frozen WPF objects are not bound to a thread). The UI thread uses an item if it has been handed over; otherwise it builds the item itself and freezes or seals it the same way (the result is the same whichever thread builds it). Items that cannot be frozen or sealed, and styles that reference them, are not handed over. `{StaticResource}` on the background thread searches only that dictionary. | `FAML_ASYNC=0` (lazy resources only) |
| Deferred subtrees | `faml:Defer="True"` on an element (a single `Content` / `Child` value) | Builds subtrees that are not visible at first (such as the contents of unselected tabs) at the dispatcher's Background priority after the first frame is rendered. If the tab is selected earlier, the subtree is built at that point. | `FAML_DEFER=0` |
| Parallel pre-JIT | Automatic (generated `Main`) | While the UI thread starts up, JIT-compiles the `InitializeComponent` of other windows and the generated code of deferred subtrees on the thread pool. It only compiles code and creates no WPF objects. Has no effect with ReadyToRun. | `FAML_WARMUP=0` |

A `Main` is generated for `Application` roots by default. To use your own `Main`, specify `faml:Main="False"` (the `faml:Async` prebuild then starts at the beginning of `InitializeComponent`).

To use `faml:` attributes, declare `@xmlns:faml "urn:faml"` and `@xmlns:mc "http://schemas.openxmlformats.org/markup-compatibility/2006"`, and specify `mc:Ignorable="faml"`. XAML tools (the designer, the XAML build) ignore these attributes.

`samples/Faml.TaskManager` (an MVVM task manager) compares the startup time of a FAML build and a XAML build made from the same markup. For results, see [`samples/Faml.TaskManager/README.en.md`](samples/Faml.TaskManager/README.en.md) and `docs/RESULTS.md`.

## QuickLook plugin (QuickLook.Plugin.FAMLViewer)

Previews `.faml` with the space bar in [QuickLook](https://github.com/QL-Win/QuickLook) 4.5.0 or later.

- **What it shows:** four views.
  - A preview of the UI after a safety check. Resources from `App.faml` in the same folder are applied. An `Application` is shown as a list of its resources.
  - Syntax highlighting that distinguishes FAML's own constructs.
  - The converted XAML.
  - Information about the document.
- **Viewer UI:** the viewer itself is written in FAML.
- **Safety:** the preview allows only WPF types used for display. Elements that can run code (`ObjectDataProvider`, `x:Code`, `x:Static`, events, custom types) and external references (image and font sources, UNC paths) are removed before loading.
- **Details:** for installation and more, see [`src/QuickLook.Plugin.FAMLViewer/README.en.md`](src/QuickLook.Plugin.FAMLViewer/README.en.md).

## Source generator and generated files

Type information comes from the Roslyn compilation in the source generator, and from the list of reference assemblies the build passes in the generated-file mode. For the C# `wpf` backend, when building from the command line (Core MSBuild) with an SDK of the `FamlToolDotNetVersion` .NET or later, the incremental source generator (`Faml.Generator`) generates the C#. Builds inside Visual Studio, design-time builds and the .NET Framework MSBuild generate `.g.cs` files in `obj/.../faml/<backend>/` and add them to the compilation, as before. `FamlUseSourceGenerator=false` always uses generated files. F# (`wpf-fsharp`) always uses generated files.

FAML syntax errors are reported as `FAML001`. With both the source generator and generated files, the diagnostic location is the line and column in the `.faml` file (the generated-file compiler prints `file(line,column): error FAML001: ...`, so Visual Studio's Error List can jump to the location) (the [diagnostics test project](tests/Faml.SourceGeneratorDiagnostics/Invalid.faml) fails to build on purpose).

## Display language

The messages of the compiler, the source generator, x2fmigrate, the build (MSBuild errors `FAML101`–`FAML110`), the Visual Studio extension and the QuickLook plugin are available in Japanese and English.

- **Default:** Japanese. English is used when the UI language (OS, Visual Studio, console) is English.
- **Choosing:** set the environment variable `FAML_LANGUAGE=ja|en`. Per project, use the MSBuild property `<FamlLanguage>en</FamlLanguage>` (or `-p:FamlLanguage=en`); for the command-line tools (`Faml.Compiler`, `x2fmigrate`), use `--language ja|en`.
- **Codes:** compiler diagnostics are `FAML001` in every language. The build errors have the following codes.

  | Code | Meaning |
  | --- | --- |
  | `FAML101` | Invalid `FamlToolDotNetVersion` |
  | `FAML102` | .NET SDK too old for `FamlToolDotNetVersion` |
  | `FAML103` | Compiler not found |
  | `FAML104` | Build host not supported by the source generator |
  | `FAML105` | Source generator not found |
  | `FAML106` | Unsupported `FamlBackend` |
  | `FAML107` | `UseWPF` required |
  | `FAML108` | F# project must select `wpf-fsharp` |
  | `FAML109` | `wpf-fsharp` requires an F# project |
  | `FAML110` | x2fmigrate not found |

- **x2fmigrate report:** the line prefixes of `obj\…\faml\xaml\report.txt` (`FAML  ` / `XAML  `) are the same in every language; only the reasons are translated.

## F# support

The `.faml` files of an F# project are compiled to F# (`FamlBackend=wpf-fsharp`, the default of F# projects). The compiler of C# (type resolution, literal conversion, every FAML feature) generates C# code that is translated to F#, so the F# code builds the same objects as the C# code. The generated files are the `.g.fs` files in `obj/.../faml/wpf-fsharp/`.

F# has no partial classes, so a `.faml` with `x:Class="Example.MainWindow"` generates the base class `Example.MainWindowBase` (derived from the root element's type). Its constructor calls `InitializeComponent`; the `x:Name` elements are fields (`x:FieldModifier` defaults to `internal`), and the markup's event handlers are abstract members (`obj * event args -> unit`). The code-behind (`MainWindow.faml.fs`) derives from the base class.

```fsharp
namespace Example

type MainWindow() =
    inherit MainWindowBase()
    override this.OnOk(_sender, _e) = this.Message.Text <- "OK"
```

- **Compilation order:** a generated file is added right before its code-behind (the markup can use the types of the earlier files, such as converters and view models). A `.faml` without code-behind (a view without handlers, for example) also generates the class `MainWindow`, and is added, in `Faml` item order, before the first code-behind (without any, before the last file). The code-behind file can be named with the `CodeBehind` metadata of the `Faml` item (`<Faml Include="Views\Main.faml" CodeBehind="Views\Views.fs" />`; several `.faml` files can share one).
- **Application:** the F# entry point is written in the last file of the project (`[<EntryPoint; STAThread>] let main _ = App().Run()`); `faml:Main` is not available. `faml:Async` resources are built in the background from `InitializeComponent`.
- **Run-time library:** the helper code the C# backend generates into each class is in the package's library for F# (`WPFExtension.FAMLFramework.FamlRuntime`).
- **Scope:** F# WPF projects for .NET 10 / 11 and .NET Framework 4.8 / 4.8.1. Checked by the [F# test project](tests/Faml.FSharpChecks/Faml.FSharpChecks.fsproj) (the markup of the C# runtime checks, and the TaskManager markup compiled) and the F# projects of the package checks (.NET 11, .NET 10, .NET Framework 4.8.1, the .NET Framework tools). The Visual Studio extension's template is C# only.

## X2CC (XAML to C# Converter)

[X2CC](src/X2CC/README.en.md) (`src/X2CC`, `x2cc`) converts WPF XAML (a Window, UserControl, Application, ... with `x:Class`) to C# partial classes (`<Name>.g.cs`) that build the same object tree with WPF API calls. Types, members and literals are resolved from the reference assemblies at conversion time. The output depends on WPF only (no BAML, no XAML parsing at run time, no FAML library); added to the project in place of the XAML, it works with the code-behind as it is. It uses the FAML compiler internally, but writes no `.faml` files.

```powershell
x2cc MainWindow.xaml App.xaml --output Generated --assembly MyApp
x2cc --project MyApp.csproj --output MyApp.x2cc
```

A project conversion converts every `Page` and `ApplicationDefinition` of the project, with the references, the assembly name and the `StartupUri` taken from the project. The check (`tests/X2CC/check.ps1`) converts the TaskManager's XAML build with X2CC, builds the project without its XAML for .NET and .NET Framework 4.8.1, and checks that the UI completes.

## Visual Studio 2026 extension (FAML editor and preview)

[FAML Tools](src/Faml.VisualStudio/README.en.md) (`src/Faml.VisualStudio`) is a VSIX for editing WPF `.faml` files in FAML syntax.

- **FAML editor**: highlights FAML syntax. FAML syntax is not treated as an error. FAML syntax errors and XML errors are shown at their location in the FAML.
- **Preview**: converts FAML to XAML internally and passes it to Visual Studio's XAML designer (the same designer as for `.xaml`). Opening a `.faml` shows it alongside automatically, and it follows edits. The preview shows only the design surface (code is edited in the FAML editor), and changes made in the designer are written back to the `.faml` in FAML syntax.
- **IntelliSense and typing assistance**: completion based on the type information of the project's reference assemblies (element names, property elements of the parent element, the end tag after `</`, properties, events, attached properties), automatic end-tag insertion and automatic indentation. Types, properties, events and property elements that do not exist are underlined with squiggles as you type.
- **Project template**: "FAML WPF Application" (choose .NET 10 / .NET 11 when creating it). It is created in FAML syntax.

## x2fmigrate

`dotnet build src/x2fmigrate/x2fmigrate.csproj -c Release` produces `x2fmigrate.exe`. Automatic migration currently covers a **limited subset of C# WPF**: SDK-style `net10.0-windows`, `net11.0-windows`, `net48` and `net481` projects, and old-style .NET Framework 4.8/4.8.1 projects (old-style projects require Visual Studio's MSBuild). Automatic migration of F# and multi-targeted projects is not supported, and the original target framework is not changed. For details on the options, see [x2fmigrate](src/x2fmigrate/README.en.md).

```powershell
src/x2fmigrate/bin/Release/net10.0/x2fmigrate.exe C:\path\App.csproj --output C:\path\App-faml
```

Unlike the automatic upgrade at build time, this creates `.faml` sources. It leaves the source project untouched, converts and builds a copy in a new directory, and publishes the output only if the build succeeds. An existing output directory is never overwritten. The generated project currently references this source tree's FAML framework by absolute path, so the reference must be adjusted to use it elsewhere. A successful build does not guarantee that the UI behaves correctly.

## Verification

GitHub Actions ([`.github/workflows/verify.yml`](.github/workflows/verify.yml)) runs the following on a Windows Server 2025 (Visual Studio 2026) runner for every push to `main` and `dev`, pull request, `v*` tag and manual run.

- **Regression checks:** all checks of `tests/run-all.ps1` (including the package checks). The results are shown as a table in the job summary, and each check's output is saved in the `check-logs` artifact. The QuickLook check skips itself, because the runner does not have QuickLook.
- **Build deliverables:** builds the NuGet package, the VSIX and the command-line tools, checks the versions (`FamlPackageVersion`, `FamlVsixVersion`), and saves them with their SHA-256 hashes as the `faml-<version>` artifact. No release is created.

To run them locally:

- `pwsh -NoProfile -File tests/run-all.ps1` (runs the checks below in one go; `-SkipPackageCheck` skips the package checks)
- `pwsh -NoProfile -File tests/Faml.PackageChecks/check.ps1` (builds and runs the package, the template project and a regular WPF project with the .NET 10 SDK only and with the .NET 11 SDK only)
- `dotnet build tests/Faml.XamlUpgradeChecks -c Release`, then `bin/Release/<TFM>/XamlUpgradeChecks.exe` (automatic XAML upgrade of a regular WPF project; .NET and .NET Framework 4.8.1)
- `dotnet run --project tests/Faml.RuntimeChecks/Faml.RuntimeChecks.csproj -c Release`
- `pwsh -NoProfile -File tests/Faml.CompilerChecks/check.ps1`
- `dotnet run --project tests/Faml.FSharpChecks/Faml.FSharpChecks.fsproj -c Release` (F# support: the markup of the C# runtime checks, and the TaskManager markup compiled)
- `dotnet run --project tests/Faml.WpfLiteralChecks/Faml.WpfLiteralChecks.csproj -c Release`
- `dotnet run --project tests/Faml.CSharp73Checks/Faml.CSharp73Checks.csproj -c Release` (C# 7.3 syntax of the C# generated from the TaskManager and runtime-check FAML files; the default language version of .NET Framework projects)
- `dotnet run --project tests/Faml.ModernWpfChecks -c Release` (ModernWpfUI; compares the results with a XAML build of the same markup)
- `dotnet run --project tests/Faml.WebView2Checks -c Release` (WebView2 and WebView2CompositionControl; shows a window briefly)
- `pwsh -NoProfile -File tests/x2fmigrate/check.ps1`
- `pwsh -NoProfile -File tests/X2CC/check.ps1` (X2CC: the TaskManager's XAML build converted to C#, built and run without XAML)
- `dotnet run --project tests/Faml.XamlSyntaxChecks -c Release` (conversion to XAML-compatible syntax, and templates)
- [Visual Studio extension checks](src/Faml.VisualStudio/README.en.md)
- [Performance measurement of a small WPF tree](tests/Faml.Benchmark/README.md)

WPF on .NET Framework 4.8 / 4.8.1 is checked by the automatic XAML upgrade checks (`net481`, `net48`), TaskManager (`net481`) and the package checks (`net48`, `net481`, and an old-style project built with Visual Studio MSBuild). Regular tests check hidden objects; only the startup tests show a window briefly.

## License

FAML is published under the [MIT License](LICENSE) (Copyright (c) 2026 rk0exn).

- **Bundled third-party components:** the NuGet package and the command-line tools contain .NET libraries (`System.Reflection.MetadataLoadContext`, `System.Text.Json` and others), and their .NET Framework 4.8 executables contain code generated by PolySharp, all under the MIT License. They are listed with their notices in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), which the deliverables carry too.
- **Used only to build and test:** the Visual Studio SDK (`Microsoft.VSSDK.BuildTools` and others, under the Microsoft Visual Studio Add-ons and Extensions license; the notices of the tools it contains list Apache-2.0, MPL-2.0 and other licenses), Roslyn, and the packages of the tests and samples (ModernWpfUI, WebView2) are not in the deliverables. The Visual Studio extension contains only FAML's own files (checked by GitHub Actions).
- **QuickLook plugin:** QuickLook (`QuickLook.Common`, GPL-3.0) is not bundled; the installed QuickLook loads the plugin. The MIT License is compatible with GPL-3.0.

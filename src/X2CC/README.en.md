# X2CC (XAML to C# Converter)

English | [日本語](README.md)

`x2cc` converts WPF XAML to C#. From XAML with `x:Class` (a Window, UserControl, Page, Application, ...) it generates the partial class (`InitializeComponent`, the `x:Name` fields, an Application's `Main`) that builds the same object tree with WPF API calls.

- **WPF only:** the generated C# uses no BAML, parses no XAML at run time and needs no FAML library. Added to the project in place of the XAML, it works with the existing code-behind (its `InitializeComponent` call and event handlers) as it is.
- **Resolved at conversion time:** types, properties, events, content properties and literals (through their type converters) are resolved from the metadata of the reference assemblies when converting. The project's own types are resolved by the C# compiler that compiles the generated code.
- **FAML's compiler inside:** the conversion runs FAML's XAML front end and WPF backend (no `.faml` files are written). XAML that FAML does not support is reported as error `X2CC001`, and no output is written for that file.

```powershell
dotnet build src/X2CC/X2CC.csproj -c Release
src/X2CC/bin/Release/net10.0/x2cc.exe MainWindow.xaml App.xaml --output Generated --assembly MyApp
src/X2CC/bin/Release/net10.0/x2cc.exe --project C:/path/MyApp.csproj --output C:/path/MyApp.x2cc
```

| Option | Meaning |
| --- | --- |
| `--output <directory>` | Output directory. Default: a file's own folder; for a project, `<project folder>.x2cc`. Output names are `<Name>.g.cs` (keeping the path in the project for a project). |
| `--reference <dll>`, `--references <list.txt>` | Reference assemblies for type resolution (default: the installed WPF). |
| `--assembly <name>` | The base of relative image and resource URIs (`pack://application:,,,/<name>;component/<folder>/`). |
| `--no-main` | No `Main` for an Application root (as XAML does for an Application that is not the `ApplicationDefinition`). |
| `--project <.csproj>` | Converts every `Page` and `ApplicationDefinition` of an SDK-style C# project, with the references (as the build resolves them), the assembly name and the `StartupUri` from the project (`--configuration`, `--framework` select them). |
| `--force` | Also overwrites existing files that X2CC did not generate (not overwritten by default). |
| `--language ja\|en` | The language of the messages. |

**XAML's defaults:** the class is `public` (`x:ClassModifier` changes it); `Main` is generated for an Application only (for a project, the `ApplicationDefinition` only). An Application's `StartupUri` creates the class of the converted file directly. XAML without `x:Class` (a ResourceDictionary loaded by URI, for example) cannot be converted. A class with a ResourceDictionary root can no longer be loaded by `Source` (URI): create it with `new`.

**In the project:** add the generated files and take the XAML out of the project (in an SDK-style project, `<EnableDefaultPageItems>false</EnableDefaultPageItems>` and `<EnableDefaultApplicationDefinition>false</EnableDefaultApplicationDefinition>`, or `Remove` the `Page` / `ApplicationDefinition` items). Convert again whenever the XAML changes. To keep the XAML and still compile it to C#, use the build-time XAML upgrade (a reference to `WPFExtension.FAMLFramework`).

**Checks:** `tests/X2CC/check.ps1` checks file and project conversion, identical output of the .NET and .NET Framework builds of the tool and the protection of existing files, and converts the TaskManager sample's XAML build, then builds and starts the project without its XAML on .NET and .NET Framework 4.8.1 (no BAML is produced and the UI completes).

**Direction:** `.faml`, the FAML compiler and x2fmigrate keep growing, but FAML is expected to move to the direct conversion of XAML to C# (X2CC) in the future.

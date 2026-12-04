# x2fmigrate

English | [日本語](README.md)

`x2fmigrate` migrates an existing project to FAML in the following steps.

1. Copies the project to a **new** directory.
2. Converts the evaluated WPF XAML items to FAML and adds the build integration.
3. Builds the copy and publishes the result only if the build succeeds.

The source directory is deliberately left untouched, and an existing output directory is never overwritten. Building a project runs its MSBuild targets and package restore, so use it only on projects you trust.

```powershell
dotnet build src/x2fmigrate/x2fmigrate.csproj -c Release
src/x2fmigrate/bin/Release/net10.0/x2fmigrate.exe C:/path/App.csproj --output C:/path/App-faml
```

`--faml-dotnet 10` or `11` sets the .NET of the FAML tools (`FamlToolDotNetVersion`) that the migrated project uses. `Auto` (the default) chooses according to the SDK that builds it.

The automatic XAML upgrade at build time (regular WPF projects that reference `WPFExtension.FAMLFramework`) also uses x2fmigrate's conversion. The build runs the x2fmigrate in the package's `tools/net10.0` and `tools/net11.0` (.NET builds) or `tools/net48` (.NET Framework 4.8 build, for builds without a .NET SDK) as `x2fmigrate --build <request.txt>`. Unlike migration, this mode does not change the project; it creates FAML and generated C# in `obj\…\faml\xaml\`.

For old-style .NET Framework 4.8 or 4.8.1 WPF projects, specify the existing configuration and platform if needed.

```powershell
x2fmigrate.exe C:/path/NxConsole.csproj --output C:/path/NxConsole-faml --configuration Debug_N481 --platform x64
```

## Display language

Messages are available in Japanese and English. Japanese is the default; English is used when the console's UI language is English. Choose it with `--language ja|en` (or the environment variable `FAML_LANGUAGE=ja|en`). In the automatic upgrade at build time, the MSBuild property `FamlLanguage` applies.

In the automatic upgrade's report (`obj\…\faml\xaml\report.txt`), the line prefixes (`FAML  ` / `XAML  `) are the same in every language; only the reasons are translated.

## Requirements and limitations

- Old-style projects require Visual Studio's MSBuild and the .NET Framework reference assemblies of the target version. If MSBuild is not found, specify `--msbuild <path to MSBuild.exe>`.
- The current implementation uses the project given with `--framework-project <path to WPFExtension.FAMLFramework.csproj>`, or finds it in the source tree. The migrated project file references this source tree by absolute path, so the path must be updated if the source tree is moved or deleted.
- Supported are SDK-style C# WPF projects targeting `net11.0-windows`, `net10.0-windows`, `net48` or `net481`, and old-style projects targeting .NET Framework 4.8 or 4.8.1. The target framework is never changed.
- F#, multi-targeting, conditional Page/ApplicationDefinition items, XAML outside the project and non-WPF platforms are rejected with an error until a migration path is implemented.

A successful build of the copy does not prove that the UI behaves the same. Check custom controls, styles, resources, Binding, startup and events in the migrated app. If there is FAML syntax that is not supported, the build of the copy fails and nothing is published. Verification covers only the specified build configuration.

`pwsh -NoProfile -File tests/x2fmigrate/check.ps1` runs the migration and rejection checks and prints a temporary output directory for inspection.

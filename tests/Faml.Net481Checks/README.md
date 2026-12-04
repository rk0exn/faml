# .NET Framework 4.8.1 WPF compatibility

This isolated fixture compiles the original NxConsole C# files and original XAML markup through the WPF FAML backend, targeting .NET Framework 4.8.1 and referencing the actual multitarget `WPFExtension.FAMLFramework` project. It requires the .NET 10 or .NET 11 SDK to execute the build-time compiler, the .NET Framework 4.8.1 targeting pack and runtime, and the NxConsole source directory. Override `NxConsoleSourceDir` if needed.

```powershell
dotnet run --project tests/Faml.Net481Checks/Faml.Net481Checks.csproj -c Release
& tests/Faml.Net481Checks/bin/Release/net481/Faml.Net481Checks.exe --startup
```

To verify the Visual Studio 2026 (MSBuild 18) build host, build with Visual Studio MSBuild. This .NET Framework host cannot load the .NET Source Generator, so the targets automatically use the generated-file fallback (`obj/Release/net481/faml/wpf/*.g.cs`). Build `src/Faml.Compiler` first so `FamlCompilerPath` exists.

```powershell
dotnet build src/Faml.Compiler/Faml.Compiler.csproj -c Release
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" tests/Faml.Net481Checks/Faml.Net481Checks.csproj -restore -t:Rebuild -p:Configuration=Release
& tests/Faml.Net481Checks/bin/Release/net481/Faml.Net481Checks.exe
& tests/Faml.Net481Checks/bin/Release/net481/Faml.Net481Checks.exe --startup
```

Verified on 2026-12-01 with MSBuild 18.12.3: clean rebuild with no warnings or errors, and both checks passed.

The normal checks verify object and name scopes, binding, events, dynamic resources, styles, triggers, control/data templates and custom control template parts. `--startup` briefly shows the actual window. This is targeted runtime verification, not full input or native hit-testing coverage. The fixture does not edit the NxConsole project.

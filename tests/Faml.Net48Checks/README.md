# .NET Framework 4.8 WPF compatibility

This fixture compiles the original NxConsole C# sources and the three original XAML files through FAML against the actual `net48` framework assembly. The original NxConsole project is not modified. Set `NxConsoleSourceDir` if it is not `S:\source\NxConsole`. The fixture uses `LangVersion=latest` because the original NxConsole source itself uses modern C#; `tests/x2fmigrate/check.ps1` separately verifies both SDK-style and legacy .NET Framework 4.8 projects without specifying `LangVersion`.

```powershell
dotnet run --project tests/Faml.Net48Checks/Faml.Net48Checks.csproj -c Release
& tests/Faml.Net48Checks/bin/Release/net48/Faml.Net48Checks.exe --startup
```

These targeted tests verify WPF object and name scopes, bindings, events, dynamic resources, styles, triggers, control/data templates and custom control template parts. The startup check briefly displays the window; native input and hit testing are outside its scope. Run `tests/x2fmigrate/check.ps1` to verify source-generator and generated-file fallback builds, both project formats, unchanged targets and the migrated startup behavior.

The verified machine has .NET Framework 4.8.1 installed (registry Release `534296`). The build uses the .NET Framework 4.8 reference assemblies, but execution uses the installed 4.8.1 in-place runtime; it is not evidence of execution on a machine with only 4.8 installed.

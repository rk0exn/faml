# NxConsole compatibility checks

These fixtures use the original NxConsole C# sources and the original XAML files without modifying the NxConsole project. The first project compiles those exact markup files as FAML; the second compiles the same files as ordinary WPF XAML/BAML. Both execute the same assertions. The original project targets .NET Framework 4.8.1; these fixtures target the newest .NET the SDK builds (.NET 11, or .NET 10 with the .NET 10 SDK) and exclude the old framework polyfills (`Index`, `Range`, `IsExternalInit`).

Set `NxConsoleSourceDir` if the source files are not at `S:\source\NxConsole`.

```powershell
dotnet run --project tests/Faml.NxConsoleXamlChecks/Faml.NxConsoleXamlChecks.csproj -c Release
dotnet run --project tests/Faml.NxConsoleChecks/Faml.NxConsoleChecks.csproj -c Release
# Application.Run / StartupUri: creates and briefly displays the window, then closes it.
dotnet run --project tests/Faml.NxConsoleXamlChecks/Faml.NxConsoleXamlChecks.csproj -c Release -- --startup
dotnet run --project tests/Faml.NxConsoleChecks/Faml.NxConsoleChecks.csproj -c Release -- --startup
```

The normal checks instantiate the real window classes without showing a window: they verify named elements including `Run`, WPF Binding and `ElementName`, dynamic resource updates, style triggers, `TemplateBinding`, a data template, the actual event handler, and `VirtualizedTextBox` template parts. They apply the nested ScrollBar template and verify `PART_Track.Thumb` and the thumb's own visual. These are targeted checks, not comprehensive end-to-end UI or native hit-testing tests.

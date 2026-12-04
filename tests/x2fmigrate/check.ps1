# x2fmigrate (migration of a WPF project to FAML in a new directory): migration, protection of the source and of existing
# outputs, rejected projects, .NET Framework 4.8/4.8.1 (SDK and legacy), .NET 10, and --faml-dotnet.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$fixture = Join-Path $PSScriptRoot 'fixtures\Wpf'
$cliProject = Join-Path $root 'src\x2fmigrate\x2fmigrate.csproj'
dotnet build $cliProject --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'x2fmigrate build failed.' }
# Migrated projects use this source tree's compiler (Release for old-style projects, else their configuration).
foreach ($c in 'Debug', 'Release') {
    dotnet build (Join-Path $root 'src\Faml.Compiler\Faml.Compiler.csproj') -c $c --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Faml.Compiler ($c) build failed." }
}
$cli = Join-Path $root "src\x2fmigrate\bin\Debug\net10.0\x2fmigrate.dll"
$work = Join-Path ([IO.Path]::GetTempPath()) ('x2fmigrate-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$out = Join-Path $work 'migrated'
$before = Get-FileHash (Join-Path $fixture 'MainWindow.xaml')
& dotnet $cli (Join-Path $fixture 'Wpf.csproj') --output $out
if ($LASTEXITCODE -ne 0 -or !(Test-Path (Join-Path $out 'App.faml')) -or !(Test-Path (Join-Path $out 'MainWindow.faml'))) { throw 'Valid WPF migration failed.' }
if ((Get-FileHash (Join-Path $fixture 'MainWindow.xaml')).Hash -ne $before.Hash) { throw 'Source file changed.' }
if (-not (Get-Content -Raw (Join-Path $out 'MainWindow.faml')).Contains('World @@test @@@@handle')) { throw 'Literal at signs were not escaped.' }
$projectHash = (Get-FileHash (Join-Path $out 'Wpf.csproj')).Hash
& dotnet $cli (Join-Path $fixture 'Wpf.csproj') --output $out 2>&1 | Out-String | Out-Null
if ($LASTEXITCODE -eq 0 -or (Get-FileHash (Join-Path $out 'Wpf.csproj')).Hash -ne $projectHash) { throw 'Existing output was not protected.' }
$fs = Join-Path $work 'unsupported.fsproj'
[IO.File]::WriteAllText($fs, '<Project Sdk="Microsoft.NET.Sdk"/>')
$badOut = Join-Path $work 'fs-output'
& dotnet $cli $fs --output $badOut 2>&1 | Out-String | Out-Null
if ($LASTEXITCODE -eq 0 -or (Test-Path $badOut)) { throw 'F# project was not blocked.' }
$legacy = Join-Path $work 'legacy.csproj'
[IO.File]::WriteAllText($legacy, '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><PropertyGroup><TargetFrameworkVersion>v4.8.1</TargetFrameworkVersion></PropertyGroup></Project>')
$legacyOut = Join-Path $work 'legacy-output'
& dotnet $cli $legacy --output $legacyOut 2>&1 | Out-String | Out-Null
if ($LASTEXITCODE -eq 0 -or (Test-Path $legacyOut)) { throw 'Legacy framework project was not blocked.' }
$nestedSource = Join-Path $work 'nested-source'
Copy-Item -LiteralPath $fixture -Destination $nestedSource -Recurse
New-Item -ItemType Directory (Join-Path $nestedSource 'Nested') | Out-Null
[IO.File]::WriteAllText((Join-Path $nestedSource 'Nested\Existing.faml'), '<Window/>')
$nestedOut = Join-Path $work 'nested-output'
& dotnet $cli (Join-Path $nestedSource 'Wpf.csproj') --output $nestedOut 2>&1 | Out-String | Out-Null
if ($LASTEXITCODE -eq 0 -or (Test-Path $nestedOut)) { throw 'Nested FAML input was not blocked.' }
$legacySource = Join-Path $work 'legacy-source'
Copy-Item -LiteralPath $fixture -Destination $legacySource -Recurse
$legacyProject = Join-Path $legacySource 'Legacy.csproj'
@"
<Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <Import Project="`$(MSBuildExtensionsPath)\`$(MSBuildToolsVersion)\Microsoft.Common.props" Condition="Exists('`$(MSBuildExtensionsPath)\`$(MSBuildToolsVersion)\Microsoft.Common.props')" />
  <PropertyGroup><OutputType>WinExe</OutputType><TargetFrameworkVersion>v4.8.1</TargetFrameworkVersion><LangVersion>latest</LangVersion><OutputPath>bin\Debug\</OutputPath></PropertyGroup>
  <ItemGroup><Reference Include="System"/><Reference Include="System.Core"/><Reference Include="WindowsBase"/><Reference Include="PresentationCore"/><Reference Include="PresentationFramework"/><Reference Include="System.Xaml"/></ItemGroup>
  <ItemGroup><ApplicationDefinition Include="App.xaml"/><Page Include="MainWindow.xaml"/><Compile Include="App.xaml.cs"/><Compile Include="MainWindow.xaml.cs"/></ItemGroup>
  <Import Project="`$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
</Project>
"@ | Set-Content -Encoding utf8 $legacyProject
$legacyGoodOut = Join-Path $work 'legacy-migrated'
& dotnet $cli $legacyProject --output $legacyGoodOut --configuration Debug --platform AnyCPU
if ($LASTEXITCODE -ne 0 -or !(Test-Path (Join-Path $legacyGoodOut 'MainWindow.faml'))) { throw 'Legacy net481 WPF migration failed.' }
$convertedProject = [xml](Get-Content -Raw (Join-Path $legacyGoodOut 'Legacy.csproj'))
if ($convertedProject.Project.PropertyGroup.TargetFrameworkVersion -notcontains 'v4.8.1') { throw 'Legacy target framework changed.' }
$ref481 = @($convertedProject.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'WPFExtension.FAMLFramework' })
if ($ref481.Count -ne 1 -or $ref481[0].HintPath -notmatch '[\\/]net481[\\/]WPFExtension\.FAMLFramework\.dll$') { throw 'Legacy net481 runtime reference is incorrect.' }

# Real SDK-style and legacy .NET Framework 4.8 projects, deliberately without
# LangVersion: both code-behind and FAML output must compile as the default C# 7.3.
foreach ($kind in @('sdk', 'legacy')) {
    $source = Join-Path $work "net48-$kind-source"
    Copy-Item -LiteralPath $fixture -Destination $source -Recurse
    @'
namespace Wpf { public partial class MainWindow : System.Windows.Window { public MainWindow() { InitializeComponent(); } } }
'@ | Set-Content -Encoding utf8 (Join-Path $source 'MainWindow.xaml.cs')
    @'
namespace Wpf { public partial class App : System.Windows.Application { } }
'@ | Set-Content -Encoding utf8 (Join-Path $source 'App.xaml.cs')
    @'
using System;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Wpf {
    internal static class TestEntry {
        [STAThread] private static int Main() {
            var application = new App();
            application.InitializeComponent();
            int result = 1;
            application.Startup += (sender, args) => application.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => {
                var window = application.MainWindow as MainWindow;
                var grid = window == null ? null : window.Content as Grid;
                var text = grid == null || grid.Children.Count != 1 ? null : grid.Children[0] as TextBlock;
                bool ok = window != null && window.IsLoaded && window.Title == "Hello" && text != null && text.Text == "World @test @@handle";
                result = ok ? 0 : 1;
                Console.WriteLine(ok ? "net48 migration runtime passed" : "net48 migration runtime failed");
                application.Shutdown();
            }));
            application.Run();
            return result;
        }
    }
}
'@ | Set-Content -Encoding utf8 (Join-Path $source 'TestEntry.cs')
    $project = Join-Path $source 'Wpf.csproj'
    if ($kind -eq 'sdk') {
        @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net48</TargetFramework><UseWPF>true</UseWPF><StartupObject>Wpf.TestEntry</StartupObject></PropertyGroup>
</Project>
'@ | Set-Content -Encoding utf8 $project
    } else {
        @'
<Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <Import Project="$(MSBuildExtensionsPath)\$(MSBuildToolsVersion)\Microsoft.Common.props" Condition="Exists('$(MSBuildExtensionsPath)\$(MSBuildToolsVersion)\Microsoft.Common.props')" />
  <PropertyGroup><OutputType>Exe</OutputType><TargetFrameworkVersion>v4.8</TargetFrameworkVersion><StartupObject>Wpf.TestEntry</StartupObject><OutputPath>bin\Debug\</OutputPath></PropertyGroup>
  <ItemGroup><Reference Include="System"/><Reference Include="System.Core"/><Reference Include="WindowsBase"/><Reference Include="PresentationCore"/><Reference Include="PresentationFramework"/><Reference Include="System.Xaml"/></ItemGroup>
  <ItemGroup><ApplicationDefinition Include="App.xaml"/><Page Include="MainWindow.xaml"/><Compile Include="App.xaml.cs"/><Compile Include="MainWindow.xaml.cs"/><Compile Include="TestEntry.cs"/></ItemGroup>
  <Import Project="$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
</Project>
'@ | Set-Content -Encoding utf8 $project
    }
    $original = (Get-FileHash -LiteralPath $project).Hash
    $destination = Join-Path $work "net48-$kind-migrated"
    & dotnet $cli $project --output $destination --configuration Debug --platform AnyCPU
    if ($LASTEXITCODE -ne 0) { throw "$kind net48 migration failed." }
    if ((Get-FileHash -LiteralPath $project).Hash -ne $original) { throw "$kind source project changed." }
    $migrated = Join-Path $destination 'Wpf.csproj'
    [xml]$migratedXml = Get-Content -Raw -LiteralPath $migrated
    $versionProperty = if ($kind -eq 'sdk') { $migratedXml.Project.PropertyGroup.TargetFramework } else { $migratedXml.Project.PropertyGroup.TargetFrameworkVersion }
    $expected = if ($kind -eq 'sdk') { 'net48' } else { 'v4.8' }
    $languageVersions = @($migratedXml.Project.PropertyGroup.LangVersion | Where-Object { $_ })
    if ($versionProperty -notcontains $expected -or $languageVersions.Count -ne 0) { throw "$kind net48 target or language version changed." }
    if ($kind -eq 'sdk') {
        & dotnet build $migrated --nologo -c Debug | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'SDK net48 source-generator build failed.' }
        $mode = (& dotnet msbuild $migrated -nologo -getProperty:FamlUseSourceGenerator).Trim()
        if ($LASTEXITCODE -ne 0 -or $mode -ne 'true') { throw "SDK net48 did not automatically select the source generator: $mode" }
        & dotnet build $migrated --nologo -c Debug -p:FamlUseSourceGenerator=false | Out-Host
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $destination 'obj\Debug\net48\faml\wpf\MainWindow.g.cs'))) { throw 'SDK net48 generated-file fallback failed.' }
        $exe = Join-Path $destination 'bin\Debug\net48\Wpf.exe'
    } else {
        $ref48 = @($migratedXml.Project.ItemGroup.Reference | Where-Object { $_.Include -eq 'WPFExtension.FAMLFramework' })
        if ($ref48.Count -ne 1 -or $ref48[0].HintPath -notmatch '[\\/]net48[\\/]WPFExtension\.FAMLFramework\.dll$') { throw 'Legacy net48 runtime reference is incorrect.' }
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $msbuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if (-not $msbuild) { throw 'Visual Studio MSBuild not found.' }
        & $msbuild $migrated -restore -nologo -v:minimal -p:Configuration=Debug -p:Platform=AnyCPU | Out-Host
        $exe = Join-Path $destination 'bin\Debug\Wpf.exe'
    }
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $exe)) { throw "$kind net48 migrated rebuild failed." }
    & $exe
    if ($LASTEXITCODE -ne 0) { throw "$kind net48 migrated runtime failed." }
}
# .NET 10 WPF projects are migrated (and built) like .NET 11 ones; the target framework is kept.
$net10Source = Join-Path $work 'net10-source'
Copy-Item -LiteralPath $fixture -Destination $net10Source -Recurse
$net10Project = Join-Path $net10Source 'Wpf.csproj'
(Get-Content -Raw $net10Project).Replace('<TargetFramework>net11.0-windows</TargetFramework>', '<TargetFramework>net10.0-windows</TargetFramework>') | Set-Content -Encoding utf8 -NoNewline $net10Project
$net10Out = Join-Path $work 'net10-migrated'
& dotnet $cli $net10Project --output $net10Out 2>&1 | Out-Host
if ($LASTEXITCODE -ne 0 -or !(Test-Path (Join-Path $net10Out 'MainWindow.faml'))) { throw 'net10.0-windows migration failed.' }
if (-not (Get-Content -Raw (Join-Path $net10Out 'Wpf.csproj')).Contains('<TargetFramework>net10.0-windows</TargetFramework>')) { throw 'net10.0-windows target framework changed.' }

# --faml-dotnet pins the .NET of the FAML tools in the migrated project; other values are rejected.
$badOption = Join-Path $work 'bad-option-output'
& dotnet $cli (Join-Path $fixture 'Wpf.csproj') --output $badOption --faml-dotnet 12 2>&1 | Out-String | Out-Null
if ($LASTEXITCODE -eq 0 -or (Test-Path $badOption)) { throw '--faml-dotnet 12 was not rejected.' }
$pinnedOut = Join-Path $work 'pinned-migrated'
$pinnedOutput = & dotnet $cli $net10Project --output $pinnedOut --faml-dotnet 10 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -or -not (Get-Content -Raw (Join-Path $pinnedOut 'Wpf.csproj')).Contains('<FamlToolDotNetVersion>10</FamlToolDotNetVersion>')) { throw "--faml-dotnet 10 migration failed:`n$pinnedOutput" }

Write-Host "x2fmigrate checks passed. Test outputs: $work"

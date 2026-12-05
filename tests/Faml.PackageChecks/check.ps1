# End-to-end check of the FAML release package, as a user gets it:
#   1. packs WPFExtension.FAMLFramework (FamlReleaseVersion) into a local feed and checks its content: the library for
#      net10.0-windows, net11.0-windows, net481 and net48, and tools/net10.0 and tools/net11.0 (compiler, source
#      generator, x2fmigrate);
#   2. creates a project from the Visual Studio template (FAML WPF Application) and builds it with ONLY one .NET SDK at a
#      time (global.json pins 10.0.x or 11.0.x) in both modes, source generator (automatic) and generated files
#      (FamlUseSourceGenerator=false), and with Visual Studio MSBuild (.NET Framework host, generated files), and runs
#      each build: .NET 10 SDK + net10.0-windows and .NET 11 SDK + net11.0-windows (all modes, with the .NET the
#      template's dialog chose as FamlToolDotNetVersion); .NET 11 SDK + net10.0-windows with FamlToolDotNetVersion=10
#      (net10.0 tools) and =Auto (the SDK's net11.0 tools), source generator. FamlToolDotNetVersion=11 under the .NET
#      10 SDK must fail with a clear error;
#   3. an ordinary WPF application (XAML and code-behind, no FAML files) that references the package: its XAML is
#      upgraded to FAML at build time by the package's x2fmigrate, with each SDK, for .NET 10 / 11 and .NET Framework
#      4.8 / 4.8.1, with the .NET and the .NET Framework tools, and with Visual Studio MSBuild; also as an old-style
#      .NET Framework 4.8 project built by Visual Studio MSBuild alone (Auto selects the .NET Framework tools).
#   The template project is also built with FamlToolDotNetVersion=Framework (the .NET Framework compiler).
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("faml-package-check-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$feed = Join-Path $work 'feed'
$packages = Join-Path $work 'packages'

$frameworkProject = Join-Path $root 'src\WPFExtension.FAMLFramework\WPFExtension.FAMLFramework.csproj'
$version = (& dotnet msbuild $frameworkProject -nologo -getProperty:FamlPackageVersion).Trim()
& dotnet pack $frameworkProject -c Release -o $feed --nologo -v q | Out-Host
if ($LASTEXITCODE -ne 0 -or !(Test-Path (Join-Path $feed "WPFExtension.FAMLFramework.$version.nupkg"))) { throw "Packing $version failed." }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "WPFExtension.FAMLFramework.$version.nupkg"))
$entries = $zip.Entries | ForEach-Object FullName
$nuspec = [IO.StreamReader]::new(($zip.Entries | Where-Object FullName -like '*.nuspec').Open()).ReadToEnd()
$zip.Dispose()
# The author of the package and of its assemblies (Directory.Build.props).
if ($nuspec -notmatch '<authors>rk0exn</authors>') { throw "Package ${version}: the authors are not rk0exn." }
$expanded = Join-Path $work 'nupkg'
Expand-Archive (Join-Path $feed "WPFExtension.FAMLFramework.$version.nupkg") $expanded -Force
$foreign = Get-ChildItem $expanded -Recurse -Include 'WPFExtension.FAMLFramework.dll', 'Faml.Compiler.dll', 'Faml.Compiler.exe', 'Faml.Generator.dll', 'x2fmigrate.dll', 'x2fmigrate.exe' |
    Where-Object { $_.VersionInfo.CompanyName -ne 'rk0exn' -or $_.VersionInfo.LegalCopyright -notmatch 'rk0exn' }
if ($foreign) { throw "Package ${version}: assemblies without the author rk0exn: $(($foreign | ForEach-Object { $_.FullName.Substring($expanded.Length + 1) }) -join ', ')" }
# The license: MIT, declared in the nuspec and carried as LICENSE (the repository's file, unchanged).
if ($nuspec -notmatch '<license type="expression">MIT</license>') { throw "Package ${version}: the license is not MIT." }
$packedLicense = Join-Path $expanded 'LICENSE'
if (-not (Test-Path -LiteralPath $packedLicense) -or (Get-FileHash $packedLicense).Hash -ne (Get-FileHash (Join-Path $root 'LICENSE')).Hash) { throw "Package ${version}: LICENSE is missing or differs from the repository's." }
# The third-party notices of the redistributed tool dependencies (THIRD-PARTY-NOTICES.md lists every one of them).
$missingNotices = 'THIRD-PARTY-NOTICES.md', 'THIRD-PARTY-NOTICES.dotnet.txt' | Where-Object { $entries -notcontains $_ }
if ($missingNotices) { throw "Package ${version}: missing $($missingNotices -join ', ')." }
$notices = Get-Content (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Raw
$unlisted = $entries | Where-Object { $_ -like 'tools/*.dll' } | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) } | Sort-Object -Unique |
    Where-Object { $_ -notin 'Faml.Compiler', 'Faml.Generator', 'x2fmigrate' -and -not $notices.Contains($_) }
if ($unlisted) { throw "Package ${version}: third-party assemblies not in THIRD-PARTY-NOTICES.md: $($unlisted -join ', ')" }
foreach ($n in '10', '11') {
    $hasLib = [bool]($entries -like "lib/net$n.0-windows*/WPFExtension.FAMLFramework.dll")
    $missing = @('Faml.Compiler.dll', 'Faml.Generator.dll', 'x2fmigrate.dll', 'x2fmigrate.runtimeconfig.json', 'System.Reflection.MetadataLoadContext.dll') | Where-Object { $entries -notcontains "tools/net$n.0/$_" }
    if (-not $hasLib -or $missing) { throw "Package ${version}: incomplete net$n.0 content (lib=$hasLib, missing tools: $($missing -join ', '))." }
}
$missing = @('Faml.Compiler.exe', 'Faml.Compiler.exe.config', 'x2fmigrate.exe', 'x2fmigrate.exe.config', 'System.Reflection.MetadataLoadContext.dll', 'System.Text.Json.dll') | Where-Object { $entries -notcontains "tools/net48/$_" }
if ($missing) { throw "Package ${version}: incomplete .NET Framework tools (missing: $($missing -join ', '))." }
foreach ($fx in 'net48', 'net481') { if (-not ($entries -like "lib/$fx/WPFExtension.FAMLFramework.dll")) { throw "Package ${version}: no $fx library." } }
Write-Host "Package $version contains net10.0 and net11.0 (library and tools), net48 and net481 (library), and the .NET Framework tools (tools/net48)."

# Project from the template, with the values the template wizard supplies for this variant.
$template = Join-Path $root 'src\Faml.VisualStudio\ProjectTemplates\FamlWpfApp'
$entry = @'
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace FamlConsumer
{
    internal static class TestEntry
    {
        [STAThread]
        private static int Main()
        {
            var application = new App();
            application.InitializeComponent();
            int result = 1;
            application.Startup += (sender, args) => application.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var window = application.MainWindow as MainWindow;
                var panel = window == null ? null : (StackPanel)((Grid)window.Content).Children[0];
                var title = panel == null ? null : (TextBlock)panel.Children[0];
                var greeting = panel == null ? null : (TextBlock)panel.Children[1];
                var button = panel == null ? null : (Button)panel.Children[2];
                button?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                bool ok = window != null && window.IsLoaded && title.Text == "MainWindow" && greeting.Text == "Clicked!";
                Console.WriteLine($"{(ok ? "PASS" : "FAIL")} runtime={Environment.Version} title='{title?.Text}' greeting='{greeting?.Text}'");
                result = ok ? 0 : 1;
                application.Shutdown();
            }));
            application.Run();
            return result;
        }
    }
}
'@
@"
<configuration><packageSources><clear /><add key="faml" value="$feed" /></packageSources></configuration>
"@ | Set-Content -Encoding utf8 (Join-Path $work 'nuget.config')
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = & $vswhere -version '[18.0,19.0)' -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'Visual Studio 2026 MSBuild was not found.' }

# $tools: the FamlToolDotNetVersion the template writes (the .NET chosen in its dialog).
function Test-Consumer([string]$sdkMajor, [string]$appMajor, [string]$tools = '', [switch]$Full) {
    $label = ".NET $sdkMajor SDK, net$appMajor.0-windows$(if ($tools) { ", FamlToolDotNetVersion=$tools" })"
    $case = Join-Path $work "sdk$sdkMajor-app$appMajor$tools"
    $app = Join-Path $case 'FamlConsumer'
    New-Item -ItemType Directory $case | Out-Null
    Copy-Item -LiteralPath $template -Destination $app -Recurse
    Remove-Item (Join-Path $app 'FamlWpfApp.vstemplate')
    Rename-Item (Join-Path $app 'FamlWpfApp.csproj') 'FamlConsumer.csproj'
    foreach ($file in Get-ChildItem $app -File) {
        $text = [IO.File]::ReadAllText($file.FullName)
        $setting = if ($tools) { "`r`n    <FamlToolDotNetVersion>$tools</FamlToolDotNetVersion>" } else { '' }
        $text = $text.Replace('$safeprojectname$', 'FamlConsumer').Replace('$famltargetframework$', "net$appMajor.0-windows").Replace('$famlversion$', $version).Replace('$famltoolsetting$', $setting)
        [IO.File]::WriteAllText($file.FullName, $text)
    }
    $entry | Set-Content -Encoding utf8 (Join-Path $app 'TestEntry.cs')
    "{ `"sdk`": { `"version`": `"$sdkMajor.0.100`", `"rollForward`": `"latestFeature`", `"allowPrerelease`": false } }" | Set-Content -Encoding utf8 (Join-Path $case 'global.json')
    Copy-Item (Join-Path $work 'nuget.config') $case
    $project = Join-Path $app 'FamlConsumer.csproj'
    $exe = Join-Path $app "bin\Debug\net$appMajor.0-windows\FamlConsumer.exe"
    $common = @('-nologo', '-p:Configuration=Debug', '-p:OutputType=Exe', '-p:StartupObject=FamlConsumer.TestEntry', '-p:RestoreAdditionalProjectSources=', "-p:RestorePackagesPath=$packages")
    # The tools the build uses: the chosen .NET, or with Auto the SDK's.
    $expectedTools = if ($tools -and $tools -ne 'Auto') { $tools } else { $sdkMajor }

    function Invoke-Consumer([string]$mode) {
        $output = & $exe 2>&1 | Out-String
        Write-Host "  [$label] ${mode}: $($output.Trim())"
        if ($LASTEXITCODE -ne 0 -or $output -notmatch "PASS runtime=$appMajor\.") { throw "[$label] $mode run failed." }
    }

    Push-Location $case
    try {
        $sdk = (& dotnet --version).Trim()
        if (-not $sdk.StartsWith("$sdkMajor.")) { throw "Expected a .NET $sdkMajor SDK, got $sdk." }
        & dotnet build $project @common | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "[$label] source-generator build failed." }
        $mode = (& dotnet msbuild $project -nologo -getProperty:FamlUseSourceGenerator "-p:RestorePackagesPath=$packages").Trim()
        $compiler = (& dotnet msbuild $project -nologo -getProperty:FamlCompilerPath "-p:RestorePackagesPath=$packages").Trim()
        if ($expectedTools -eq 'Framework') {
            # The .NET Framework tools: no source generator; the compiler is an .exe.
            if ($mode -ne 'false') { throw "[$label] the .NET Framework tools have no source generator (FamlUseSourceGenerator=$mode)." }
            if ($compiler -notmatch '[\\/]tools[\\/]net48[\\/]Faml\.Compiler\.exe$') { throw "[$label] expected the net48 tools, got $compiler." }
            Write-Host "  [$label] SDK $sdk, tools net48"
            Invoke-Consumer 'generated files (.NET Framework tools)'
        } else {
            if ($mode -ne 'true') { throw "[$label] the source generator was not selected (FamlUseSourceGenerator=$mode)." }
            if ($compiler -notmatch "[\\/]tools[\\/]net$expectedTools\.0[\\/]Faml\.Compiler\.dll$") { throw "[$label] expected the net$expectedTools.0 tools, got $compiler." }
            Write-Host "  [$label] SDK $sdk, tools net$expectedTools.0"
            Invoke-Consumer 'source generator'
        }
        # A .NET the SDK cannot serve is rejected with a clear error.
        if ($sdkMajor -eq '10') {
            $other = '11'
            $rejected = & dotnet build $project @common "-p:FamlToolDotNetVersion=$other" 2>&1 | Out-String
            # Error FAML102 (in Japanese or English; both name the SDK).
            $expected = "FAML102: FamlToolDotNetVersion=$other"
            if ($LASTEXITCODE -eq 0 -or -not $rejected.Contains($expected) -or -not $rejected.Contains(".NET $other SDK")) { throw "[$label] FamlToolDotNetVersion=$other was not rejected as expected:`n$rejected" }
            Write-Host "  [$label] FamlToolDotNetVersion=$other rejected: $expected"
        }
        if (-not $Full) { return }

        & dotnet build $project @common -p:FamlUseSourceGenerator=false | Out-Host
        if ($LASTEXITCODE -ne 0 -or !(Test-Path (Join-Path $app "obj\Debug\net$appMajor.0-windows\faml\wpf\MainWindow.g.cs"))) { throw "[$label] generated-file build failed." }
        Invoke-Consumer 'generated files'

        Remove-Item (Join-Path $app 'bin'), (Join-Path $app 'obj') -Recurse -Force
        & $msbuild $project -restore -v:minimal @common | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "[$label] Visual Studio MSBuild build failed." }
        Invoke-Consumer 'Visual Studio MSBuild'
    }
    finally { Pop-Location }
}


# An ordinary WPF application that references the package: nothing FAML-specific in it.
$wpfFiles = [ordered]@{
    'WpfConsumer.csproj' = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>{TFM}</TargetFramework>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WPFExtension.FAMLFramework" Version="$version" />
  </ItemGroup>
</Project>
"@
    'App.xaml' = @'
<Application x:Class="WpfConsumer.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             StartupUri="MainWindow.xaml">
    <Application.Resources>
        <SolidColorBrush x:Key="Accent" Color="#FF2266CC" />
    </Application.Resources>
</Application>
'@
    'App.xaml.cs' = @'
using System.Windows;

namespace WpfConsumer
{
    public partial class App : Application
    {
    }
}
'@
    'MainWindow.xaml' = @'
<Window x:Class="WpfConsumer.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="MainWindow" Height="200" Width="300">
    <StackPanel>
        <TextBlock x:Name="Greeting" Foreground="{StaticResource Accent}">Hello</TextBlock>
        <Button x:Name="Greet" Click="OnGreet">Greet</Button>
    </StackPanel>
</Window>
'@
    'MainWindow.xaml.cs' = @'
using System.Windows;

namespace WpfConsumer
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void OnGreet(object sender, RoutedEventArgs e)
        {
            Greeting.Text = "Clicked!";
        }
    }
}
'@
    'TestEntry.cs' = @'
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace WpfConsumer
{
    internal static class TestEntry
    {
        [STAThread]
        private static int Main()
        {
            var application = new App();
            application.InitializeComponent();
            int result = 1;
            application.Startup += (sender, args) => application.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var window = application.MainWindow as MainWindow;
                window?.Greet.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                bool faml = typeof(MainWindow).GetField("__famlInitialized", BindingFlags.Instance | BindingFlags.NonPublic) != null
                    && typeof(App).GetField("__famlInitialized", BindingFlags.Instance | BindingFlags.NonPublic) != null;
                bool ok = faml && window != null && window.IsLoaded && window.Greeting.Text == "Clicked!";
                Console.WriteLine((ok ? "PASS" : "FAIL") + " runtime=" + Environment.Version + " faml=" + faml + " greeting='" + (window == null ? null : window.Greeting.Text) + "'");
                result = ok ? 0 : 1;
                application.Shutdown();
            }));
            application.Run();
            return result;
        }
    }
}
'@
}

# An old-style (non-SDK) .NET Framework 4.8 WPF project with the same files: Visual Studio MSBuild only, no .NET SDK
# involved, so Auto selects the .NET Framework tools.
$legacyProject = @"
<?xml version="1.0" encoding="utf-8"?>
<Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <Import Project="`$(MSBuildExtensionsPath)\`$(MSBuildToolsVersion)\Microsoft.Common.props" Condition="Exists('`$(MSBuildExtensionsPath)\`$(MSBuildToolsVersion)\Microsoft.Common.props')" />
  <PropertyGroup>
    <Configuration Condition=" '`$(Configuration)' == '' ">Debug</Configuration>
    <Platform Condition=" '`$(Platform)' == '' ">AnyCPU</Platform>
    <OutputType>WinExe</OutputType>
    <RootNamespace>WpfConsumer</RootNamespace>
    <AssemblyName>WpfConsumer</AssemblyName>
    <TargetFrameworkVersion>v4.8</TargetFrameworkVersion>
    <ProjectTypeGuids>{60dc8134-eba5-43b8-bcc9-bb4bc16c2548};{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}</ProjectTypeGuids>
    <OutputPath>bin\`$(Configuration)\</OutputPath>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="System" />
    <Reference Include="System.Core" />
    <Reference Include="System.Xaml" />
    <Reference Include="WindowsBase" />
    <Reference Include="PresentationCore" />
    <Reference Include="PresentationFramework" />
  </ItemGroup>
  <ItemGroup>
    <ApplicationDefinition Include="App.xaml" />
    <Page Include="MainWindow.xaml" />
    <Compile Include="App.xaml.cs"><DependentUpon>App.xaml</DependentUpon></Compile>
    <Compile Include="MainWindow.xaml.cs"><DependentUpon>MainWindow.xaml</DependentUpon></Compile>
    <Compile Include="TestEntry.cs" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="WPFExtension.FAMLFramework" Version="$version" />
  </ItemGroup>
  <Import Project="`$(MSBuildToolsPath)\Microsoft.CSharp.targets" />
</Project>
"@

# $tfm: the application's target framework; $tools: FamlToolDotNetVersion ('' = Auto); -Legacy: the old-style project
# (Visual Studio MSBuild only); -Full: also builds the SDK project with Visual Studio MSBuild.
function Test-XamlConsumer([string]$sdkMajor, [string]$tfm, [string]$tools = '', [switch]$Full, [switch]$Legacy) {
    $label = if ($Legacy) { 'ordinary WPF, old-style net48 project, Visual Studio MSBuild' } else { "ordinary WPF, .NET $sdkMajor SDK, $tfm$(if ($tools) { ", FamlToolDotNetVersion=$tools" })" }
    $case = Join-Path $work ("wpf-" + $(if ($Legacy) { 'legacy' } else { "sdk$sdkMajor-$tfm$tools" }))
    $app = Join-Path $case 'WpfConsumer'
    New-Item -ItemType Directory $app | Out-Null
    foreach ($name in $wpfFiles.Keys) { [IO.File]::WriteAllText((Join-Path $app $name), $wpfFiles[$name].Replace('{TFM}', $tfm)) }
    Copy-Item (Join-Path $work 'nuget.config') $case
    $project = Join-Path $app 'WpfConsumer.csproj'
    if ($Legacy) {
        [IO.File]::WriteAllText($project, $legacyProject)
        $exe = Join-Path $app 'bin\Debug\WpfConsumer.exe'
        $report = Join-Path $app 'obj\Debug\faml\xaml\report.txt'
    } else {
        "{ `"sdk`": { `"version`": `"$sdkMajor.0.100`", `"rollForward`": `"latestFeature`", `"allowPrerelease`": false } }" | Set-Content -Encoding utf8 (Join-Path $case 'global.json')
        $exe = Join-Path $app "bin\Debug\$tfm\WpfConsumer.exe"
        $report = Join-Path $app "obj\Debug\$tfm\faml\xaml\report.txt"
    }
    $runtime = if ($Legacy -or $tfm -like 'net4*') { '4' } else { $tfm.Substring(3, $tfm.IndexOf('.') - 3) }
    $framework = $Legacy -or $tools -eq 'Framework'
    $expected = if ($framework) { '[\\/]tools[\\/]net48[\\/]x2fmigrate\.exe$' } else { "[\\/]tools[\\/]net$sdkMajor\.0[\\/]x2fmigrate\.dll$" }
    $common = @('-nologo', '-p:Configuration=Debug', '-p:OutputType=Exe', '-p:StartupObject=WpfConsumer.TestEntry', "-p:RestorePackagesPath=$packages")
    if ($tools) { $common += "-p:FamlToolDotNetVersion=$tools" }
    function Invoke-WpfConsumer([string]$mode) {
        $upgraded = @(Get-Content $report | Where-Object { $_ -like 'FAML  *' }).Count
        $output = & $exe 2>&1 | Out-String
        Write-Host "  [$label] ${mode}: $($output.Trim()); $upgraded of 2 XAML files upgraded"
        if ($LASTEXITCODE -ne 0 -or $output -notmatch "PASS runtime=$runtime\." -or $upgraded -ne 2) { throw "[$label] $mode failed:`n$(Get-Content -Raw $report)" }
    }
    Push-Location $case
    try {
        if ($Legacy) {
            & $msbuild $project -restore -v:minimal @common | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "[$label] build failed." }
            $migrator = (& $msbuild $project -nologo -getProperty:FamlMigratorPath "-p:RestorePackagesPath=$packages").Trim()
        } else {
            & dotnet build $project @common | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "[$label] build failed." }
            $migrator = (& dotnet msbuild $project -nologo -getProperty:FamlMigratorPath "-p:RestorePackagesPath=$packages" $(if ($tools) { "-p:FamlToolDotNetVersion=$tools" })).Trim()
        }
        if ($migrator -notmatch $expected) { throw "[$label] unexpected x2fmigrate: $migrator" }
        Write-Host "  [$label] x2fmigrate: $(Split-Path (Split-Path $migrator) -Leaf)\$(Split-Path $migrator -Leaf)"
        Invoke-WpfConsumer $(if ($Legacy) { 'Visual Studio MSBuild' } else { 'dotnet build' })
        if (-not $Full) { return }
        Remove-Item (Join-Path $app 'bin'), (Join-Path $app 'obj') -Recurse -Force
        & $msbuild $project -restore -v:minimal @common | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "[$label] Visual Studio MSBuild build failed." }
        Invoke-WpfConsumer 'Visual Studio MSBuild'
    }
    finally { Pop-Location }
}

# An F# WPF application that references the package: its .faml files are compiled to F# (FamlBackend wpf-fsharp, the
# default for F# projects) and the F# code-behind derives from the generated base class.
$fsFiles = [ordered]@{
    'FSharpConsumer.fsproj' = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>{TFM}</TargetFramework>
    <UseWPF>true</UseWPF>{TOOLS}
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="MainWindow.faml.fs" />
    <Compile Include="Program.fs" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="WPFExtension.FAMLFramework" Version="$version" />
  </ItemGroup>
</Project>
"@
    'App.faml' = @'
<Application @xmlns "http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             @xmlns:x "http://schemas.microsoft.com/winfx/2006/xaml"
             x:Class="FSharpConsumer.App">
  <Application.Resources>
    <SolidColorBrush x:Key="Accent" Color="#FF2266CC" />
  </Application.Resources>
</Application>
'@
    'MainWindow.faml' = @'
<Window @xmlns "http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        @xmlns:x "http://schemas.microsoft.com/winfx/2006/xaml"
        x:Class="FSharpConsumer.MainWindow" Title="F# consumer" Width="300" Height="200">
  <StackPanel>
    <TextBlock x:Name="Message" Text="Hello" Foreground="{StaticResource Accent}" />
    <Button x:Name="Greet" Content="Greet" Click="OnGreet" />
  </StackPanel>
</Window>
'@
    'MainWindow.faml.fs' = @'
namespace FSharpConsumer

type MainWindow() =
    inherit MainWindowBase()
    override this.OnGreet(_, _) = this.Message.Text <- "Clicked!"
'@
    'Program.fs' = @'
module Program

open System
open System.Windows
open System.Windows.Controls.Primitives
open System.Windows.Media
open FSharpConsumer

[<EntryPoint; STAThread>]
let main _ =
    let app = App()
    let window = MainWindow()
    window.Greet.RaiseEvent(RoutedEventArgs(ButtonBase.ClickEvent))
    let accent = window.Message.Foreground :?> SolidColorBrush
    let ok = window.Title = "F# consumer" && window.Message.Text = "Clicked!" && accent.Color = Color.FromRgb(0x22uy, 0x66uy, 0xCCuy) && Object.ReferenceEquals(Application.Current, app)
    printfn "%s runtime=%s message='%s'" (if ok then "PASS" else "FAIL") (string Environment.Version) window.Message.Text
    if ok then 0 else 1
'@
}

function Test-FSharpConsumer([string]$sdkMajor, [string]$tfm, [string]$tools = '') {
    $label = "F#, .NET $sdkMajor SDK, $tfm$(if ($tools) { ", FamlToolDotNetVersion=$tools" })"
    $case = Join-Path $work "fsharp-sdk$sdkMajor-$tfm$tools"
    $app = Join-Path $case 'FSharpConsumer'
    New-Item -ItemType Directory $app | Out-Null
    foreach ($name in $fsFiles.Keys) {
        $setting = if ($tools) { "`r`n    <FamlToolDotNetVersion>$tools</FamlToolDotNetVersion>" } else { '' }
        $fsFiles[$name].Replace('{TFM}', $tfm).Replace('{TOOLS}', $setting) | Set-Content -Encoding utf8 (Join-Path $app $name)
    }
    "{ `"sdk`": { `"version`": `"$sdkMajor.0.100`", `"rollForward`": `"latestFeature`", `"allowPrerelease`": false } }" | Set-Content -Encoding utf8 (Join-Path $case 'global.json')
    Copy-Item (Join-Path $work 'nuget.config') $case
    $project = Join-Path $app 'FSharpConsumer.fsproj'
    Push-Location $case
    try {
        & dotnet build $project -nologo -p:Configuration=Debug -p:RestoreAdditionalProjectSources= "-p:RestorePackagesPath=$packages" | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "[$label] build failed." }
        $generated = Get-ChildItem (Join-Path $app 'obj') -Recurse -Filter '*.g.fs' | Where-Object { $_.FullName -match '[\\/]faml[\\/]wpf-fsharp[\\/]' }
        if (@($generated).Count -ne 2) { throw "[$label] expected App.g.fs and MainWindow.g.fs, found: $(@($generated).Name -join ', ')." }
        $exe = Join-Path $app "bin\Debug\$tfm\FSharpConsumer.exe"
        $output = & $exe 2>&1 | Out-String
        Write-Host "  [$label] $($output.Trim())"
        $runtime = if ($tfm -like 'net4*') { '4' } else { $tfm.Substring(3, 2) }
        if ($LASTEXITCODE -ne 0 -or $output -notmatch "PASS runtime=$runtime\.") { throw "[$label] run failed." }
    }
    finally { Pop-Location }
}

Test-Consumer '10' '10' '10' -Full
Test-Consumer '11' '11' '11' -Full
Test-Consumer '11' '10' '10'
Test-Consumer '11' '10' 'Auto'
Test-Consumer '11' '11' 'Framework' -Full
Test-XamlConsumer '10' 'net10.0-windows' -Full
Test-XamlConsumer '11' 'net11.0-windows' -Full
Test-XamlConsumer '11' 'net48' -Full
Test-XamlConsumer '11' 'net481' 'Framework' -Full
Test-XamlConsumer '' 'net48' -Legacy
Test-FSharpConsumer '11' 'net11.0-windows'
Test-FSharpConsumer '10' 'net10.0-windows'
Test-FSharpConsumer '11' 'net481'
Test-FSharpConsumer '11' 'net48' 'Framework'
Write-Host "FAML package checks passed ($version). Test outputs: $work"

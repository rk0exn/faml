# X2CC (XAML to C# Converter): file and project conversion, the .NET and .NET Framework builds of the tool (same output),
# protection of files it did not generate, and an application whose XAML is replaced by the converted C#: the
# TaskManager sample (XAML build) without its .xaml files, built for .NET and .NET Framework 4.8.1, starts and
# completes its UI.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $root 'src\X2CC\X2CC.csproj'
dotnet build $project -c Release --nologo -v q | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'X2CC build failed.' }
$tfm = (& dotnet msbuild $project -nologo -getProperty:TargetFrameworks).Trim().Split(';')[0]
$cli = Join-Path $root "src\X2CC\bin\Release\$tfm\x2cc.dll"
$cliNetFx = Join-Path $root 'src\X2CC\bin\Release\net48\x2cc.exe'
$work = Join-Path ([IO.Path]::GetTempPath()) ('x2cc-check-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$fixture = Join-Path $root 'tests\x2fmigrate\fixtures\Wpf'

# 1. Files: an Application (its StartupUri is one of the files) and a Window.
$out = Join-Path $work 'files'
& dotnet $cli (Join-Path $fixture 'App.xaml') (Join-Path $fixture 'MainWindow.xaml') --output $out --assembly Wpf --language en | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'File conversion failed.' }
$app = Get-Content -Raw (Join-Path $out 'App.g.cs')
$window = Get-Content -Raw (Join-Path $out 'MainWindow.g.cs')
if (-not $app.Contains('// X2CC (XAML to C# Converter): generated from App.xaml') -or -not $app.Contains('public static void Main()') -or -not $app.Contains('new global::Wpf.MainWindow()')) { throw 'App.g.cs: marker, Main or StartupUri class missing.' }
if (-not $window.Contains('public partial class MainWindow : global::System.Windows.Window') -or -not $window.Contains('public void InitializeComponent()')) { throw 'MainWindow.g.cs: class or InitializeComponent missing.' }
if (($app + $window).Contains('WPFExtension') -or (Get-ChildItem $work -Recurse -Filter '*.faml')) { throw 'The output must need WPF only (no FAML library, no .faml files).' }
# The .NET Framework build of the tool converts identically.
$outNetFx = Join-Path $work 'files-netfx'
& $cliNetFx (Join-Path $fixture 'App.xaml') (Join-Path $fixture 'MainWindow.xaml') --output $outNetFx --assembly Wpf --language en | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'File conversion (.NET Framework build) failed.' }
foreach ($name in 'App.g.cs', 'MainWindow.g.cs') {
    if ((Get-FileHash (Join-Path $out $name)).Hash -ne (Get-FileHash (Join-Path $outNetFx $name)).Hash) { throw "$name differs between the .NET and .NET Framework builds of X2CC." }
}
# --no-main: an Application without Main.
$noMain = Join-Path $work 'no-main'
& dotnet $cli (Join-Path $fixture 'App.xaml') --output $noMain --no-main --language en | Out-Host
if ($LASTEXITCODE -ne 0 -or (Get-Content -Raw (Join-Path $noMain 'App.g.cs')).Contains('static void Main()')) { throw '--no-main was not applied.' }

# 2. Protection: a file X2CC did not generate is kept (unless --force); a generated one is replaced.
$own = Join-Path $work 'own'
New-Item -ItemType Directory $own | Out-Null
Set-Content (Join-Path $own 'MainWindow.g.cs') '// hand-written'
& dotnet $cli (Join-Path $fixture 'MainWindow.xaml') --output $own --language en | Out-Null
if ($LASTEXITCODE -eq 0 -or (Get-Content -Raw (Join-Path $own 'MainWindow.g.cs')).Trim() -ne '// hand-written') { throw 'An existing file was overwritten.' }
& dotnet $cli (Join-Path $fixture 'MainWindow.xaml') --output $own --force --language en | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Get-Content -Raw (Join-Path $own 'MainWindow.g.cs')).Contains('X2CC')) { throw '--force did not replace the file.' }
& dotnet $cli (Join-Path $fixture 'MainWindow.xaml') --output $own --language en | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'A file X2CC generated was not replaced.' }
# A file without x:Class cannot become a class.
$plain = Join-Path $work 'Plain.xaml'
Set-Content $plain '<Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" />'
$text = & dotnet $cli $plain --output (Join-Path $work 'plain') --language en 2>&1 | Out-String
if ($LASTEXITCODE -ne 1 -or $text -notmatch 'error X2CC001: no x:Class') { throw "A file without x:Class was not rejected:`n$text" }

# 3. A project: the TaskManager sample's XAML build, converted and built without XAML.
$tm = Join-Path $work 'tm'
New-Item -ItemType Directory $tm | Out-Null
foreach ($part in 'TaskManager.Xaml', 'TaskManager.Core', 'Shared', 'TaskManager.Apps.props') {
    Copy-Item -LiteralPath (Join-Path $root "samples\Faml.TaskManager\$part") -Destination $tm -Recurse
}
Get-ChildItem $tm -Directory -Recurse | Where-Object { $_.Name -in 'bin', 'obj' } | Remove-Item -Recurse -Force
"<Project>`n  <Import Project=`"$(Join-Path $root 'Directory.Build.props')`" />`n</Project>" | Set-Content (Join-Path $tm 'Directory.Build.props')
$csproj = Join-Path $tm 'TaskManager.Xaml\TaskManager.Xaml.csproj'
$generated = Join-Path $tm 'TaskManager.Xaml\Generated'
& dotnet $cli --project $csproj --output $generated --language en | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Project conversion failed.' }
foreach ($name in 'App.g.cs', 'MainWindow.g.cs', 'MessageDialog.g.cs') { if (-not (Test-Path (Join-Path $generated $name))) { throw "Project conversion: $name missing." } }
# The project without its XAML: the converted C# builds the UI.
$xml = Get-Content -Raw $csproj
$xml = $xml.Replace('</AssemblyTitle>', "</AssemblyTitle>`n    <EnableDefaultPageItems>false</EnableDefaultPageItems>`n    <EnableDefaultApplicationDefinition>false</EnableDefaultApplicationDefinition>")
Set-Content $csproj $xml -Encoding utf8
dotnet build $csproj -c Release --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The converted TaskManager failed to build.' }
$results = @()
foreach ($target in (& dotnet msbuild $csproj -nologo -getProperty:TargetFrameworks).Trim().Split(';')) {
    $exe = Join-Path $tm "TaskManager.Xaml\bin\Release\$target\TaskManager.Xaml.exe"
    if (-not (Test-Path (Join-Path $tm "TaskManager.Xaml\obj\Release\$target")) -or (Get-ChildItem (Join-Path $tm "TaskManager.Xaml\obj\Release\$target") -Filter '*.baml' -Recurse)) { throw "$target compiled XAML (BAML)." }
    $json = Join-Path $work "probe-$target.json"
    $proc = Start-Process $exe -ArgumentList '--startup-probe', $json -PassThru
    if (-not $proc.WaitForExit(120000)) { $proc.Kill(); throw "The converted TaskManager ($target) did not finish." }
    if ($proc.ExitCode -ne 0 -or -not (Test-Path $json)) { throw "The converted TaskManager ($target) exited $($proc.ExitCode) without metrics." }
    $results += "$target $([math]::Round((Get-Content $json -Raw | ConvertFrom-Json).ProcessToFirstFrame)) ms"
}
Write-Host "X2CC checks passed (files, protection, TaskManager without XAML: $($results -join ', ')). Test outputs: $work"

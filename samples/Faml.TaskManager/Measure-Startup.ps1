<#
  Builds the FAML and XAML task managers in Release and compares their startup.
    -ReadyToRun   also publishes both with ReadyToRun (artifacts\r2r\) and measures that mode
    -Net481       also measures the .NET Framework 4.8.1 builds
    -Runs N       measured launches per build (default 20; two warm-up rounds are discarded)
    -Core N       also runs the TaskManager.Core sampling micro-benchmark for N cycles
  Results are printed and written to artifacts\startup-<mode>.md.
#>
param([switch]$ReadyToRun, [switch]$Net481, [int]$Runs = 20, [int]$Core = 0)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
# The .NET build of the applications: the newest .NET the SDK builds (FamlToolTargetFramework, Directory.Build.props).
$benchProject = Join-Path $PSScriptRoot 'TaskManager.StartupBench\TaskManager.StartupBench.csproj'
$tfm = ((& dotnet msbuild $benchProject -nologo -getProperty:TargetFrameworks) -split ';')[0].Trim()
function Invoke-Checked([string]$what, [scriptblock]$command) { & $command | Out-Host; if ($LASTEXITCODE -ne 0) { throw "$what failed." } }

# The XAML views must be the mechanical conversion of the FAML views, or the comparison is not like for like.
$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot 'Sync-XamlTwin.ps1') -Check
if ($LASTEXITCODE -ne 0) { throw 'TaskManager.Xaml is out of date: run Sync-XamlTwin.ps1.' }

Invoke-Checked 'Faml.Compiler' { dotnet build (Join-Path $root 'src\Faml.Compiler\Faml.Compiler.csproj') -c Release --nologo -v q }
foreach ($app in 'TaskManager.Faml', 'TaskManager.Xaml', 'TaskManager.StartupBench') {
    Invoke-Checked $app { dotnet build (Join-Path $PSScriptRoot "$app\$app.csproj") -c Release --nologo -v q }
}
$modes = @('jit')
if ($ReadyToRun) {
    foreach ($app in 'Faml', 'Xaml') {
        $out = Join-Path $PSScriptRoot "artifacts\r2r\$($app.ToLowerInvariant())"
        Invoke-Checked "publish $app (ReadyToRun)" { dotnet publish (Join-Path $PSScriptRoot "TaskManager.$app\TaskManager.$app.csproj") -c Release -f $tfm -r win-x64 --self-contained false -p:PublishReadyToRun=true -o $out --nologo -v q }
    }
    $modes += 'r2r'
}
if ($Net481) { $modes += 'net481' }
$benchTfm = $tfm
$bench = Join-Path $PSScriptRoot "TaskManager.StartupBench\bin\Release\$benchTfm\TaskManager.StartupBench.exe"
if (-not (Test-Path -LiteralPath $bench)) { throw "Startup benchmark runner not found: $bench" }
if ($Core -gt 0) { Invoke-Checked 'core benchmark' { & $bench --core $Core } }
foreach ($mode in $modes) {
    Invoke-Checked "startup benchmark ($mode)" { & $bench --mode $mode --runs $Runs --out (Join-Path $PSScriptRoot "artifacts\startup-$mode.md") }
}

# Runs the FAML regression checks. The repository's test applications target the newest .NET the SDK builds
# (FamlToolTargetFramework); the package check also builds projects with only one .NET SDK (10 or 11) at a time.
#   -LogDirectory <dir>   also writes each check's full output to <dir>\<check>.log (CI uploads them)
#   -ExcludeNxConsole     leaves out the checks that compile the NxConsole sources (not in this repository; CI passes it)
# On GitHub Actions the results are also written to the job summary ($env:GITHUB_STEP_SUMMARY).
param([switch]$SkipPackageCheck, [string]$LogDirectory, [switch]$ExcludeNxConsole)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$results = [ordered]@{}
$nxConsoleDir = if ($env:NxConsoleSourceDir) { $env:NxConsoleSourceDir } else { 'S:\source\NxConsole' }
$nxConsoleTests = 'Faml.CSharp73Checks', 'Faml.NxConsoleChecks', 'Faml.NxConsoleXamlChecks', 'Faml.Net48Checks', 'Faml.Net481Checks'
if ($LogDirectory) { New-Item -ItemType Directory -Force $LogDirectory | Out-Null }
function Step([string]$name, [scriptblock]$body) {
    $started = Get-Date
    $output = & $body 2>&1 | Out-String
    $ok = $LASTEXITCODE -eq 0
    if ($LogDirectory) { Set-Content -LiteralPath (Join-Path $LogDirectory (($name -split ' ')[0] + '.log')) -Value $output -Encoding utf8 }
    Write-Host ("{0} {1} ({2:n0} s)" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, ((Get-Date) - $started).TotalSeconds)
    $last = ($output.Trim() -split "`r?`n" | Select-Object -Last 1)
    $script:results[$name] = "$(if ($ok) { 'PASS' } else { 'FAIL' })  $last"
    if (-not $ok) { Write-Host $output }
}

foreach ($configuration in 'Debug', 'Release') {
    & dotnet build (Join-Path $root 'src\Faml.Compiler\Faml.Compiler.csproj') -c $configuration --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Faml.Compiler ($configuration) failed to build." }
}

foreach ($test in 'Faml.XamlSyntaxChecks', 'Faml.RuntimeChecks', 'Faml.WpfLiteralChecks', 'Faml.CSharp73Checks', 'Faml.ModernWpfChecks',
                  'Faml.WebView2Checks', 'Faml.NxConsoleChecks', 'Faml.NxConsoleXamlChecks', 'Faml.FSharpBuilderChecks', 'Faml.Net48Checks', 'Faml.Net481Checks') {
    if ($ExcludeNxConsole -and $test -in $nxConsoleTests) { continue }
    $project = Get-ChildItem (Join-Path $root "tests\$test") -Filter '*.?sproj' | Select-Object -First 1
    # These compile the original NxConsole sources (not in this repository): set NxConsoleSourceDir to their folder.
    # (Path.Combine, not Join-Path: the default S: drive may not exist, e.g. on CI runners.)
    if ($test -in $nxConsoleTests -and -not (Test-Path -LiteralPath ([IO.Path]::Combine($nxConsoleDir, 'VirtualizedTextBox.cs')))) {
        $results[$test] = "SKIP  NxConsole sources not found at $nxConsoleDir (set NxConsoleSourceDir)"
        continue
    }
    Step $test { dotnet run --project $project.FullName -c Release }
}
Step 'Faml.XamlUpgradeChecks (ordinary WPF XAML upgraded at build time; .NET, .NET Framework 4.8.1 and 4.8; .NET and .NET Framework tools)' {
    $dir = Join-Path $root 'tests\Faml.XamlUpgradeChecks'
    $project = Join-Path $dir 'Faml.XamlUpgradeChecks.csproj'
    $tfms = (& dotnet msbuild $project -nologo -getProperty:TargetFrameworks).Trim() -split ';' | Where-Object { $_ }
    $passed = @()
    # Auto (the SDK's .NET tools), then Framework (the .NET Framework 4.8 tools), each from a clean upgrade output.
    foreach ($tools in 'Auto', 'Framework') {
        Get-ChildItem (Join-Path $dir 'obj\Release') -Directory -ErrorAction SilentlyContinue | ForEach-Object { Remove-Item (Join-Path $_.FullName 'faml\xaml') -Recurse -Force -ErrorAction SilentlyContinue }
        & dotnet build $project -c Release --nologo -v q "-p:FamlToolDotNetVersion=$tools" | Out-Null
        if ($LASTEXITCODE -ne 0) { "Faml.XamlUpgradeChecks build failed (tools: $tools)"; return }
        $migrator = (& dotnet msbuild $project -nologo -getProperty:FamlMigratorPath "-p:FamlToolDotNetVersion=$tools" -p:TargetFramework=net48).Trim()
        if (($tools -eq 'Framework') -ne ($migrator -match '[\\/]net48[\\/]x2fmigrate\.exe$')) { $global:LASTEXITCODE = 1; "unexpected tools for ${tools}: $migrator"; return }
        foreach ($tfm in $tfms) {
            $out = & (Join-Path $dir "bin\Release\$tfm\XamlUpgradeChecks.exe") 2>&1 | Out-String
            if ($LASTEXITCODE -ne 0) { "[$tools tools, $tfm] $out"; return }
            $passed += "$tfm/$tools"
        }
    }
    $global:LASTEXITCODE = 0
    'passed: ' + ($passed -join ', ')
}
Step 'Faml.CompilerChecks' { pwsh -NoProfile -File (Join-Path $root 'tests\Faml.CompilerChecks\check.ps1') }
Step 'x2fmigrate' { pwsh -NoProfile -File (Join-Path $root 'tests\x2fmigrate\check.ps1') }
Step 'Faml.SourceGeneratorDiagnostics (must fail with FAML001)' {
    $out = & dotnet build (Join-Path $root 'tests\Faml.SourceGeneratorDiagnostics\Faml.SourceGeneratorDiagnostics.csproj') --nologo 2>&1 | Out-String
    $hit = $out -split "`r?`n" | Where-Object { $_ -match 'Invalid\.faml\(4,4\): error FAML001' } | Select-Object -First 1
    if ($LASTEXITCODE -ne 0 -and $hit) { $global:LASTEXITCODE = 0; $hit.Trim() } else { $global:LASTEXITCODE = 1; $out }
}
Step 'Faml.TaskManager (FAML and XAML builds, .NET and .NET Framework 4.8.1, start and complete their UI)' {
    $tm = Join-Path $root 'samples\Faml.TaskManager'
    & (Join-Path $tm 'Sync-XamlTwin.ps1') -Check
    if ($LASTEXITCODE -ne 0) { return }
    $results = @()
    foreach ($app in 'Faml', 'Xaml') {
        & dotnet build (Join-Path $tm "TaskManager.$app\TaskManager.$app.csproj") -c Release --nologo -v q | Out-Null
        if ($LASTEXITCODE -ne 0) { "TaskManager.$app build failed"; return }
        $tfms = (& dotnet msbuild (Join-Path $tm "TaskManager.$app\TaskManager.$app.csproj") -nologo -getProperty:TargetFrameworks).Trim() -split ';' | Where-Object { $_ }
        foreach ($tfm in $tfms) {
            $exe = Join-Path $tm "TaskManager.$app\bin\Release\$tfm\TaskManager.$app.exe"
            $json = Join-Path ([IO.Path]::GetTempPath()) ("faml-tm-" + [guid]::NewGuid().ToString('N') + '.json')
            $proc = Start-Process $exe -ArgumentList '--startup-probe', $json -PassThru
            if (-not $proc.WaitForExit(120000)) { $proc.Kill(); $global:LASTEXITCODE = 1; "TaskManager.$app ($tfm) did not finish"; return }
            if ($proc.ExitCode -ne 0 -or -not (Test-Path $json)) { $global:LASTEXITCODE = 1; "TaskManager.$app ($tfm) exited $($proc.ExitCode) without metrics"; return }
            $m = Get-Content $json -Raw | ConvertFrom-Json; Remove-Item $json
            $results += "$app/$tfm $([math]::Round($m.ProcessToFirstFrame)) ms"
        }
    }
    $global:LASTEXITCODE = 0
    'first frame: ' + ($results -join ', ')
}
Step 'QuickLook.FAMLViewerChecks (QuickLook 4.5 plugin, sandboxed preview)' {
    $project = Join-Path $root 'tests\QuickLook.FAMLViewerChecks\QuickLook.FAMLViewerChecks.csproj'
    $dir = (& dotnet msbuild $project -nologo -getProperty:QuickLookDir).Trim()
    if (-not $dir -or -not (Test-Path (Join-Path $dir 'QuickLook.Common.dll'))) { $global:LASTEXITCODE = 0; 'skipped: QuickLook 4.5.0 or later is not installed'; return }
    & dotnet build $project -c Release --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { 'QuickLook.FAMLViewerChecks build failed'; return }
    $log = [IO.Path]::GetTempFileName()
    $proc = Start-Process (Join-Path $root 'tests\QuickLook.FAMLViewerChecks\bin\Release\net48\QuickLook.FAMLViewerChecks.exe') -ArgumentList "`"$root`"" -PassThru -Wait -NoNewWindow -RedirectStandardOutput $log
    $text = Get-Content $log; Remove-Item $log
    $global:LASTEXITCODE = $proc.ExitCode
    if ($proc.ExitCode -ne 0) { $text | Where-Object { $_ -like 'FAIL*' } } else { $text | Select-Object -Last 1 }
}
if (-not $SkipPackageCheck) { Step 'Faml.PackageChecks (package; template and ordinary WPF; one SDK at a time)' { pwsh -NoProfile -File (Join-Path $root 'tests\Faml.PackageChecks\check.ps1') } }

Write-Host 'FAML checks:'
$results.GetEnumerator() | ForEach-Object { Write-Host ("  {0,-55} {1}" -f $_.Key, $_.Value) }
if ($env:GITHUB_STEP_SUMMARY) {
    $rows = $results.GetEnumerator() | ForEach-Object {
        $state, $detail = $_.Value -split '\s{2,}', 2
        $icon = switch ($state) { 'PASS' { '✅' } 'SKIP' { '⏭️' } default { '❌' } }
        "| $icon $state | $($_.Key) | $(($detail -replace '\|', '\|').Trim()) |"
    }
    @('## FAML checks', '', '| Result | Check | Detail |', '| --- | --- | --- |') + $rows | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding utf8
}
if ($results.Values | Where-Object { $_.StartsWith('FAIL') }) { exit 1 }

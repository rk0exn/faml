<#
  Generates the XAML build's views from the FAML views, so both builds use exactly the same UI definition:
    TaskManager.Faml\*.faml  ->  TaskManager.Xaml\*.xaml
  The conversion is the Visual Studio extension's XAML-compatible conversion itself (src\Faml.VisualStudio\
  FamlXamlSyntax.cs, compiled here): @xmlns directives, @!Binding(...)! (nested parentheses, quoted values, every
  option), line breaks in literal values (&#10;) and the @@ escape in attribute values are converted exactly as the
  FAML tools read them.
  -Check fails (exit 1) when a .xaml file is missing or out of date instead of writing it.
#>
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'TaskManager.Faml'
$target = Join-Path $PSScriptRoot 'TaskManager.Xaml'
if (-not ('Faml.VisualStudio.FamlXamlSyntax' -as [type])) {
    # With FamlText.cs: the conversion's messages are Japanese or English.
    Add-Type -Path (Join-Path $PSScriptRoot '..\..\src\Faml.VisualStudio\FamlXamlSyntax.cs'), (Join-Path $PSScriptRoot '..\..\src\Faml.Compiler\FamlText.cs')
}
$stale = @()
foreach ($faml in Get-ChildItem $source -Filter *.faml) {
    $text = [Faml.VisualStudio.FamlXamlSyntax]::ToXamlCompatible([IO.File]::ReadAllText($faml.FullName))
    $header = "<!-- Generated from ..\TaskManager.Faml\$($faml.Name) by Sync-XamlTwin.ps1. Do not edit. -->`r`n"
    $text = $header + ($text -replace "`r?`n", "`r`n")
    $path = Join-Path $target ([IO.Path]::ChangeExtension($faml.Name, '.xaml'))
    $current = if (Test-Path $path) { [IO.File]::ReadAllText($path) } else { $null }
    if ($current -ceq $text) { continue }
    if ($Check) { $stale += $path; continue }
    [IO.File]::WriteAllText($path, $text, [Text.UTF8Encoding]::new($true))
    Write-Host "Updated $path"
}
if ($Check -and $stale) { Write-Host "Out of date (run Sync-XamlTwin.ps1): $($stale -join ', ')"; exit 1 }

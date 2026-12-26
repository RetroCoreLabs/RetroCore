<#
.SYNOPSIS
Build the DocFX site for every Nuget package.

.DESCRIPTION
Each Nuget package (RetroCoreLabs.*) has its own self-contained DocFX
configuration in <pkg>/docfx/docfx.json -- no cross-package references,
because every package will eventually be migrated to its own GitHub repo.
This script iterates every package that has a docfx/docfx.json and runs
`docfx build` against it, reporting pass / fail counts.

.PARAMETER Filter
Optional substring filter on package name (e.g. -Filter Chips runs only
Chips.* packages).

.EXAMPLE
pwsh src\eng\scripts\build-docfx-all.ps1
pwsh src\eng\scripts\build-docfx-all.ps1 -Filter Sun3
#>
[CmdletBinding()]
param(
    [string]$Filter = ''
)

$ErrorActionPreference = 'Stop'

$nugetRoot = Resolve-Path -Path (Join-Path $PSScriptRoot '..') | Select-Object -ExpandProperty Path

$candidates = Get-ChildItem -Path $nugetRoot -Directory -Filter 'RetroCoreLabs.*' |
    Where-Object { Test-Path -Path (Join-Path $_.FullName 'docfx\docfx.json') }

if ($Filter -ne '')
{
    $candidates = $candidates | Where-Object { $_.Name -like "*$Filter*" }
}

if ($candidates.Count -eq 0)
{
    Write-Host "No packages matched."
    return
}

Write-Host "Building DocFX for $($candidates.Count) package(s)..."

$results = [ordered]@{}
$ok = 0
$fail = 0
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

foreach ($pkg in $candidates)
{
    Push-Location $pkg.FullName
    try
    {
        $output = & docfx docfx/docfx.json 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -and $output -match 'Build succeeded')
        {
            $results[$pkg.Name] = 'OK'
            $ok++
            Write-Host "  OK    $($pkg.Name)" -ForegroundColor Green
        }
        else
        {
            $errLines = ($output -split "`n" | Select-String -Pattern 'error|fail' -SimpleMatch | Select-Object -First 3) -join ' | '
            $results[$pkg.Name] = "FAIL exit=$LASTEXITCODE :: $errLines"
            $fail++
            Write-Host "  FAIL  $($pkg.Name)" -ForegroundColor Red
        }
    }
    catch
    {
        $results[$pkg.Name] = "EXC $_"
        $fail++
        Write-Host "  EXC   $($pkg.Name) :: $_" -ForegroundColor Red
    }
    finally
    {
        Pop-Location
    }
}

$stopwatch.Stop()
Write-Host ""
Write-Host "=== $ok / $($candidates.Count) builds succeeded ($($stopwatch.Elapsed.TotalSeconds.ToString('F1')) s) ==="

if ($fail -gt 0)
{
    Write-Host ""
    Write-Host "FAILURES:" -ForegroundColor Red
    foreach ($entry in $results.GetEnumerator())
    {
        if ($entry.Value -ne 'OK')
        {
            Write-Host "  $($entry.Key) :: $($entry.Value)"
        }
    }
    exit 1
}

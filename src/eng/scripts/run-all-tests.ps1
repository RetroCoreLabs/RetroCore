#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs -- https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#
# Per-project test runner with built-in hang detection. Runs every
# *.Tests.csproj one at a time, gives each a hard wall-clock budget via
# dotnet's --blame-hang-timeout, and emits visible START / FINISH lines
# to a progress log so an external watcher can detect stalls.
#
# Outputs:
#   $repo\src\eng\scripts\test-progress.log -- one line per START + FINISH
#   $repo\src\eng\scripts\test-results.csv  -- project,status,passed,failed,skipped,duration_sec
#   $repo\src\eng\scripts\test-output\<proj>.log -- per-project stdout (for triage)
#
# Status values:
#   PASS    -- all tests green (dotnet exit 0, "Passed!" in output)
#   FAIL    -- one or more tests red (dotnet exit !=0, "Failed!" in output)
#   HANG    -- dotnet did not return within HangBudget; killed
#   BUILD   -- project failed to compile (build errors)
#   SKIPPED -- not run (e.g. unreachable script error)
#
# Project order: by area of the source tree, the small ones first (Core,
# Commands, Hosting, ...), CPU and Machines late, and the projects known to
# take many minutes last, so failures in cheap projects surface early.
#
# Test data: the tests read RETROCORE_TESTDATA. A shell that was started
# before the variable was set for the user does not have it, and every test
# that needs a data file then reports it as missing. The script takes the
# user's setting in that case and says so in the progress log.
#
# -Only <text> runs just the projects whose short name contains the text.

param(
    [int] $HangBudgetMinutes = 15,
    [string] $Only = ''
)

$ErrorActionPreference = 'Continue'
# This script is in src/eng/scripts; two folders up is src, where every project is.
$srcRoot  = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$out      = Join-Path $PSScriptRoot 'test-output'
$progLog  = Join-Path $PSScriptRoot 'test-progress.log'
$resCsv   = Join-Path $PSScriptRoot 'test-results.csv'

if (-not (Test-Path $out)) { New-Item -ItemType Directory -Path $out -Force | Out-Null }
"started=$(Get-Date -Format o)" | Set-Content -Path $progLog
"project,status,passed,failed,skipped,duration_sec" | Set-Content -Path $resCsv

if (-not $env:RETROCORE_TESTDATA) {
    $userTestData = [Environment]::GetEnvironmentVariable('RETROCORE_TESTDATA', 'User')
    if ($userTestData) {
        $env:RETROCORE_TESTDATA = $userTestData
        Add-Content -Path $progLog -Value "RETROCORE_TESTDATA was not set in this shell; taken from the user's setting: $userTestData"
    } else {
        Add-Content -Path $progLog -Value "RETROCORE_TESTDATA is not set; tests use the TestData folder of the RetroCore data folder."
    }
}

# The areas of the source tree, in the order they are run.
$areaOrder = @('Core','Commands','Hosting','Media','Debugger','Chips','Devices','Buses','UI','tools','tests','CPU','Machines','Apps')

# Projects that take many minutes; they run after everything else, in this order.
$longLast = @('CPU.Intelx86','CPU.MC68K','Machines.Sun3','Machines.Sun4m','Machines.TDV2200','Machines.Dragon','Machines.C128','Desktop')

# Find every test project (named *.Tests.csproj or *Tests.csproj) under src.
$allTests = Get-ChildItem -Path $srcRoot -Recurse -Filter '*Tests.csproj' -File `
    | Where-Object { $_.FullName -notmatch '\\_template\\' } `
    | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } `
    | Where-Object { $_.FullName -notmatch '\\Generators\.Tests\.csproj$' } # ROS-generator tests use a different runner

function Get-ShortName($csprojPath) {
    $base = [IO.Path]::GetFileNameWithoutExtension($csprojPath)
    return $base -replace '^RetroCore\.', '' -replace '\.?Tests$', ''
}

# The first folder under src that the project is in: its area.
function Get-Area($csprojPath) {
    $rel = $csprojPath.Substring($srcRoot.Path.Length).TrimStart('\', '/')
    return ($rel -split '[\\/]')[0]
}

# Index by short name for ordered iteration.
$index = @{}
foreach ($t in $allTests) {
    $short = Get-ShortName $t.FullName
    if ($Only -and ($short -notlike "*$Only*")) { continue }
    $index[$short] = $t.FullName
}

# Build the ordered list: area by area and by name inside an area, the long
# projects held back to the end, then anything in an area not listed above,
# so a new test project still runs.
$held = @{}
foreach ($s in $longLast) { if ($index.ContainsKey($s)) { $held[$s] = $index[$s]; $index.Remove($s) } }
$ordered = @()
foreach ($area in $areaOrder) {
    $names = @($index.Keys | Where-Object { (Get-Area $index[$_]) -eq $area } | Sort-Object)
    foreach ($n in $names) { $ordered += $index[$n]; $index.Remove($n) }
}
foreach ($k in @($index.Keys | Sort-Object)) { $ordered += $index[$k] }
foreach ($s in $longLast) { if ($held.ContainsKey($s)) { $ordered += $held[$s] } }

Add-Content -Path $progLog -Value "discovered=$($ordered.Count) projects"

function Parse-Counts($logContent) {
    # dotnet test minimal/normal verbosity ends with:
    #   "Passed!  - Failed:     0, Passed:    42, Skipped:     0, Total:    42, Duration: 66 ms"
    # or "Failed!  - Failed:     2, Passed:    40, ..."
    $m = [regex]::Match($logContent, 'Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+)')
    if ($m.Success) {
        return @{
            Failed  = [int]$m.Groups[1].Value
            Passed  = [int]$m.Groups[2].Value
            Skipped = [int]$m.Groups[3].Value
        }
    }
    return @{ Failed = -1; Passed = -1; Skipped = -1 }
}

$idx = 0
foreach ($csproj in $ordered) {
    $idx++
    $shortName = Get-ShortName $csproj
    $logPath   = Join-Path $out ("$shortName.log")
    $startIso  = (Get-Date -Format o)
    $startSec  = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

    Add-Content -Path $progLog -Value "[$idx/$($ordered.Count)] START $shortName at $startIso"

    # Project-specific preconditions. Sun-3's SunOS 4.1.1 root image gets
    # written to during boot (superblock / lastlog / utmp / swap), so a
    # second test run on a "dirty" image fails its mount preconditions.
    # Refresh from the read-only master before the suite runs.
    if ($shortName -eq 'Machines.Sun3') {
        # The user's data folder: RETROCORE_HOME, else RetroCore in the documents folder.
        $dataHome = if ($env:RETROCORE_HOME) { $env:RETROCORE_HOME } else { Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RetroCore' }
        $sun3Master = Join-Path $dataHome 'Machines\Sun3\Media\HardDisks\org\HD0.sun360.sunos-4-1-1.img'
        $sun3Working = Join-Path $srcRoot 'Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img'
        if (Test-Path $sun3Master) {
            try {
                Copy-Item -Path $sun3Master -Destination $sun3Working -Force -ErrorAction Stop
                Add-Content -Path $progLog -Value "  [pre] refreshed Sun-3 disk from master"
            } catch {
                Add-Content -Path $progLog -Value "  [pre] WARN: Sun-3 disk refresh failed: $_"
            }
        } else {
            Add-Content -Path $progLog -Value "  [pre] WARN: Sun-3 master not present at $sun3Master -- tests that need the disk will Ignore."
        }
    }

    # Run with a hard hang-timeout; capture stdout+stderr to per-project log.
    # --no-restore + --no-build are tempting but the projects have different
    # ProjectReference graphs and a clean -c Release restore was already done
    # upstream by the editor's first build; dotnet test will re-use it.
    $hangArg = "--blame-hang-timeout"
    $hangVal = "{0}m" -f $HangBudgetMinutes
    # -nodeReuse:false: no build helper processes are left behind after each project.
    $args = @('test', $csproj, '-c', 'Release', '-nodeReuse:false', '--nologo', '--logger', 'console;verbosity=minimal', $hangArg, $hangVal, '--blame-hang-dump-type', 'none')

    $proc = Start-Process -FilePath 'dotnet' -ArgumentList $args `
        -NoNewWindow -PassThru -RedirectStandardOutput $logPath -RedirectStandardError ($logPath + '.err')

    # Hard outer guard: $HangBudgetMinutes + 2 minute slack, in case the
    # built-in --blame-hang-timeout doesn't actually fire (e.g. process hang
    # outside the test runner itself).
    $outerSec = ($HangBudgetMinutes + 2) * 60
    if (-not $proc.WaitForExit($outerSec * 1000)) {
        try { $proc.Kill($true) } catch { }
        $status = 'HANG'
    } else {
        $exit = $proc.ExitCode
        $content = Get-Content -Path $logPath -Raw -ErrorAction SilentlyContinue
        if ($null -eq $content) { $content = '' }

        if ($content -match 'Build FAILED' -or $content -match 'error MSB') {
            $status = 'BUILD'
        } elseif ($content -match 'Passed!' -and $exit -eq 0) {
            $status = 'PASS'
        } elseif ($content -match 'Failed!' -or $exit -ne 0) {
            $status = 'FAIL'
        } else {
            $status = 'UNKNOWN'
        }
    }

    $endIso  = (Get-Date -Format o)
    $endSec  = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $dur     = $endSec - $startSec
    $content = Get-Content -Path $logPath -Raw -ErrorAction SilentlyContinue
    if ($null -eq $content) { $content = '' }
    $counts  = Parse-Counts $content

    Add-Content -Path $progLog -Value "[$idx/$($ordered.Count)] FINISH $shortName status=$status passed=$($counts.Passed) failed=$($counts.Failed) skipped=$($counts.Skipped) duration=${dur}s at $endIso"
    Add-Content -Path $resCsv -Value ("{0},{1},{2},{3},{4},{5}" -f $shortName, $status, $counts.Passed, $counts.Failed, $counts.Skipped, $dur)
}

Add-Content -Path $progLog -Value "finished=$(Get-Date -Format o)"
Write-Host "All projects processed. See $progLog and $resCsv."

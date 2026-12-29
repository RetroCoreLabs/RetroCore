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
# Project order: small/fast first, biggest last. Sun-3 (12 min) and
# CPU.MC68K go at the end so failures in cheap projects surface early.

param(
    [int] $HangBudgetMinutes = 15
)

$ErrorActionPreference = 'Continue'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$nuget    = Join-Path $repoRoot 'Nuget'
$out      = Join-Path $PSScriptRoot 'test-output'
$progLog  = Join-Path $PSScriptRoot 'test-progress.log'
$resCsv   = Join-Path $PSScriptRoot 'test-results.csv'

if (-not (Test-Path $out)) { New-Item -ItemType Directory -Path $out -Force | Out-Null }
"started=$(Get-Date -Format o)" | Set-Content -Path $progLog
"project,status,passed,failed,skipped,duration_sec" | Set-Content -Path $resCsv

# Bucket projects by expected duration so quick wins surface first.
$fast   = @('Abstractions','Common','Diagnostics.Perf','Debugger.Abstractions','SystemBus','Machines.Base.Scheduler','Cli.Core','Cli.Scripting','Cli.Console','Cli.Console.Spectre','Cli.Overlay','Cli.Hosts.Abstractions','Cli.Mcp','Debugger.Symbols','Debugger.Dap.Protocol','Debugger.Dap.Client','Debugger.Dap.Cli','Debugger.Dap.Parity','Transports.Tcp','Transports.Modem','Buses.SCSI','Devices.SCSI')
$chips  = @('Chips.Base','Chips.Apple','Chips.Atari','Chips.Amd','Chips.GeneralInstruments','Chips.Intel','Chips.Intersil','Chips.Mostek','Chips.Motorola','Chips.MOS','Chips.NationalSemi','Chips.Ncr','Chips.Terminal','Chips.ThreeCom','Chips.WesternDigital','Chips.Zilog','Chips.Sun','Adapters.Console.Zilog')
$cpu    = @('CPU.Base','CPU.Intel8080','CPU.MOS6502','CPU.Z80','CPU.MC6809','CPU.RiscV','CPU.PowerPC','CPU.Intelx86','CPU.SPARC','CPU.MC68K')
$cli    = @('Cli.BuiltInCommands','Cli.Hosts','Cli.Hosts.Sdl2','Cli.IntegrationTests')
$dap    = @('Debugger.Dap.Server','Machines.Base')
$machines = @('Machines.CpmZ80','Machines.CPM80','Machines.Generic8080','Machines.Generic68K','Machines.AppleI','Machines.AppleII','Machines.Tiki100','Machines.Dragon','Machines.AtariST','Machines.M68000','Machines.MacClassic','Machines.MacIIci','Machines.Sun2','Machines.Sun4c','Machines.Sun4m','Machines.Sun3')

$orderedSuffixes = $fast + $chips + $cpu + $cli + $dap + $machines

# Find all .Tests.csproj files; map each to its short name.
$allTests = Get-ChildItem -Path $nuget -Recurse -Filter '*.Tests.csproj' -File `
    | Where-Object { $_.FullName -notmatch '\\_template\\' } `
    | Where-Object { $_.FullName -notmatch '\\Generators\.Tests\.csproj$' } # ROS-generator tests use a different runner

function Get-ShortName($csprojPath) {
    $base = [IO.Path]::GetFileNameWithoutExtension($csprojPath)
    return $base -replace '^RetroCoreLabs\.(Emulation|Cli)\.', '' -replace '\.Tests$', ''
}

# Index by short name for ordered iteration.
$index = @{}
foreach ($t in $allTests) { $index[(Get-ShortName $t.FullName)] = $t.FullName }

# Build the ordered list, then append anything we didn't enumerate above
# so a future test project still runs even if I forgot to bucket it.
$ordered = @()
foreach ($s in $orderedSuffixes) { if ($index.ContainsKey($s)) { $ordered += $index[$s]; $index.Remove($s) } }
foreach ($k in $index.Keys) { $ordered += $index[$k] }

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
    # See feedback_always_refresh_sun3_disk_before_test in memory.
    if ($shortName -eq 'Machines.Sun3') {
        # The user's data folder: RETROCORE_HOME, else RetroCore in the documents folder.
        $dataHome = if ($env:RETROCORE_HOME) { $env:RETROCORE_HOME } else { Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RetroCore' }
        $sun3Master = Join-Path $dataHome 'Machines\Sun3\Media\HardDisks\org\HD0.sun360.sunos-4-1-1.img'
        $sun3Working = Join-Path $repoRoot 'src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img'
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
    $args = @('test', $csproj, '-c', 'Release', '--nologo', '--logger', 'console;verbosity=minimal', $hangArg, $hangVal, '--blame-hang-dump-type', 'none')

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

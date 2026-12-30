# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs — https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#
# Generates per-CPU DAP.md from the shared template + per-CPU tail.
#
# Inputs:
#   src/docs/dap-cpu-template.md
#   src/docs/dap-cpu-tails/<CPU_FOLDER>.md
#
# Output:
#   src/CPU/RetroCore.CPU.<CPU_FOLDER>/DAP.md
#
# Usage:
#   pwsh src\eng\scripts\expand-dap-doc.ps1                # regenerate all CPUs
#   pwsh src\eng\scripts\expand-dap-doc.ps1 -Cpu MC68K     # regenerate just one

[CmdletBinding()]
param(
    [string] $Cpu = ''
)

$ErrorActionPreference = 'Stop'

# The repository root, three folders above this script (src/eng/scripts): the paths below start with src.
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\..')
$TemplatePath = Join-Path $RepoRoot 'src\docs\dap-cpu-template.md'
$TailsDir     = Join-Path $RepoRoot 'src\docs\dap-cpu-tails'
$SharedRegisterWatchPath = Join-Path $RepoRoot 'src\docs\dap-cpu-register-watch.md'

# The data breakpoint row of the command table that most CPUs share.
$SharedDataBreakpointRow = '| `dataBreakpointInfo` / `setDataBreakpoints` | ✅ | CPU register watches (`reg:NAME` dataId + optional condition); memory watchpoints where the bus raises access events. See §7.1. |'

if (-not (Test-Path $TemplatePath)) {
    throw "Template not found: $TemplatePath"
}

# Catalogue of CPUs known to support DAP. The CpuFolder is the path segment
# under src/CPU/RetroCore.CPU.<X>/; everything else is metadata
# substituted into the template's {{placeholders}}.
$cpus = @(
    @{
        CpuFolder           = 'Intel8080'
        CpuName             = 'Intel 8080'
        CpuPackage          = 'RetroCore.CPU.Intel8080'
        CpuClass            = 'Cpu8080'
        CpuAccessor         = 'Intel8080'
        MachinePackage      = 'RetroCore.Machines.Generic8080'
        MachineClass        = 'Generic8080Machine'
        CallInstructions    = 'CALL, RST n'
        ReturnInstructions  = 'RET, RETI (Z80-only on the 8080 dispatch)'
        Endianness          = 'little-endian, 16-bit word PC push'
    },
    @{
        CpuFolder           = 'Z80'
        CpuName             = 'Zilog Z80'
        CpuPackage          = 'RetroCore.CPU.Z80'
        CpuClass            = 'CpuZ80'
        CpuAccessor         = 'Z80'
        MachinePackage      = 'RetroCore.Machines.GenericZ80'
        MachineClass        = 'GenericZ80Machine'
        CallInstructions    = 'CALL, RST n'
        ReturnInstructions  = 'RET, RETI, RETN'
        Endianness          = 'little-endian, 16-bit word PC push'
    },
    @{
        CpuFolder           = 'MOS6502'
        CpuName             = 'MOS 6502'
        CpuPackage          = 'RetroCore.CPU.MOS6502'
        CpuClass            = 'CpuMOS6502'
        CpuAccessor         = 'MOS6502'
        MachinePackage      = 'RetroCore.Machines.Generic6502'
        MachineClass        = 'Generic6502Machine'
        CallInstructions    = 'JSR, BRK'
        ReturnInstructions  = 'RTS, RTI'
        Endianness          = 'big-endian, 16-bit word PC push on page-1 stack'
    },
    @{
        CpuFolder           = 'MC6809'
        CpuName             = 'Motorola MC6809'
        CpuPackage          = 'RetroCore.CPU.MC6809'
        CpuClass            = 'CpuMC6809'
        CpuAccessor         = 'MC6809'
        MachinePackage      = 'RetroCore.Machines.Generic6809'
        MachineClass        = 'Generic6809Machine'
        CallInstructions    = 'JSR, BSR, LBSR, SWI, SWI2, SWI3'
        ReturnInstructions  = 'RTS, RTI'
        Endianness          = 'big-endian, 16-bit word PC push to S'
    },
    @{
        CpuFolder           = 'MC68K'
        DataBreakpointRow   = '| `dataBreakpointInfo` / `setDataBreakpoints` | ✅ | Memory watchpoints (physical) **and** CPU register watches (`reg:NAME` dataId + optional condition). See §7.1. |'
        CpuName             = 'Motorola MC68000'
        CpuPackage          = 'RetroCore.CPU.MC68K'
        CpuClass            = 'MC68KCpu'
        CpuAccessor         = 'MC68K'
        MachinePackage      = 'RetroCore.Machines.Generic68K'
        MachineClass        = 'Generic68KMachine'
        CallInstructions    = 'JSR, BSR.B/W/L, TRAP #n, A-line, F-line'
        ReturnInstructions  = 'RTS, RTE, RTR, RTD'
        Endianness          = 'big-endian, 32-bit longword PC push'
    }
)

if ($Cpu -ne '') {
    $cpus = @($cpus | Where-Object { $_.CpuFolder -eq $Cpu })
    if ($cpus.Count -eq 0) { throw "Unknown CPU '$Cpu'. Known: Intel8080, Z80, MOS6502, MC6809, MC68K." }
}

$template = Get-Content -Path $TemplatePath -Raw

foreach ($entry in $cpus) {
    $folder = $entry.CpuFolder
    $tailPath = Join-Path $TailsDir "$folder.md"
    if (-not (Test-Path $tailPath)) {
        Write-Warning "Missing tail file for ${folder}: $tailPath — skipping."
        continue
    }
    $tail = Get-Content -Path $tailPath -Raw

    # Count integration tests by counting [Test] attributes in the DapIntegration folder.
    $cpuRoot = Join-Path $RepoRoot ("src\CPU\" + $entry.CpuPackage)
    $dapTestsDir = Join-Path $cpuRoot 'tests\DapIntegration'
    $testCount = 0
    if (Test-Path $dapTestsDir) {
        $matches = Select-String -Path (Join-Path $dapTestsDir '*.cs') -Pattern '^\s*\[Test\]' -ErrorAction SilentlyContinue
        if ($matches) { $testCount = $matches.Count }
    }

    # Plain .Replace() for every placeholder — PowerShell's -replace treats
    # both sides as regex (with $1/$2 escapes etc) which mangles values that
    # contain backslashes or dollar signs. .Replace() is literal.
    $body = $template
    $body = $body.Replace('{{CPU_NAME}}',            $entry.CpuName)
    $body = $body.Replace('{{CPU_PACKAGE}}',         $entry.CpuPackage)
    $body = $body.Replace('{{CPU_FOLDER}}',          $entry.CpuFolder)
    $body = $body.Replace('{{CPU_CLASS}}',           $entry.CpuClass)
    $body = $body.Replace('{{CPU_ACCESSOR}}',        $entry.CpuAccessor)
    $body = $body.Replace('{{MACHINE_PACKAGE}}',     $entry.MachinePackage)
    $body = $body.Replace('{{MACHINE_CLASS}}',       $entry.MachineClass)
    $body = $body.Replace('{{CALL_INSTRUCTIONS}}',   $entry.CallInstructions)
    $body = $body.Replace('{{RETURN_INSTRUCTIONS}}', $entry.ReturnInstructions)
    $body = $body.Replace('{{ENDIANNESS}}',          $entry.Endianness)
    $body = $body.Replace('{{TEST_COUNT}}',          $testCount.ToString())

    # The row of the command table for data breakpoints: one shared text, unless the CPU's
    # catalogue entry gives its own (DataBreakpointRow).
    $dataRow = if ($entry.ContainsKey('DataBreakpointRow')) { $entry.DataBreakpointRow } else { $SharedDataBreakpointRow }
    $body = $body.Replace('{{DATA_BREAKPOINT_ROW}}', $dataRow)

    # Section 7.1, register watches: the CPU's own text when it has a file for it, else the shared one.
    $ownWatchPath = Join-Path $TailsDir "$folder.register-watch.md"
    $watchPath = if (Test-Path $ownWatchPath) { $ownWatchPath } else { $SharedRegisterWatchPath }
    $body = $body.Replace('{{REGISTER_WATCH}}', (Get-Content -Path $watchPath -Raw).TrimEnd())

    # Strip the template header comment block (the developer-facing notes about
    # placeholders) from the rendered output — the rendered DAP.md is for
    # consumers, not template editors.
    $body = [System.Text.RegularExpressions.Regex]::Replace(
        $body, '^<!--.*?-->\s*', '', [System.Text.RegularExpressions.RegexOptions]::Singleline)

    # Append the tail body (replaces the {{TAIL}} placeholder).
    $body = $body.Replace('{{TAIL}}', $tail.TrimEnd())

    # Add a generation banner so a reader who finds the file out-of-context
    # knows where the source of truth is.
    $banner = "<!-- AUTO-GENERATED: edit src/docs/dap-cpu-template.md and src/docs/dap-cpu-tails/$($entry.CpuFolder).md, then re-run pwsh src/eng/scripts/expand-dap-doc.ps1 -->`r`n"
    $body = $banner + $body

    $outPath = Join-Path $cpuRoot 'DAP.md'
    if (-not (Test-Path $cpuRoot)) {
        Write-Warning "CPU folder missing: $cpuRoot — skipping $folder."
        continue
    }

    Set-Content -Path $outPath -Value $body -Encoding UTF8
    Write-Host ("Wrote {0} ({1} test(s))" -f $outPath, $testCount) -ForegroundColor Green
}

Write-Host ''
Write-Host 'Done.' -ForegroundColor Cyan
Write-Host 'Re-run after any change to:'
Write-Host '  - src/docs/dap-cpu-template.md'
Write-Host '  - src/docs/dap-cpu-tails/*.md'
Write-Host '  - any CPU''s tests/DapIntegration/*.cs (test count is auto-detected)'

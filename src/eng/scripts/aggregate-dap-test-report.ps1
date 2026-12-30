# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs — https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#
# Re-runs every CPU's DAP integration tests and stitches the per-fixture
# Markdown reports (emitted by DapTestReporter) into a single aggregate
# at src/docs/DAP_Integration_Test_Report.md.
#
# Usage:
#   pwsh src\eng\scripts\aggregate-dap-test-report.ps1            # run tests + aggregate
#   pwsh src\eng\scripts\aggregate-dap-test-report.ps1 -NoTest    # aggregate from existing reports only
#   pwsh src\eng\scripts\aggregate-dap-test-report.ps1 -Open      # open the result when done

[CmdletBinding()]
param(
    [switch] $NoTest,
    [switch] $Open
)

$ErrorActionPreference = 'Stop'

# The repository root, three folders above this script (src/eng/scripts): the paths below start with src/.
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..\..')
Push-Location $RepoRoot

try {
    # Per-CPU test projects. Order here defines section order in the aggregate.
    $cpus = @(
        @{ Name = 'Intel 8080';        Csproj = 'src/CPU/RetroCore.CPU.Intel8080/tests/RetroCore.CPU.Intel8080.Tests.csproj';   Anchor = 'intel-8080-dap-integration-tests' }
        @{ Name = 'Zilog Z80';         Csproj = 'src/CPU/RetroCore.CPU.Z80/tests/RetroCore.CPU.Z80.Tests.csproj';             Anchor = 'zilog-z80-dap-integration-tests' }
        @{ Name = 'MOS 6502';          Csproj = 'src/CPU/RetroCore.CPU.MOS6502/tests/RetroCore.CPU.MOS6502.Tests.csproj';     Anchor = 'mos-6502-dap-integration-tests' }
        @{ Name = 'Motorola MC6809';   Csproj = 'src/CPU/RetroCore.CPU.MC6809/tests/RetroCore.CPU.MC6809.Tests.csproj';       Anchor = 'motorola-mc6809-dap-integration-tests' }
        @{ Name = 'Motorola MC68000';  Csproj = 'src/CPU/RetroCore.CPU.MC68K/tests/RetroCore.CPU.MC68K.Tests.csproj';         Anchor = 'motorola-mc68000-dap-integration-tests' }
    )

    if (-not $NoTest) {
        Write-Host "── Running DAP integration tests in parallel across $($cpus.Count) CPU(s) ──" -ForegroundColor Cyan

        # Launch every CPU's test run in parallel via background jobs.
        # Each Start-Job is its own .NET process so dotnet test sees no
        # cross-fixture interference. We block on Wait-Job and report the
        # outcomes in registration order so the output stays readable.
        $jobs = @()
        foreach ($cpu in $cpus) {
            $proj = $cpu.Csproj
            if (-not (Test-Path $proj)) {
                Write-Warning "Missing csproj: $proj — skipping $($cpu.Name)."
                continue
            }
            $absProj = (Resolve-Path $proj).Path
            $repo = $RepoRoot.ToString()
            $name = $cpu.Name
            $job = Start-Job -Name "dap-$($name -replace ' ', '_')" -ScriptBlock {
                param($projPath, $cpuName, $repoRoot)
                Set-Location $repoRoot
                $output = & dotnet test $projPath --filter 'Category=DapIntegration' --nologo -nodeReuse:false 2>&1
                @{
                    CpuName = $cpuName
                    ExitCode = $LASTEXITCODE
                    Output = ($output -join "`n")
                }
            } -ArgumentList $absProj, $name, $repo
            $jobs += @{ Cpu = $cpu; Job = $job }
        }

        # Wait for all jobs to finish, then drain results in launch order.
        $null = Wait-Job -Job ($jobs | ForEach-Object { $_.Job })
        foreach ($entry in $jobs) {
            $r = Receive-Job -Job $entry.Job
            Remove-Job -Job $entry.Job -Force
            Write-Host "  $($entry.Cpu.Name)... " -NoNewline -ForegroundColor Gray
            if ($r.ExitCode -eq 0) {
                Write-Host 'OK' -ForegroundColor Green
            } else {
                Write-Host "FAILED (exit $($r.ExitCode)) — aggregate will still include any partial report" -ForegroundColor Yellow
            }
        }
    } else {
        Write-Host "── Skipping test runs (-NoTest); aggregating existing reports only ──" -ForegroundColor DarkGray
    }

    # Locate each fixture's report (any matching build configuration / TFM).
    $reportFiles = @()
    foreach ($cpu in $cpus) {
        $testsDir = Split-Path -Parent $cpu.Csproj
        $found = Get-ChildItem -Path (Join-Path $testsDir 'bin') -Recurse -Filter 'DapTestReport.md' -ErrorAction SilentlyContinue |
                 Sort-Object LastWriteTime -Descending |
                 Select-Object -First 1
        if ($null -eq $found) {
            Write-Warning "No DapTestReport.md found under $testsDir/bin — $($cpu.Name) will be missing from the aggregate."
            continue
        }
        $reportFiles += [pscustomobject]@{
            Name = $cpu.Name
            Anchor = $cpu.Anchor
            Path = $found.FullName
            LastWriteTime = $found.LastWriteTime
        }
    }

    if ($reportFiles.Count -eq 0) {
        throw "No per-fixture reports found anywhere; nothing to aggregate."
    }

    $outFile = Join-Path $RepoRoot 'src/docs/DAP_Integration_Test_Report.md'
    $outDir = Split-Path -Parent $outFile
    if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

    Write-Host "── Writing aggregate to $outFile ──" -ForegroundColor Cyan

    # Collect environment + per-fixture test counts. Parse each fixture's
    # report file for '## ' H2 headings (each one = one test) so the
    # summary stays accurate even if test counts change.
    $totalTests = 0
    $fixtureTestCounts = @{}
    foreach ($r in $reportFiles) {
        $count = (Select-String -Path $r.Path -Pattern '^##\s' -CaseSensitive).Count
        $fixtureTestCounts[$r.Anchor] = $count
        $totalTests += $count
    }

    $dotnetVersion = (dotnet --version 2>&1) -join ' '
    $osDescription = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
    $buildConfig = if ($NoTest) { 'unchanged from previous run' } else { 'Debug' }

    $sb = [System.Text.StringBuilder]::new(64 * 1024)
    $null = $sb.AppendLine('# RetroCore — DAP Integration Test Reports')
    $null = $sb.AppendLine()
    $null = $sb.AppendLine('> Auto-aggregated by `src/eng/scripts/aggregate-dap-test-report.ps1`. Each section is the per-fixture report emitted by `DapTestReporter` during NUnit execution. Re-run the script after any test change to regenerate.')
    $null = $sb.AppendLine()

    # Summary block — pulls per-fixture counts from H2 headings in each
    # per-fixture report so the totals never drift from the underlying data.
    $null = $sb.AppendLine('## Summary')
    $null = $sb.AppendLine()
    $null = $sb.AppendLine("- **Total tests across $($reportFiles.Count) fixture(s):** $totalTests")
    $null = $sb.AppendLine("- **Generated:** $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')")
    $null = $sb.AppendLine("- **.NET SDK:** $dotnetVersion")
    # The framework is the name of the folder the test run wrote its report into
    # (tests/bin/<configuration>/<framework>/DapTestReport.md), not a fixed text.
    $targetFramework = if ($reportFiles.Count -gt 0) { Split-Path -Leaf (Split-Path -Parent $reportFiles[0].Path) } else { 'unknown' }
    $null = $sb.AppendLine("- **Target framework:** $targetFramework")
    $null = $sb.AppendLine("- **Build configuration:** $buildConfig")
    $null = $sb.AppendLine("- **OS:** $osDescription")
    $null = $sb.AppendLine()
    $null = $sb.AppendLine('## Index')
    $null = $sb.AppendLine()
    foreach ($r in $reportFiles) {
        $count = $fixtureTestCounts[$r.Anchor]
        $null = $sb.AppendLine("- [$($r.Name)](#$($r.Anchor)) — **$count test(s)**  *(updated $($r.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')))*")
    }
    $null = $sb.AppendLine()

    # Frame quadruple — embedded inline so a future reader who only sees
    # the aggregate report still has the field-meaning contract handy
    # without clicking through to src/docs/adr/0002-dap-frame-semantics.md.
    $null = $sb.AppendLine('## Frame Quadruple Contract')
    $null = $sb.AppendLine()
    $null = $sb.AppendLine('Every DAP-renderable frame in this report is formally defined by **four** PC values. Each surface in the tests below reads from exactly one of these — picking the wrong one is the bug class the tests pin against. The full ADR lives at [`src/docs/adr/0002-dap-frame-semantics.md`](ADR/0002-dap-frame-semantics.md).')
    $null = $sb.AppendLine()
    $null = $sb.AppendLine('| Field | Meaning | Read by |')
    $null = $sb.AppendLine('|---|---|---|')
    $null = $sb.AppendLine('| `callSitePc` | PC of the CALL/JSR/RST/BSR/BL opcode that created this frame''s parent-side activation. Recorded by `tracker.OnCall` as `callerPc`. | Frame `Name` and `InstructionPointerReference` for frames `i > 0`. IDE source-view cursor. |')
    $null = $sb.AppendLine('| `returnPc` | PC the silicon will resume at when this frame''s RET/RTS executes. Recorded by `tracker.OnCall` as `returnPc`. | Step-out target (one-shot BP at deepest frame''s `returnPc`). **Never** populates `Name`. |')
    $null = $sb.AppendLine('| `currentPc` | The CPU''s live PC right now (= `cpu.CpuRegisters.PC`). | Frame `Name` and `InstructionPointerReference` for frame 0 (innermost) only. |')
    $null = $sb.AppendLine('| `symbolPc` | The symbol-table address whose name the formatter renders — derived from `callSitePc` (or `currentPc` for frame 0) via `ISymbolProvider.TryResolveAddress` (nearest-preceding lookup). | Formatter — renders as `SYMBOL`, `SYMBOL+0xN`, or `0xPC` (hex fallback). |')
    $null = $sb.AppendLine()
    $null = $sb.AppendLine('Frame ordering is **innermost-first** in every surface (DAP `stackTrace` response, the per-step `Call stack:` blocks below, the IDE call-stack panel). The tracker stores frames shallowest-first; the surface flip happens at the rendering boundary.')
    $null = $sb.AppendLine()
    foreach ($r in $reportFiles) {
        $null = $sb.AppendLine()
        $null = $sb.AppendLine('---')
        $null = $sb.AppendLine()
        $content = Get-Content -Path $r.Path -Raw
        # Strip the trailing '---' that DapTestReporter.EndTest emits after
        # the LAST test in the fixture — otherwise the aggregator would
        # emit two '---' separators in a row between fixtures.
        $content = [System.Text.RegularExpressions.Regex]::Replace($content, '\s*---\s*$', "`n", [System.Text.RegularExpressions.RegexOptions]::Singleline)
        $null = $sb.Append($content)
        if (-not $sb.ToString().EndsWith("`n")) { $null = $sb.AppendLine() }
    }

    Set-Content -Path $outFile -Value $sb.ToString() -Encoding UTF8 -NoNewline
    $lines = (Get-Content $outFile).Count
    Write-Host "  $lines lines written." -ForegroundColor Green
    Write-Host ''
    Write-Host "Aggregate: $outFile" -ForegroundColor White
    foreach ($r in $reportFiles) {
        Write-Host "  · $($r.Name): $($r.Path)" -ForegroundColor DarkGray
    }

    if ($Open) {
        Start-Process $outFile
    }
}
finally {
    Pop-Location
}

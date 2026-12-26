# download-test-data.ps1
# Downloads MC68K single-step test data from SingleStepTests/680x0 GitHub repo
# Target: F:\AI-DEV\RetroCore\Emulated.Tests\test_data\68000\v1\

$BaseUrl = "https://raw.githubusercontent.com/SingleStepTests/680x0/main/68000/v1/"
$DestDir = "F:\AI-DEV\RetroCore\Emulated.Tests\test_data\68000\v1"

# All available test files from the repo
$Files = @(
    "ABCD.json.gz",
    "ADD.b.json.gz", "ADD.l.json.gz", "ADD.w.json.gz",
    "ADDA.l.json.gz", "ADDA.w.json.gz",
    "ADDX.b.json.gz", "ADDX.l.json.gz", "ADDX.w.json.gz",
    "AND.b.json.gz", "AND.l.json.gz", "AND.w.json.gz",
    "ANDItoCCR.json.gz", "ANDItoSR.json.gz",
    "ASL.b.json.gz", "ASL.l.json.gz", "ASL.w.json.gz",
    "ASR.b.json.gz", "ASR.l.json.gz", "ASR.w.json.gz",
    "BCHG.json.gz", "BCLR.json.gz", "BSET.json.gz",
    "BSR.json.gz", "BTST.json.gz", "Bcc.json.gz",
    "CHK.json.gz",
    "CLR.b.json.gz", "CLR.l.json.gz", "CLR.w.json.gz",
    "CMP.b.json.gz", "CMP.l.json.gz", "CMP.w.json.gz",
    "CMPA.l.json.gz", "CMPA.w.json.gz",
    "DBcc.json.gz",
    "DIVS.json.gz", "DIVU.json.gz",
    "EOR.b.json.gz", "EOR.l.json.gz", "EOR.w.json.gz",
    "EORItoCCR.json.gz", "EORItoSR.json.gz",
    "EXG.json.gz", "EXT.l.json.gz", "EXT.w.json.gz",
    "JMP.json.gz", "JSR.json.gz",
    "LEA.json.gz", "LINK.json.gz",
    "LSL.b.json.gz", "LSL.l.json.gz", "LSL.w.json.gz",
    "LSR.b.json.gz", "LSR.l.json.gz", "LSR.w.json.gz",
    "MOVE.b.json.gz", "MOVE.l.json.gz", "MOVE.q.json.gz", "MOVE.w.json.gz",
    "MOVEA.l.json.gz", "MOVEA.w.json.gz",
    "MOVEM.l.json.gz", "MOVEM.w.json.gz",
    "MOVEP.l.json.gz", "MOVEP.w.json.gz",
    "MOVEfromSR.json.gz", "MOVEfromUSP.json.gz",
    "MOVEtoCCR.json.gz", "MOVEtoSR.json.gz", "MOVEtoUSP.json.gz",
    "MULS.json.gz", "MULU.json.gz",
    "NBCD.json.gz",
    "NEG.b.json.gz", "NEG.l.json.gz", "NEG.w.json.gz",
    "NEGX.b.json.gz", "NEGX.l.json.gz", "NEGX.w.json.gz",
    "NOP.json.gz",
    "NOT.b.json.gz", "NOT.l.json.gz", "NOT.w.json.gz",
    "OR.b.json.gz", "OR.l.json.gz", "OR.w.json.gz",
    "ORItoCCR.json.gz", "ORItoSR.json.gz",
    "PEA.json.gz",
    "RESET.json.gz",
    "ROL.b.json.gz", "ROL.l.json.gz", "ROL.w.json.gz",
    "ROR.b.json.gz", "ROR.l.json.gz", "ROR.w.json.gz",
    "ROXL.b.json.gz", "ROXL.l.json.gz", "ROXL.w.json.gz",
    "ROXR.b.json.gz", "ROXR.l.json.gz", "ROXR.w.json.gz",
    "RTE.json.gz", "RTR.json.gz", "RTS.json.gz",
    "SBCD.json.gz",
    "SUB.b.json.gz", "SUB.l.json.gz", "SUB.w.json.gz",
    "SUBA.l.json.gz", "SUBA.w.json.gz",
    "SUBX.b.json.gz", "SUBX.l.json.gz", "SUBX.w.json.gz",
    "SWAP.json.gz",
    "Scc.json.gz",
    "TAS.json.gz"
)

# Create destination directory if needed
if (-not (Test-Path $DestDir)) {
    New-Item -ItemType Directory -Path $DestDir -Force | Out-Null
    Write-Host "Created directory: $DestDir"
}

$total = $Files.Count
$downloaded = 0
$skipped = 0
$failed = 0

Write-Host "Downloading $total test data files to $DestDir ..."
Write-Host ""

for ($i = 0; $i -lt $Files.Count; $i++) {
    $file = $Files[$i]
    $dest = Join-Path $DestDir $file
    $url = $BaseUrl + $file

    if (Test-Path $dest) {
        $skipped++
        Write-Host "  [$($i+1)/$total] SKIP (exists): $file"
        continue
    }

    try {
        $progressPct = [math]::Round(($i / $total) * 100)
        Write-Progress -Activity "Downloading test data" -Status "$file" -PercentComplete $progressPct
        Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -ErrorAction Stop
        $size = (Get-Item $dest).Length
        $sizeKB = [math]::Round($size / 1024, 1)
        $downloaded++
        Write-Host "  [$($i+1)/$total] OK ($($sizeKB) KB): $file"
    }
    catch {
        $failed++
        Write-Host "  [$($i+1)/$total] FAILED: $file - $($_.Exception.Message)" -ForegroundColor Red
    }
}

Write-Progress -Activity "Downloading test data" -Completed

Write-Host ""
Write-Host "===== SUMMARY ====="
Write-Host "  Total:      $total"
Write-Host "  Downloaded: $downloaded"
Write-Host "  Skipped:    $skipped (already existed)"
Write-Host "  Failed:     $failed"

if ($failed -gt 0) {
    Write-Host ""
    Write-Host "WARNING: $failed files failed to download!" -ForegroundColor Red
    exit 1
}

Write-Host ""
Write-Host "All done!" -ForegroundColor Green

# download-test-data.ps1
# Downloads MC68K single-step test data from SingleStepTests/680x0 GitHub repo
# (about 0.2 GB in all).
# Target: <data folder>\TestData\SingleStep68000 in the RetroCore data folder,
# which is where the tests read the files. The data folder is found by the same
# rule the programs and the tests use: the folder the environment variable
# RETROCORE_HOME names; else the folder the pointer file data-root.json in the
# RetroCore folder of your own user folder names; else that RetroCore folder itself.
# When the environment variable RETROCORE_TESTDATA is set, the folder it names
# takes the place of <data folder>\TestData: the files go to
# <that folder>\SingleStep68000, where the tests then read them. It must be a
# full path.
#
# The tests fetch a missing file by themselves on their first run; this script
# is for fetching the whole set in one go.

$BaseUrl = "https://raw.githubusercontent.com/SingleStepTests/680x0/main/68000/v1/"

# Finds the RetroCore data folder by the one rule the programs and the tests
# follow (RetroCorePaths.ResolveUserDataRoot): RETROCORE_HOME, else the pointer
# file data-root.json in the RetroCore folder of the user's own folder, else
# that folder itself. A pointer file that cannot be read stops the script.
function Get-RetroCoreDataFolder {
    if (-not [string]::IsNullOrWhiteSpace($env:RETROCORE_HOME)) {
        return $env:RETROCORE_HOME.Trim().Trim('"').Trim()
    }
    $fixed = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)) "RetroCore"
    $pointer = Join-Path $fixed "data-root.json"
    if (Test-Path -LiteralPath $pointer) {
        $root = (Get-Content -LiteralPath $pointer -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop).dataRoot
        if ([string]::IsNullOrWhiteSpace($root)) {
            throw "The RetroCore pointer file $pointer names no data folder."
        }
        return $root
    }
    return $fixed
}

# Finds the folder of the test data files by the one rule the tests and the
# copy program follow (RetroCorePaths.GetTestDataRoot): the folder the
# environment variable RETROCORE_TESTDATA names, when it is set (it must be a
# full path); else TestData in the RetroCore data folder.
function Get-RetroCoreTestDataFolder {
    if (-not [string]::IsNullOrWhiteSpace($env:RETROCORE_TESTDATA)) {
        $folder = $env:RETROCORE_TESTDATA.Trim().Trim('"').Trim()
        if ($folder.Length -gt 0) {
            # A full path: a drive letter and a folder, or a network share, on
            # Windows; a path from / elsewhere. Written out here because Windows
            # PowerShell 5 has no Path.IsPathFullyQualified.
            $onWindows = [System.IO.Path]::DirectorySeparatorChar -eq '\'
            $full = if ($onWindows) { $folder -match '^([A-Za-z]:[\\/]|[\\/]{2})' } else { $folder.StartsWith('/') }
            if (-not $full) {
                throw "The environment variable RETROCORE_TESTDATA must name the folder of the test data files by its full path; it is set to '$($env:RETROCORE_TESTDATA)'."
            }
            return $folder
        }
    }
    return Join-Path (Get-RetroCoreDataFolder) "TestData"
}

$DestDir = Join-Path (Get-RetroCoreTestDataFolder) "SingleStep68000"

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

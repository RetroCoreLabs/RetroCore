<#
.SYNOPSIS
    Download the conformance test corpora for the MOS 6502 / WDC 65C02 CPU package.

.DESCRIPTION
    Two independent corpora are fetched on demand into the RetroCore data
    folder, where the tests read them (these files are large and are not kept
    in the source code):

      <data folder>/TestData/SingleStep6502    NMOS 6502 vectors   (about 1.1 GB)
      <data folder>/TestData/SingleStep65C02   WDC 65C02 vectors   (about 1.0 GB)
      <data folder>/TestData/Klaus6502         the two Klaus Dormann programs

    The data folder is found by the same rule the programs and the tests use:
    the folder the environment variable RETROCORE_HOME names; else the folder
    the pointer file data-root.json in the RetroCore folder of your own user
    folder names; else that RetroCore folder itself.

    When the environment variable RETROCORE_TESTDATA is set, the folder it
    names takes the place of <data folder>/TestData: the three folders above
    are made in it, where the tests then read them. It must be a full path.

    The sources:

      SingleStepTests (Tom Harte) per-opcode JSON vectors
        6502     -> https://github.com/SingleStepTests/65x02  (6502/v1/*.json)      [NMOS]
        wdc65c02 -> https://github.com/SingleStepTests/65x02  (wdc65c02/v1/*.json)  [CMOS 65C02]

      Klaus Dormann functional-test binaries
        klaus    -> https://github.com/Klaus2m5/6502_65C02_functional_tests/bin/
                    6502_functional_test.bin        (NMOS sanity)
                    65C02_extended_opcodes_test.bin (CMOS extended opcodes)

    For SingleStepTests the GitHub "contents" API lists the directory (one
    request) and each file's download_url is fetched raw (no rate limit on raw).

.PARAMETER Cpu
    Which corpus to download: 6502, wdc65c02, klaus, or All. Default: All.

.PARAMETER Filter
    Optional wildcard on the opcode file name for the SingleStepTests corpora
    (e.g. "8*" for 0x80-0x8F). When omitted, every file is fetched. Does not
    affect the Klaus binaries.

.PARAMETER Subset
    Only download a curated, representative subset of opcodes (loads/stores,
    ALU, branches, BIT, ADC/SBC incl. decimal, BRK, and the 65C02-specific
    89/BIT-imm). Lets you run + report real numbers without pulling all 256
    files * 10000 tests. Ignored when -Filter is supplied.

.PARAMETER Force
    Re-download files that already exist locally (default: skip existing).

.EXAMPLE
    pwsh tests/SingleStep/download-testdata.ps1 -Cpu wdc65c02 -Subset

.EXAMPLE
    pwsh tests/SingleStep/download-testdata.ps1 -Cpu klaus
#>
[CmdletBinding()]
param(
    [ValidateSet("6502", "wdc65c02", "klaus", "All")]
    [string]$Cpu = "All",

    [string]$Filter = "",

    [switch]$Subset,

    [switch]$Force
)

$ErrorActionPreference = "Stop"
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

# Map each SingleStepTests CPU id to its GitHub repo + source directory, and to
# the folder name of its data set under TestData in the RetroCore data folder.
$corpora = @{
    "6502"     = @{ Repo = "SingleStepTests/65x02"; Path = "6502/v1";     Area = "SingleStep6502" }
    "wdc65c02" = @{ Repo = "SingleStepTests/65x02"; Path = "wdc65c02/v1"; Area = "SingleStep65C02" }
}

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
        $root = (Get-Content -LiteralPath $pointer -Raw | ConvertFrom-Json).dataRoot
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

# Curated representative subset (file stems, lower-case hex). Covers loads,
# stores, transfers, ALU, shifts, branches, BIT (zp/abs + the 65C02 #imm 0x89),
# ADC/SBC (binary + decimal-mode exercised inside the vectors), and BRK.
$subsetStems = @(
    "00",  # BRK
    "08","28","48","68",            # PHP PLP PHA PLA
    "18","38","58","78","b8","d8","f8", # CLC SEC CLI SEI CLV CLD SED
    "a9","a5","ad","b1",            # LDA imm/zp/abs/(zp),Y
    "a2","a0",                       # LDX imm, LDY imm
    "85","8d","99","91",            # STA zp/abs/abs,Y/(zp),Y
    "aa","a8","8a","98","ba","9a",  # TAX TAY TXA TYA TSX TXS
    "e8","c8","ca","88",            # INX INY DEX DEY
    "69","65","6d",                 # ADC imm/zp/abs (exercises decimal mode)
    "e9","e5","ed",                 # SBC imm/zp/abs (exercises decimal mode)
    "29","09","49",                 # AND ORA EOR imm
    "c9","e0","c0",                 # CMP CPX CPY imm
    "24","2c",                       # BIT zp / BIT abs
    "89",                            # BIT #imm  (65C02-only — the bug opcode)
    "0a","4a","2a","6a",            # ASL LSR ROL ROR accumulator
    "e6","c6","ee","ce",            # INC/DEC zp/abs
    "4c","6c","20","60","40",       # JMP abs/JMP (ind)/JSR/RTS/RTI
    "10","30","50","70","90","b0","d0","f0", # branches
    "ea"                             # NOP
)

function Get-CpuList {
    param([string]$Selector)
    if ($Selector -eq "All") { return @("6502", "wdc65c02", "klaus") }
    return @($Selector)
}

function Download-SingleStep {
    param([string]$CpuId)

    $info = $corpora[$CpuId]
    $repo = $info.Repo
    $srcPath = $info.Path
    $destDir = Join-Path (Get-RetroCoreTestDataFolder) $info.Area

    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    }

    $apiUrl = "https://api.github.com/repos/$repo/contents/$srcPath"
    Write-Host "[$CpuId] Listing $repo/$srcPath ..." -ForegroundColor Cyan

    $headers = @{ "User-Agent" = "RetroCore-6502-Downloader"; "Accept" = "application/vnd.github+json" }
    if ($env:GITHUB_TOKEN) { $headers["Authorization"] = "Bearer $($env:GITHUB_TOKEN)" }

    $listing = Invoke-RestMethod -Uri $apiUrl -Headers $headers

    # Build the set of stems we want. Precedence: explicit -Filter wins,
    # else -Subset uses the curated list, else everything.
    $files = @()
    foreach ($entry in $listing) {
        if ($entry.type -ne "file") { continue }
        if (-not ($entry.name -like "*.json")) { continue }
        $stem = [System.IO.Path]::GetFileNameWithoutExtension($entry.name).ToLowerInvariant()

        if ($Filter -ne "") {
            if ($entry.name -like $Filter) { $files += $entry }
        }
        elseif ($Subset) {
            if ($subsetStems -contains $stem) { $files += $entry }
        }
        else {
            $files += $entry
        }
    }

    if ($files.Count -eq 0) {
        Write-Warning "[$CpuId] No files matched (Filter='$Filter' Subset=$Subset) in $repo/$srcPath."
        return
    }

    Write-Host "[$CpuId] $($files.Count) file(s) to consider -> $destDir" -ForegroundColor Cyan
    $downloaded = 0
    $skipped = 0
    foreach ($file in $files) {
        $destPath = Join-Path $destDir $file.name
        if ((Test-Path $destPath) -and (-not $Force)) { $skipped++; continue }
        Write-Host "  GET $($file.name) ($([math]::Round($file.size / 1KB, 1)) KB)"
        Invoke-WebRequest -Uri $file.download_url -OutFile $destPath -Headers @{ "User-Agent" = "RetroCore-6502-Downloader" }
        $downloaded++
    }
    Write-Host "[$CpuId] Done. downloaded=$downloaded skipped=$skipped total=$($files.Count)" -ForegroundColor Green
}

function Download-Klaus {
    $destDir = Join-Path (Get-RetroCoreTestDataFolder) "Klaus6502"
    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    }

    # Raw binaries straight from the repo's bin_files/ folder (full 64K images).
    $base = "https://raw.githubusercontent.com/Klaus2m5/6502_65C02_functional_tests/master/bin_files"
    $bins = @("6502_functional_test.bin", "65C02_extended_opcodes_test.bin")

    Write-Host "[klaus] Fetching functional-test binaries -> $destDir" -ForegroundColor Cyan
    $downloaded = 0
    $skipped = 0
    foreach ($bin in $bins) {
        $destPath = Join-Path $destDir $bin
        if ((Test-Path $destPath) -and (-not $Force)) { $skipped++; continue }
        Write-Host "  GET $bin"
        Invoke-WebRequest -Uri "$base/$bin" -OutFile $destPath -Headers @{ "User-Agent" = "RetroCore-6502-Downloader" }
        $downloaded++
    }
    Write-Host "[klaus] Done. downloaded=$downloaded skipped=$skipped total=$($bins.Count)" -ForegroundColor Green
}

foreach ($id in (Get-CpuList $Cpu)) {
    if ($id -eq "klaus") { Download-Klaus }
    else { Download-SingleStep -CpuId $id }
}

Write-Host "All requested corpora processed." -ForegroundColor Green

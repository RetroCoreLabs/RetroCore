<#
.SYNOPSIS
    Download the SingleStepTests MOO conformance corpus for the Intel x86 CPU
    package (80286 and/or 80386).

.DESCRIPTION
    Fetches the per-opcode MOO test files from the SingleStepTests GitHub repos
    into tests/SingleStep/data/<cpu>/. The files are large and are git-ignored;
    they are downloaded on demand, exactly like the legacy 8088 corpus.

      80286 -> https://github.com/SingleStepTests/80286  (v1_real_mode, *.MOO.gz)
      80386 -> https://github.com/SingleStepTests/80386  (v1_ex_real_mode, *.MOO)

    Uses the GitHub "contents" API for the directory listing (one request), then
    downloads each file's download_url directly (raw, not API — no rate limit).

.PARAMETER Cpu
    Which corpus to download: 80286, 80386, or All. Default: All.

.PARAMETER Filter
    Optional wildcard on the opcode file name (e.g. "9*" for 0x90-0x9F). When
    omitted, every file in the directory is fetched.

.PARAMETER Force
    Re-download files that already exist locally. By default existing files are
    skipped so re-runs are cheap.

.EXAMPLE
    pwsh tests/SingleStep/download-testdata.ps1 -Cpu 80286

.EXAMPLE
    pwsh tests/SingleStep/download-testdata.ps1 -Cpu 80386 -Filter "0*"
#>
[CmdletBinding()]
param(
    [ValidateSet("80286", "80386", "All")]
    [string]$Cpu = "All",

    [string]$Filter = "*",

    [switch]$Force
)

$ErrorActionPreference = "Stop"
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

# Map each CPU to its GitHub repo + source directory.
$corpora = @{
    "80286" = @{ Repo = "SingleStepTests/80286"; Path = "v1_real_mode" }
    "80386" = @{ Repo = "SingleStepTests/80386"; Path = "v1_ex_real_mode" }
}

function Get-CpuList {
    param([string]$Selector)
    if ($Selector -eq "All") { return @("80286", "80386") }
    return @($Selector)
}

function Download-Corpus {
    param([string]$CpuId)

    $info = $corpora[$CpuId]
    $repo = $info.Repo
    $srcPath = $info.Path
    $destDir = Join-Path $PSScriptRoot (Join-Path "data" $CpuId)

    if (-not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    }

    $apiUrl = "https://api.github.com/repos/$repo/contents/$srcPath"
    Write-Host "[$CpuId] Listing $repo/$srcPath ..." -ForegroundColor Cyan

    $headers = @{ "User-Agent" = "RetroCore-MOO-Downloader"; "Accept" = "application/vnd.github+json" }
    if ($env:GITHUB_TOKEN) { $headers["Authorization"] = "Bearer $($env:GITHUB_TOKEN)" }

    $listing = Invoke-RestMethod -Uri $apiUrl -Headers $headers
    $files = @($listing | Where-Object { $_.type -eq "file" -and $_.name -like $Filter })

    if ($files.Count -eq 0) {
        Write-Warning "[$CpuId] No files matched filter '$Filter' in $repo/$srcPath."
        return
    }

    Write-Host "[$CpuId] $($files.Count) file(s) to consider -> $destDir" -ForegroundColor Cyan
    $downloaded = 0
    $skipped = 0

    foreach ($file in $files) {
        $destPath = Join-Path $destDir $file.name
        if ((Test-Path $destPath) -and (-not $Force)) {
            $skipped++
            continue
        }
        Write-Host "  GET $($file.name) ($([math]::Round($file.size / 1MB, 2)) MB)"
        Invoke-WebRequest -Uri $file.download_url -OutFile $destPath -Headers @{ "User-Agent" = "RetroCore-MOO-Downloader" }
        $downloaded++
    }

    Write-Host "[$CpuId] Done. downloaded=$downloaded skipped=$skipped total=$($files.Count)" -ForegroundColor Green
}

foreach ($id in (Get-CpuList $Cpu)) {
    Download-Corpus -CpuId $id
}

Write-Host "All requested corpora processed." -ForegroundColor Green

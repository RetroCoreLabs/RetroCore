<#
.SYNOPSIS
    Download the SingleStepTests MOO conformance corpus for the Intel x86 CPU
    package (80286 and/or 80386).

.DESCRIPTION
    Fetches the per-opcode MOO test files from the SingleStepTests GitHub repos
    into the RetroCore data folder: <data folder>/TestData/Moo80286 and
    <data folder>/TestData/Moo80386. That is where the tests read them. The
    files are large (80286 about 0.3 GB, 80386 about 0.6 GB) and are not kept
    in the source code.

    The data folder is found by the same rule the programs and the tests use:
    the folder the environment variable RETROCORE_HOME names; else the folder
    the pointer file data-root.json in the RetroCore folder of your own user
    folder names; else that RetroCore folder itself.

    When the environment variable RETROCORE_TESTDATA is set, the folder it
    names takes the place of <data folder>/TestData: the files go to
    <that folder>/Moo80286 and <that folder>/Moo80386, where the tests then
    read them. It must be a full path.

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
    $destDir = Join-Path (Get-RetroCoreTestDataFolder) ("Moo" + $CpuId)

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

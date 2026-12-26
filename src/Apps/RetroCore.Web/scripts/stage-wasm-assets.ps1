#
# stage-wasm-assets.ps1 — copy machine ROM/firmware files from the local RetroCore user-asset root
# (%Documents%\RetroCore\Machines\<Folder>\ROMs, the RetroCorePaths layout) into the Blazor WASM app's
# wwwroot\retrocore-assets tree, and regenerate manifest.json.
#
# Why: the desktop hosts read ROMs from %Documents%\RetroCore; the browser has no filesystem, so the
# WASM host stages bundled files into MEMFS at startup (WasmRomStager) from wwwroot\retrocore-assets,
# mirroring the same ROOT\Machines\<Folder>\ROMs layout. This script keeps the bundled set in sync with
# the desktop ROM set without hand-copying.
#
# By DEFAULT it stages only the machines the WASM app actually references (parsed from the app .csproj),
# NOT every ROM folder in %Documents% — staging unreferenced machines (Mac/Sun) just bloats the deploy
# with ROMs that can never be fetched. Use -All to stage everything, or -Machines to pick explicitly.
#
# ROM BYTES ARE NOT COMMITTED (see wwwroot\retrocore-assets\.gitignore) — this only stages them locally
# for the dev demo / a manual publish. The public-deploy ROM source (bundle vs backend) is a separate
# licensing decision.
#
# Usage:
#   pwsh scripts\stage-wasm-assets.ps1                 # stage only the app's machines (default)
#   pwsh scripts\stage-wasm-assets.ps1 -All            # stage every machine folder found under the root
#   pwsh scripts\stage-wasm-assets.ps1 -Machines C64,BBCMicro
#   pwsh scripts\stage-wasm-assets.ps1 -Root D:\MyRoms # override the source root
#
param(
    [string]   $Root,                 # source RetroCore data root; default = the one %USERPROFILE%\RetroCore\data-root.json names, else %Documents%\RetroCore
    [string[]] $Machines,             # explicit whitelist of machine FOLDER names; overrides the default
    [switch]   $All,                  # stage EVERY machine folder found (old behaviour) instead of the app's set
    [string]   $AssetsDir             # target wwwroot\retrocore-assets; default = relative to this script
)

$ErrorActionPreference = 'Stop'

# `pwsh -File script.ps1 -Machines a,b,c` can bind the comma list as a single string; split it so the
# whitelist works whether invoked with a real array or a comma-joined string.
if ($Machines -and $Machines.Count -eq 1 -and $Machines[0] -match ',') {
    $Machines = $Machines[0] -split ',' | ForEach-Object { $_.Trim() }
}

# Default whitelist = ONLY the machines the WASM app actually references. Staging every folder under
# %Documents% (the old default) bundled ROMs for machines not in the app (Mac/Sun) — pure deploy bloat
# that can never be fetched. Derive the set from the app's .csproj so it stays in sync automatically.
# `-All` opts back into staging everything; explicit `-Machines` overrides both.
if (-not $Machines -and -not $All) {
    $csproj = Join-Path $PSScriptRoot '..\RetroCore.Web.csproj'
    if (Test-Path $csproj) {
        # Each machine ProjectReference looks like ...\RetroCore.Machines.<Folder>\src\...
        $appMachines = Select-String -Path $csproj -Pattern 'RetroCoreLabs\.Emulation\.Machines\.([^\\]+)\\' -AllMatches |
            ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
        if ($appMachines) {
            $Machines = @($appMachines)
            Write-Host "Default whitelist = app machines from csproj: $($Machines -join ', ')"
        }
    }
}

# ── Resolve the source root: the data root the pointer file names (house UI guide section 17) ─────
# Since 2026-12-04 %USERPROFILE%\RetroCore\data-root.json ({"dataRoot": "..."}) names the folder the
# programs use; the RETROCORE_ROOT environment variable is not read by them any more. Without a
# pointer the programs take over Documents\RetroCore on their first start, so that is the fallback.
if (-not $Root) {
    $pointer = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'RetroCore\data-root.json'
    if (Test-Path $pointer) {
        $Root = (Get-Content -Raw $pointer | ConvertFrom-Json).dataRoot
    }
    if (-not $Root) {
        $Root = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RetroCore'
    }
}
$machinesRoot = Join-Path $Root 'Machines'

if (-not (Test-Path $machinesRoot)) {
    Write-Error "No machines root found at '$machinesRoot'. Set -Root or run a machine once to create it."
    exit 1
}

# ── Resolve the target assets dir ───────────────────────────────────────────────────────────────────
if (-not $AssetsDir) {
    $AssetsDir = Join-Path $PSScriptRoot '..\wwwroot\retrocore-assets'
}
$AssetsDir = [System.IO.Path]::GetFullPath($AssetsDir)
New-Item -ItemType Directory -Force -Path $AssetsDir | Out-Null

# Clean the staged Machines tree first so a previous run's files (e.g. machines no longer in the
# whitelist) don't linger and get deployed. Only the Machines\ subtree is removed — the .gitignore and
# any hand-added files in the assets dir are left alone; the manifest is regenerated below.
$stagedMachines = Join-Path $AssetsDir 'Machines'
if (Test-Path $stagedMachines) {
    Remove-Item -LiteralPath $stagedMachines -Recurse -Force
}

# Firmware/ROM extensions worth bundling. (Disk/tape media are deliberately NOT staged — they are large
# and are better supplied via upload; add extensions here if a machine needs a bundled disk.)
$romExtensions = @('.rom', '.bin', '.ROM', '.BIN', '.a26', '.col', '.nib')

Write-Host "Staging ROMs"
Write-Host "  source : $machinesRoot"
Write-Host "  target : $AssetsDir"

# Manifest entries are forward-slash paths relative to the assets dir (mirrored into MEMFS verbatim).
$manifestFiles = New-Object System.Collections.Generic.List[string]
$copied = 0

# Enumerate machine folders (optionally filtered by -Machines).
$folders = Get-ChildItem -Path $machinesRoot -Directory
foreach ($folder in $folders) {
    if ($Machines -and ($Machines -notcontains $folder.Name)) { continue }

    $srcRoms = Join-Path $folder.FullName 'ROMs'
    if (-not (Test-Path $srcRoms)) { continue }

    $files = Get-ChildItem -Path $srcRoms -File -Recurse |
        Where-Object { $romExtensions -contains $_.Extension }
    if (-not $files) { continue }

    foreach ($file in $files) {
        # Preserve the path under ROMs (so sub-folders like ROMs\Cartridge survive).
        $relUnderRoms = $file.FullName.Substring($srcRoms.Length).TrimStart('\','/')
        $relFromAssets = "Machines/$($folder.Name)/ROMs/$($relUnderRoms -replace '\\','/')"
        $dest = Join-Path $AssetsDir ($relFromAssets -replace '/','\')

        New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
        $manifestFiles.Add($relFromAssets)
        $copied++
    }
    Write-Host "  + $($folder.Name): $($files.Count) file(s)"
}

# ── Regenerate manifest.json ─────────────────────────────────────────────────────────────────────────
$manifest = [ordered]@{
    comment = 'Generated by stage-wasm-assets.ps1. Maps bundled asset files (relative to wwwroot/retrocore-assets/) into the in-browser MEMFS under the folder the host gives RetroCorePaths.UseFolders so the emulated machines find their ROMs at the normal RetroCorePaths layout with no per-machine code changes.'
    files   = @($manifestFiles | Sort-Object -Unique)
}
$manifestPath = Join-Path $AssetsDir 'manifest.json'
$manifest | ConvertTo-Json -Depth 4 | Set-Content -Path $manifestPath -Encoding UTF8

Write-Host "Staged $copied file(s); manifest -> $manifestPath ($($manifest.files.Count) entries)"

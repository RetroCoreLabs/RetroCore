#
# run-fast.ps1 — build and run the RetroCore WASM front end at FULL (AOT) SPEED.
#
# THIS is how you test real performance. `dotnet run` (and run.ps1) use the interpreted .NET WASM
# runtime — the emulators crawl at ~5% of native there, NO MATTER the build configuration, because
# WASM AOT only happens at PUBLISH time. This script does the AOT Release publish and serves the static
# output locally, which is byte-for-byte what the Azure Static Web App deployment runs.
#
# First run is SLOW (the AOT compile is several minutes — it native-compiles every emulation core).
# Re-run with -NoBuild to just serve the last publish instantly.
#
#   .\run-fast.ps1                 # AOT publish + serve  (http://localhost:5200)
#   .\run-fast.ps1 -NoBuild        # serve the previous AOT publish without rebuilding
#   .\run-fast.ps1 -Port 8080
#
param(
    [int]    $Port = 5200,
    [switch] $NoBuild
)
$ErrorActionPreference = 'Stop'
Set-Location -Path $PSScriptRoot

$proj      = Join-Path $PSScriptRoot 'RetroCore.Web.csproj'
$publishWww = Join-Path $PSScriptRoot 'bin\Release\net10.0\publish\wwwroot'

if (-not $NoBuild) {
    Write-Host "AOT-publishing (Release). First run takes several minutes — it native-compiles every core..." -ForegroundColor Cyan
    dotnet publish $proj -c Release
    if ($LASTEXITCODE -ne 0) { Write-Error "Publish failed."; exit 1 }
}

if (-not (Test-Path $publishWww)) {
    Write-Error "No published output at '$publishWww'. Run without -NoBuild first."
    exit 1
}

Write-Host "Starting full-speed (AOT) server on http://localhost:$Port/ ..." -ForegroundColor Green
node (Join-Path $PSScriptRoot 'scripts\serve-static.js') $publishWww $Port

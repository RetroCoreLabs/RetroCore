#
# Runs the RetroCore Blazor WebAssembly front end in RELEASE.
#
# Why a script: a bare `dotnet run` defaults to Debug, and `-c Release` must be GLOBAL for it to flow to
# the referenced emulation cores (CPU / chips) — a per-project default does NOT propagate to
# ProjectReferences, so it would leave the hot 6502/VIC-II code compiled Debug. This passes Release
# globally so EVERY project (app + all cores) is optimized.
#
# NOTE: this is still the interpreted runtime — WASM AOT only happens at `dotnet publish` time (see the
# Azure Static Web App deploy phase). For near-native speed, publish with AOT and serve the static output.
#
param([int]$Port = 5073)
$ErrorActionPreference = 'Stop'
Set-Location -Path $PSScriptRoot
dotnet run -c Release --urls "http://localhost:$Port"

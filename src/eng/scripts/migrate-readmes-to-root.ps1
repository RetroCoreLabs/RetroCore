<#
.SYNOPSIS
Consolidate to ONE README.md + ONE CHANGELOG.md per package, at the
package root.

.DESCRIPTION
Each package historically had two README locations:

  <pkg>/README.md            -- the GitHub / Pages landing page
  <pkg>/src/docs/README.md   -- the file that ships INSIDE the .nupkg
                                (via <PackageReadmeFile> + <None Include=
                                "docs\README.md" Pack="true">)

Same pattern for CHANGELOG.md. Two files == two sources of truth ==
drift. This script consolidates to a single root README.md /
CHANGELOG.md per package and rewrites every csproj to ship that root
file in the .nupkg.

Per package:

  1. csproj rewrite: replace
       <None Include="docs\README.md"    Pack="true" PackagePath="\" />
       <None Include="docs\CHANGELOG.md" Pack="true" PackagePath="\" />
     with
       <None Include="..\README.md"      Pack="true" PackagePath="\" />
       <None Include="..\CHANGELOG.md"   Pack="true" PackagePath="\" />
     (the csproj sits in <pkg>/src/, so `..\README.md` resolves to
     <pkg>/README.md).

  2. Content reconciliation:
       - If only the src/docs version exists, MOVE it to the package
         root.
       - If the package root version exists and the src/docs one is
         different, DROP the src/docs version (root is the source of
         truth).
       - If both are identical, drop src/docs.

  3. Cleanup: delete `src/docs/README.md` and `src/docs/CHANGELOG.md`.
     Other files under src/docs/ (design docs, instruction references,
     etc.) are LEFT IN PLACE -- only the two duplicate files are
     touched.

The script is idempotent: re-running after the migration is a no-op.

.PARAMETER WhatIf
Print the plan without modifying any file.

.PARAMETER Filter
Optional substring filter on package name.
#>
[CmdletBinding()]
param(
    [switch]$WhatIf,
    [string]$Filter = ''
)

$ErrorActionPreference = 'Stop'

$nugetRoot = Resolve-Path -Path (Join-Path $PSScriptRoot '..') | Select-Object -ExpandProperty Path

function Update-Csproj
{
    param([Parameter(Mandatory = $true)] [string]$CsprojPath)

    $changes = 0
    $content = [System.IO.File]::ReadAllText($CsprojPath)
    $original = $content

    # Both Pack="true" PackagePath="\" forms (order-independent).
    foreach ($name in @('README.md', 'CHANGELOG.md'))
    {
        # Variant 1: Pack first, then PackagePath.
        $pattern = '<None\s+Include="docs\\' + [regex]::Escape($name) + '"\s+Pack="true"\s+PackagePath="\\"\s*/>'
        $replacement = '<None Include="..\' + $name + '" Pack="true" PackagePath="\" />'
        if ($content -match $pattern) { $content = [regex]::Replace($content, $pattern, $replacement); $changes++ }

        # Variant 2: PackagePath first, then Pack.
        $pattern2 = '<None\s+Include="docs\\' + [regex]::Escape($name) + '"\s+PackagePath="\\"\s+Pack="true"\s*/>'
        if ($content -match $pattern2) { $content = [regex]::Replace($content, $pattern2, $replacement); $changes++ }
    }

    if ($content -ne $original)
    {
        if (-not $WhatIf)
        {
            [System.IO.File]::WriteAllText($CsprojPath, $content, [System.Text.UTF8Encoding]::new($false))
        }
        return $changes
    }
    return 0
}

function Resolve-Content
{
    param(
        [Parameter(Mandatory = $true)] [string]$RootFile,
        [Parameter(Mandatory = $true)] [string]$PackFile
    )

    $hasRoot = Test-Path $RootFile
    $hasPack = Test-Path $PackFile

    if (-not $hasPack) { return 'NO-PACK' }    # nothing to migrate
    if (-not $hasRoot)
    {
        # Move pack -> root.
        if (-not $WhatIf)
        {
            $destDir = Split-Path -Parent $RootFile
            if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir | Out-Null }
            Move-Item -LiteralPath $PackFile -Destination $RootFile -Force
        }
        return 'MOVED-TO-ROOT'
    }

    # Both exist.
    $rootContent = [System.IO.File]::ReadAllText($RootFile)
    $packContent = [System.IO.File]::ReadAllText($PackFile)

    if (-not $WhatIf) { Remove-Item -LiteralPath $PackFile -Force }

    if ($rootContent -eq $packContent) { return 'DROPPED-PACK-IDENTICAL' }
    return 'DROPPED-PACK-DIFFERENT'
}

# ── Sweep ────────────────────────────────────────────────────────────
$candidates = Get-ChildItem -Path $nugetRoot -Directory |
    Where-Object { $_.Name -like 'RetroCoreLabs.*' -or $_.Name -eq '_template' } |
    Where-Object { Test-Path -Path (Join-Path $_.FullName 'src') }

if ($Filter -ne '')
{
    $candidates = $candidates | Where-Object { $_.Name -like "*$Filter*" }
}

$summary = [ordered]@{
    PackagesScanned       = 0
    CsprojChanged         = 0
    ReadmeMoved           = 0
    ReadmeDroppedIdentical = 0
    ReadmeDroppedDifferent = 0
    ChangelogMoved        = 0
    ChangelogDroppedIdentical = 0
    ChangelogDroppedDifferent = 0
    DocsFoldersDeleted    = 0
}

foreach ($pkg in $candidates)
{
    $summary.PackagesScanned++

    # 1. Find the csproj.
    $csproj = Get-ChildItem -Path (Join-Path $pkg.FullName 'src') -Filter '*.csproj' -File | Select-Object -First 1
    if ($csproj)
    {
        $changes = Update-Csproj -CsprojPath $csproj.FullName
        if ($changes -gt 0)
        {
            $summary.CsprojChanged++
            Write-Host ("  [csproj]   $($pkg.Name) (${changes} rewrites)") -ForegroundColor Cyan
        }
    }

    # 2-3. README + CHANGELOG content reconciliation.
    foreach ($name in @('README.md', 'CHANGELOG.md'))
    {
        $rootFile = Join-Path $pkg.FullName $name
        $packFile = Join-Path $pkg.FullName "src\docs\$name"

        $result = Resolve-Content -RootFile $rootFile -PackFile $packFile

        switch ($result)
        {
            'NO-PACK'                 { }
            'MOVED-TO-ROOT'           {
                if ($name -eq 'README.md')    { $summary.ReadmeMoved++ }    else { $summary.ChangelogMoved++ }
                Write-Host ("  [moved]    $($pkg.Name)/$name") -ForegroundColor Yellow
            }
            'DROPPED-PACK-IDENTICAL'  {
                if ($name -eq 'README.md')    { $summary.ReadmeDroppedIdentical++ }    else { $summary.ChangelogDroppedIdentical++ }
                Write-Host ("  [dropped]  $($pkg.Name)/src/docs/$name (identical to root)") -ForegroundColor Green
            }
            'DROPPED-PACK-DIFFERENT'  {
                if ($name -eq 'README.md')    { $summary.ReadmeDroppedDifferent++ }    else { $summary.ChangelogDroppedDifferent++ }
                Write-Host ("  [dropped]  $($pkg.Name)/src/docs/$name (DIFFERED from root -- root kept)") -ForegroundColor Magenta
            }
        }
    }

    # 4. Clean up empty src/docs/.
    $docsDir = Join-Path $pkg.FullName 'src\docs'
    if ((Test-Path $docsDir) -and ((Get-ChildItem -Path $docsDir -Recurse -File).Count -eq 0))
    {
        if (-not $WhatIf) { Remove-Item -LiteralPath $docsDir -Recurse -Force }
        $summary.DocsFoldersDeleted++
        Write-Host ("  [rmdir]    $($pkg.Name)/src/docs/ (empty after migration)") -ForegroundColor Gray
    }
}

Write-Host ""
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "  Migration summary$(if ($WhatIf) { ' (DRY RUN — nothing modified)' })" -ForegroundColor Cyan
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
foreach ($k in $summary.Keys) { Write-Host ("  {0,-26}  {1}" -f $k, $summary[$k]) }

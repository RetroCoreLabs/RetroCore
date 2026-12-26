<#
.SYNOPSIS
Audit every package README.md against NuGet best practices and the
project template.

.DESCRIPTION
Each Nuget package has ONE README.md at <pkg>/README.md (consolidated
2026-06-06 by migrate-readmes-to-root.ps1). The csproj's
<PackageReadmeFile> points at this file, so the same content ships
inside the .nupkg as appears on the repo / GitHub Pages site.

Each README is graded against the structure of `_template/README.md`:

  HAS-H1                    File starts with `# <something>`.
  H1-MATCHES-PKG            The H1 text equals the package name.
  HAS-DESCRIPTION           At least one non-empty paragraph after H1,
                            before the first `##`.
  HAS-INSTALL               A `## Installation` section exists.
  HAS-INSTALL-CMD           Inside Installation, a fenced code block
                            contains `dotnet add package <pkg>`.
  HAS-USAGE                 A `## Usage` / `## Getting started` /
                            `## Quick start` section exists.
  HAS-USAGE-CODE            The Usage section has at least one fenced
                            code block.
  HAS-LICENSE               A `## License` section exists.
  HAS-DOCFX-BLOCK           The auto-managed docfx-pages-setup marker
                            block is present.
  NO-TEMPLATE-PLACEHOLDER   No literal TEMPLATE_DESCRIPTION /
                            TEMPLATE_TAGS text remains.

Exit 0 when every audited README passes every check, else 1.

.PARAMETER Filter
Optional substring filter on package name.

.PARAMETER ShowAll
Print the per-check matrix even for clean packages. Default: only
packages with failures.
#>
[CmdletBinding()]
param(
    [string]$Filter = '',
    [switch]$ShowAll
)

$ErrorActionPreference = 'Stop'

$nugetRoot = Resolve-Path -Path (Join-Path $PSScriptRoot '..') | Select-Object -ExpandProperty Path

function Get-Words { param([string]$Text) return ($Text -split '\s+' | Where-Object { $_ -ne '' }).Count }

function Test-ReadmeQuality
{
    param(
        [Parameter(Mandatory = $true)] [string]$Path,
        [Parameter(Mandatory = $true)] [string]$PackageName
    )

    $content = [System.IO.File]::ReadAllText($Path)
    $lines = $content -split "`r?`n"
    $checks = [ordered]@{}

    # H1.
    $h1Line = $lines | Where-Object { $_ -match '^# \S' } | Select-Object -First 1
    $checks['HAS-H1'] = [bool]$h1Line
    $checks['H1-MATCHES-PKG'] = $false
    if ($h1Line)
    {
        $h1Text = ($h1Line -replace '^# ', '').Trim()
        $checks['H1-MATCHES-PKG'] = ($h1Text -eq $PackageName)
    }

    # Description body: prose between H1 and first H2.
    $h1Idx = -1
    $h2Idx = $lines.Length
    for ($i = 0; $i -lt $lines.Length; $i++)
    {
        if ($h1Idx -lt 0 -and $lines[$i] -match '^# \S') { $h1Idx = $i; continue }
        if ($h1Idx -ge 0 -and $lines[$i] -match '^## ')  { $h2Idx = $i; break }
    }
    $descBody = ''
    if ($h1Idx -ge 0 -and $h2Idx -gt $h1Idx)
    {
        $descBody = ($lines[($h1Idx + 1)..($h2Idx - 1)] -join "`n").Trim()
    }
    $checks['HAS-DESCRIPTION'] = ($descBody.Length -gt 20)

    # Section presence by regex.
    $checks['HAS-INSTALL']     = ($content -match '(?im)^##\s+Installation\b')
    $checks['HAS-INSTALL-CMD'] = ($content -match [regex]::Escape("dotnet add package $PackageName"))
    $checks['HAS-USAGE']       = ($content -match '(?im)^##\s+(Usage|Getting started|Quick start)\b')

    # Has any fenced code block inside the Usage section.
    $usageHasCode = $false
    if ($checks['HAS-USAGE'])
    {
        $usageMatch = [regex]::Match($content, '(?ims)^##\s+(Usage|Getting started|Quick start)\b.*?(?=^##\s|\z)')
        if ($usageMatch.Success) { $usageHasCode = ($usageMatch.Value -match '```') }
    }
    $checks['HAS-USAGE-CODE'] = $usageHasCode

    $checks['HAS-LICENSE'] = ($content -match '(?im)^##\s+License\b')
    $checks['HAS-DOCFX-BLOCK'] = ($content -match '<!-- BEGIN docfx-pages-setup' -and $content -match '<!-- END docfx-pages-setup -->')
    $checks['NO-TEMPLATE-PLACEHOLDER'] = -not ($content -match 'TEMPLATE_DESCRIPTION|TEMPLATE_TAGS|TEMPLATE_KEYWORDS')

    return @{ Checks = $checks; WordCount = (Get-Words -Text $content) }
}

# ── Walk packages ────────────────────────────────────────────────────
$candidates = Get-ChildItem -Path $nugetRoot -Directory |
    Where-Object { $_.Name -like 'RetroCoreLabs.*' } |
    Where-Object { Test-Path -Path (Join-Path $_.FullName 'README.md') }
# _template is intentionally excluded -- its README carries the
# `RetroCore.TEMPLATE` placeholder so future clones know
# what to substitute. Auditing it produces designed-in failures.

if ($Filter -ne '')
{
    $candidates = $candidates | Where-Object { $_.Name -like "*$Filter*" }
}

$badPackages = 0
$rows = New-Object System.Collections.Generic.List[object]

foreach ($pkg in $candidates)
{
    $readme = Join-Path $pkg.FullName 'README.md'
    $r = Test-ReadmeQuality -Path $readme -PackageName $pkg.Name

    $fails = @()
    foreach ($k in $r.Checks.Keys) { if (-not $r.Checks[$k]) { $fails += $k } }
    $isBad = ($fails.Count -gt 0)
    if ($isBad) { $badPackages++ }

    if ($isBad -or $ShowAll)
    {
        Write-Host ""
        $color = if ($isBad) { 'Yellow' } else { 'Green' }
        Write-Host "── $($pkg.Name) ($($r.WordCount) words) ──" -ForegroundColor $color
        foreach ($k in $r.Checks.Keys)
        {
            $mark = if ($r.Checks[$k]) { 'OK' } else { 'XX' }
            $c    = if ($r.Checks[$k]) { 'Green' } else { 'Red' }
            Write-Host ("    {0} {1}" -f $mark, $k) -ForegroundColor $c
        }
    }

    $rows.Add([pscustomobject]@{
        Package = $pkg.Name
        Words   = $r.WordCount
        Fails   = ($fails -join ',')
    }) | Out-Null
}

# ── Summary ──────────────────────────────────────────────────────────
Write-Host ""
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "  README quality audit summary" -ForegroundColor Cyan
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "  Packages scanned     : $($candidates.Count)"
Write-Host "  Packages clean       : $($candidates.Count - $badPackages)"
Write-Host "  Packages with issues : $badPackages"

# Most common failures.
$failGroups = @{}
foreach ($r in $rows)
{
    foreach ($f in ($r.Fails -split ',') | Where-Object { $_ -ne '' })
    {
        if (-not $failGroups.ContainsKey($f)) { $failGroups[$f] = 0 }
        $failGroups[$f]++
    }
}
if ($failGroups.Count -gt 0)
{
    Write-Host ""
    Write-Host "  Failure types (sorted by frequency):"
    foreach ($k in ($failGroups.Keys | Sort-Object { -$failGroups[$_] }))
    {
        Write-Host ("    {0,5}  {1}" -f $failGroups[$k], $k) -ForegroundColor Red
    }
}

if ($badPackages -gt 0) { exit 1 }
exit 0

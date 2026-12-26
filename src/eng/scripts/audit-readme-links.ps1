<#
.SYNOPSIS
Audit every RetroCoreLabs.* package README.md for links that will 404
once the package is extracted to its own GitHub repository.

.DESCRIPTION
Per `docfx-publish-plan.md` §7.1: the per-package README becomes the
published landing page (via the workflow's `cp README.md docfx/index.md`
step). Links that point outside the package's own tree -- `../`, refs
to `_shared/`, refs to sibling `RetroCoreLabs.*` packages -- exist
only in this monorepo; in a standalone GitHub repo they resolve to a
404.

This script walks every `<pkg>/README.md`, extracts every Markdown link
(`[text](target)`) and image (`![alt](target)`), classifies each, and
prints a per-package report. Categories:

  EXTERNAL    http(s)://...        -- always OK
  ANCHOR      starts with `#`       -- in-page anchor, OK
  MAILTO      `mailto:`             -- OK
  PARENT      contains `../`        -- BAD (escapes package root)
  SHARED      contains `_shared/`   -- BAD (monorepo-only)
  SIBLING     starts with `RetroCoreLabs.` -- BAD (sibling package)
  LOCAL-OK    file exists inside the package
  LOCAL-MISS  local path, file NOT found inside the package

Exit code: 0 if zero BAD or LOCAL-MISS findings, else 1.

.PARAMETER Filter
Optional substring filter on package name.

.PARAMETER Quiet
Suppress per-package OK output; only show packages with findings.

.PARAMETER JsonOutput
Optional path to write a machine-readable findings report.

.EXAMPLE
pwsh src\eng\scripts\audit-readme-links.ps1
pwsh src\eng\scripts\audit-readme-links.ps1 -Filter Sun3
pwsh src\eng\scripts\audit-readme-links.ps1 -Quiet
pwsh src\eng\scripts\audit-readme-links.ps1 -JsonOutput audit.json
#>
[CmdletBinding()]
param(
    [string]$Filter = '',
    [switch]$Quiet,
    [string]$JsonOutput = ''
)

$ErrorActionPreference = 'Stop'

$nugetRoot = Resolve-Path -Path (Join-Path $PSScriptRoot '..') | Select-Object -ExpandProperty Path

# Matches Markdown links and images: [text](target) and ![alt](target).
# Group 1 = the target. Stops at the first ')' or whitespace to avoid
# greedy capture across multiple links on the same line.
$linkRegex = [regex]'!?\[(?<text>[^\]]*)\]\((?<target>[^)\s]+)(?:\s+"[^"]*")?\)'

function Classify-Link
{
    param(
        [Parameter(Mandatory = $true)] [string]$Target,
        [Parameter(Mandatory = $true)] [string]$PackageDir
    )

    # Strip URL fragments (`#section`) before path resolution.
    $clean = $Target
    $hashIdx = $clean.IndexOf('#')
    if ($hashIdx -ge 0) { $clean = $clean.Substring(0, $hashIdx) }
    if ($clean.Length -eq 0) { return [pscustomobject]@{ Kind = 'ANCHOR'; Detail = $Target } }

    # Protocols.
    if ($clean -match '^(https?|ftp)://')           { return [pscustomobject]@{ Kind = 'EXTERNAL';   Detail = $Target } }
    if ($clean -match '^mailto:')                   { return [pscustomobject]@{ Kind = 'MAILTO';     Detail = $Target } }

    # Bad shapes (no need to resolve on disk -- shape alone is the
    # diagnosis).
    if ($clean -match '(^|/)\.\.(/|$)')             { return [pscustomobject]@{ Kind = 'PARENT';     Detail = $Target } }
    if ($clean -match '(^|/)_shared(/|$)')          { return [pscustomobject]@{ Kind = 'SHARED';     Detail = $Target } }
    if ($clean -match '^RetroCoreLabs\.')          { return [pscustomobject]@{ Kind = 'SIBLING';    Detail = $Target } }

    # DocFX-generated paths that exist only on the published Pages site
    # (and on disk inside docfx/). The README is rendered AS docfx/index.md
    # at publish time so these paths resolve correctly there. Treat as OK
    # even though they don't exist at the repo root.
    if ($clean -match '^api(/|$)')                  { return [pscustomobject]@{ Kind = 'LOCAL-OK';   Detail = $Target } }
    if ($clean -eq 'changelog.md')                  { return [pscustomobject]@{ Kind = 'LOCAL-OK';   Detail = $Target } }
    if ($clean -match '^docs(/|$)')                 { return [pscustomobject]@{ Kind = 'LOCAL-OK';   Detail = $Target } }

    # Local path -- resolve against package root.
    $local = Join-Path $PackageDir $clean.Replace('/', [System.IO.Path]::DirectorySeparatorChar)
    if (Test-Path -LiteralPath $local)              { return [pscustomobject]@{ Kind = 'LOCAL-OK';   Detail = $Target } }

    return [pscustomobject]@{ Kind = 'LOCAL-MISS'; Detail = $Target }
}

# ── Walk every package README ────────────────────────────────────────
$candidates = Get-ChildItem -Path $nugetRoot -Directory |
    Where-Object { $_.Name -like 'RetroCoreLabs.*' -or $_.Name -eq '_template' } |
    Where-Object { Test-Path -Path (Join-Path $_.FullName 'README.md') }

if ($Filter -ne '')
{
    $candidates = $candidates | Where-Object { $_.Name -like "*$Filter*" }
}

$allFindings = New-Object System.Collections.Generic.List[object]
$badPackages = 0

foreach ($pkg in $candidates)
{
    $readme = Join-Path $pkg.FullName 'README.md'
    $content = [System.IO.File]::ReadAllText($readme)
    $matches = $linkRegex.Matches($content)

    $pkgFindings = @{}
    foreach ($m in $matches)
    {
        $target = $m.Groups['target'].Value
        $classified = Classify-Link -Target $target -PackageDir $pkg.FullName

        # Track line number of this link in the README for reporting.
        $byteOffset = $m.Index
        $lineNumber = 1 + ($content.Substring(0, $byteOffset) -split "`n").Length - 1

        $entry = [pscustomobject]@{
            Package = $pkg.Name
            Line    = $lineNumber
            Kind    = $classified.Kind
            Target  = $classified.Detail
        }
        $allFindings.Add($entry) | Out-Null

        if ($classified.Kind -in @('PARENT', 'SHARED', 'SIBLING', 'LOCAL-MISS'))
        {
            if (-not $pkgFindings.ContainsKey($classified.Kind)) { $pkgFindings[$classified.Kind] = @() }
            $pkgFindings[$classified.Kind] += $entry
        }
    }

    if ($pkgFindings.Count -gt 0)
    {
        $badPackages++
        Write-Host ""
        Write-Host "── $($pkg.Name) ──" -ForegroundColor Yellow
        foreach ($kind in @('PARENT', 'SHARED', 'SIBLING', 'LOCAL-MISS'))
        {
            if ($pkgFindings.ContainsKey($kind))
            {
                foreach ($f in $pkgFindings[$kind])
                {
                    Write-Host ("  L{0,-4} {1,-10} {2}" -f $f.Line, $f.Kind, $f.Target) -ForegroundColor Red
                }
            }
        }
    }
    elseif (-not $Quiet)
    {
        Write-Host "  OK   $($pkg.Name)" -ForegroundColor Green
    }
}

# ── Summary ──────────────────────────────────────────────────────────
$total = $allFindings.Count
$byKind = $allFindings | Group-Object Kind | Sort-Object Name

Write-Host ""
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "  README link audit summary" -ForegroundColor Cyan
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "  Packages scanned : $($candidates.Count)"
Write-Host "  Packages clean   : $($candidates.Count - $badPackages)"
Write-Host "  Packages dirty   : $badPackages"
Write-Host "  Total links      : $total"
foreach ($g in $byKind)
{
    $color = switch ($g.Name)
    {
        'PARENT'      { 'Red' }
        'SHARED'      { 'Red' }
        'SIBLING'     { 'Red' }
        'LOCAL-MISS'  { 'Red' }
        'LOCAL-OK'    { 'Green' }
        'EXTERNAL'    { 'Gray' }
        'ANCHOR'      { 'Gray' }
        'MAILTO'      { 'Gray' }
        default       { 'White' }
    }
    Write-Host ("    {0,-12} {1,5}" -f $g.Name, $g.Count) -ForegroundColor $color
}
Write-Host ""

# ── Optional JSON output ─────────────────────────────────────────────
if ($JsonOutput -ne '')
{
    $allFindings | ConvertTo-Json -Depth 4 | Set-Content -Path $JsonOutput -Encoding UTF8
    Write-Host "Wrote JSON findings to $JsonOutput"
}

# Exit non-zero when any BAD findings exist.
$badCount = ($allFindings | Where-Object { $_.Kind -in @('PARENT', 'SHARED', 'SIBLING', 'LOCAL-MISS') }).Count
if ($badCount -gt 0) { exit 1 }
exit 0

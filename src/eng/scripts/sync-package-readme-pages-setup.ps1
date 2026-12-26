<#
.SYNOPSIS
Append (or update) a "Publishing docs to GitHub Pages" section to every
RetroCoreLabs.* package README.md.

.DESCRIPTION
Per the plan at `docs/docfx-publish-plan.md`, the per-package
README also becomes the published landing page once a package extracts
to its own GitHub repo. This script writes a copy-pasteable `gh` CLI
one-liner at the END of each `<pkg>/README.md` so the future repo
owner can enable GitHub Pages with Actions as the source without
clicking through Settings.

The injected content is bracketed by HTML-comment markers
(`<!-- BEGIN docfx-pages-setup -->` / `<!-- END docfx-pages-setup -->`)
so the script is idempotent: re-running with no template changes is a
no-op; re-running after a template edit replaces the existing block
verbatim, never duplicating it.

The canonical block lives in this script as a here-string, parameterised
by package name. Same pattern as `sync-docs-workflow.ps1` — single
source of truth, drift-proof by construction.

.PARAMETER PackageDirectory
Absolute path to one specific package's root. Skips the sweep and writes
only that package.

.PARAMETER Filter
Optional substring filter on package name when sweeping.

.EXAMPLE
pwsh src\eng\scripts\sync-package-readme-pages-setup.ps1
pwsh src\eng\scripts\sync-package-readme-pages-setup.ps1 -Filter Sun3
#>
[CmdletBinding()]
param(
    [string]$PackageDirectory = '',
    [string]$Filter = ''
)

$ErrorActionPreference = 'Stop'

$nugetRoot = Resolve-Path -Path (Join-Path $PSScriptRoot '..') | Select-Object -ExpandProperty Path

# ─────────────────────────────────────────────────────────────────────────
# Block template. Markers must match BeginMarker / EndMarker below.
# `__PACKAGE_NAME__` is the only placeholder. Triple-backtick fences are
# escaped because PowerShell here-strings preserve them verbatim.
# ─────────────────────────────────────────────────────────────────────────
$BeginMarker = '<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->'
$EndMarker   = '<!-- END docfx-pages-setup -->'

$blockTemplate = @'
__BEGIN__

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/__PACKAGE_NAME__/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/__PACKAGE_NAME__/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/__PACKAGE_NAME__/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

__END__
'@

function Get-CsprojDescription
{
    param([Parameter(Mandatory = $true)] [string]$PackageDir, [Parameter(Mandatory = $true)] [string]$PackageName)
    $srcDir = Join-Path $PackageDir 'src'
    if (-not (Test-Path $srcDir)) { return $null }
    $csproj = Join-Path $srcDir "$PackageName.csproj"
    if (-not (Test-Path $csproj))
    {
        $candidates = @(Get-ChildItem -Path $srcDir -Filter '*.csproj' -File)
        if ($candidates.Count -eq 1) { $csproj = $candidates[0].FullName } else { return $null }
    }
    try
    {
        [xml]$xml = Get-Content -Path $csproj -Raw
        $desc = $xml.Project.PropertyGroup.Description | Where-Object { $_ } | Select-Object -First 1
        if ($desc) { return [string]$desc }
    }
    catch { }
    return $null
}

function New-StubReadme
{
    param([Parameter(Mandatory = $true)] [string]$PackageDir, [Parameter(Mandatory = $true)] [string]$PackageName)
    $desc = Get-CsprojDescription -PackageDir $PackageDir -PackageName $PackageName
    if (-not $desc)
    {
        $desc = "Part of the RetroCoreLabs Emulation ecosystem. See the [API reference](api/index.md) for details."
    }
    return @"
# $PackageName

$desc

See the [API reference](api/index.md) for the full surface area exposed by this NuGet package.
"@
}

function Update-ReadmePagesSection
{
    param(
        [Parameter(Mandatory = $true)] [string]$PackageDir
    )

    $packageName = Split-Path -Leaf $PackageDir
    $readmePath = Join-Path $PackageDir 'README.md'

    if (-not (Test-Path $readmePath))
    {
        # Bootstrap a minimal README from the csproj <Description>. Without
        # this, the publish workflow's `cp README.md docfx/index.md` step
        # silently no-ops and the published landing page stays as the stub.
        $stub = New-StubReadme -PackageDir $PackageDir -PackageName $packageName
        [System.IO.File]::WriteAllText($readmePath, $stub, [System.Text.UTF8Encoding]::new($false))
        Write-Host "  NEW   $packageName (stub README seeded from csproj Description)"
    }

    # Existing file may or may not end with a trailing newline. Read raw
    # so we can stitch deterministically.
    $existing = [System.IO.File]::ReadAllText($readmePath)

    # Build the block for THIS package.
    $block = $blockTemplate `
        -replace '__BEGIN__', $BeginMarker `
        -replace '__END__', $EndMarker `
        -replace '__PACKAGE_NAME__', $packageName

    # Look for an existing managed block and replace it verbatim. If
    # absent, append to the end of the file (separated by a blank line).
    $beginIndex = $existing.IndexOf($BeginMarker)
    $endIndex   = $existing.IndexOf($EndMarker)

    if ($beginIndex -ge 0 -and $endIndex -gt $beginIndex)
    {
        $endStop = $endIndex + $EndMarker.Length
        $before = $existing.Substring(0, $beginIndex).TrimEnd()
        $after  = $existing.Substring($endStop).TrimStart()
        if ($after.Length -gt 0)
        {
            $new = $before + "`n`n" + $block + "`n`n" + $after + "`n"
        }
        else
        {
            $new = $before + "`n`n" + $block + "`n"
        }
    }
    else
    {
        $trimmed = $existing.TrimEnd()
        $new = $trimmed + "`n`n" + $block + "`n"
    }

    if ($new -eq $existing)
    {
        Write-Host "  ==    $packageName (no change)"
        return $true
    }

    # UTF-8 without BOM — match the rest of the tree.
    [System.IO.File]::WriteAllText($readmePath, $new, [System.Text.UTF8Encoding]::new($false))
    Write-Host "  OK    $packageName"
    return $true
}

# ── Single-package mode ──────────────────────────────────────────────
if ($PackageDirectory -ne '')
{
    $resolved = (Resolve-Path -Path $PackageDirectory).Path
    Update-ReadmePagesSection -PackageDir $resolved | Out-Null
    return
}

# ── Sweep mode ───────────────────────────────────────────────────────
$candidates = Get-ChildItem -Path $nugetRoot -Directory |
    Where-Object { $_.Name -like 'RetroCoreLabs.*' -or $_.Name -eq '_template' } |
    Where-Object { Test-Path -Path (Join-Path $_.FullName 'src') }

if ($Filter -ne '')
{
    $candidates = $candidates | Where-Object { $_.Name -like "*$Filter*" }
}

$ok = 0
$skip = 0
foreach ($pkg in $candidates)
{
    if (Update-ReadmePagesSection -PackageDir $pkg.FullName)
    {
        $ok++
    }
    else
    {
        $skip++
    }
}

Write-Host ""
Write-Host "=== $ok touched, $skip skipped ($($candidates.Count) candidates total) ==="

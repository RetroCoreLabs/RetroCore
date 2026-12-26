<#
.SYNOPSIS
Inject (or refresh) the standard NuGet-template sections — Installation,
Usage, License — into every package README. Idempotent + marker-bracketed.

.DESCRIPTION
Audit `scripts/audit-readme-quality.ps1` found that 70+ packages were
missing the canonical Installation / Usage / License sections from
`_template/README.md`. This script bulk-injects them.

The injected content is bracketed by HTML-comment markers
(`<!-- BEGIN nuget-template-sections -->` /
`<!-- END nuget-template-sections -->`) so the script is idempotent:
re-running replaces the existing block verbatim, never duplicating.

Per package:

  - Sections only get injected when MISSING. If the README already has
    a hand-written `## Installation` (or Usage, or License) section
    OUTSIDE the marker block, that section is skipped to avoid the
    package ending up with two of the same H2.

  - Insertion point: immediately BEFORE the existing
    `<!-- BEGIN docfx-pages-setup -->` block so the publishing section
    stays at the end of the README. When no docfx-pages-setup block
    exists, the marker block is appended.

Each injected section follows the structure of `_template/README.md`:

  ## Installation
  ```bash
  dotnet add package <PackageName>
  ```

  ## Usage
  ```csharp
  using <PackageName>;

  // Usage examples to be added.
  // See the API reference (linked at the top) for the full type surface.
  ```

  ## License
  MIT License — see [LICENSE](LICENSE).

.PARAMETER PackageDirectory
Single-package mode.

.PARAMETER Filter
Sweep-mode substring filter on package name.
#>
[CmdletBinding()]
param(
    [string]$PackageDirectory = '',
    [string]$Filter = ''
)

$ErrorActionPreference = 'Stop'

$nugetRoot = Resolve-Path -Path (Join-Path $PSScriptRoot '..') | Select-Object -ExpandProperty Path

$BeginMarker = '<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->'
$EndMarker   = '<!-- END nuget-template-sections -->'

function Has-H2OutsideBlock
{
    param(
        [Parameter(Mandatory = $true)] [string]$Content,
        [Parameter(Mandatory = $true)] [string]$H2Title
    )
    # Strip the managed block before checking so a section we previously
    # injected doesn't masquerade as a hand-written one.
    $stripped = $Content
    $beg = $Content.IndexOf($BeginMarker)
    $end = $Content.IndexOf($EndMarker)
    if ($beg -ge 0 -and $end -gt $beg)
    {
        $stripped = $Content.Substring(0, $beg) + $Content.Substring($end + $EndMarker.Length)
    }
    return ($stripped -match ('(?im)^##\s+' + [regex]::Escape($H2Title) + '\b'))
}

function Build-Block
{
    param(
        [Parameter(Mandatory = $true)] [string]$PackageName,
        [Parameter(Mandatory = $true)] [bool]$IncludeInstall,
        [Parameter(Mandatory = $true)] [bool]$IncludeUsage,
        [Parameter(Mandatory = $true)] [bool]$IncludeLicense
    )

    $parts = New-Object System.Collections.Generic.List[string]
    $parts.Add($BeginMarker)
    $parts.Add('')

    if ($IncludeInstall)
    {
        $parts.Add('## Installation')
        $parts.Add('')
        $parts.Add('```bash')
        $parts.Add("dotnet add package $PackageName")
        $parts.Add('```')
        $parts.Add('')
    }

    if ($IncludeUsage)
    {
        $parts.Add('## Usage')
        $parts.Add('')
        $parts.Add('```csharp')
        $parts.Add("using $PackageName;")
        $parts.Add('')
        $parts.Add('// Usage examples to be added.')
        $parts.Add('// See the API reference (linked at the top) for the full type surface.')
        $parts.Add('```')
        $parts.Add('')
    }

    if ($IncludeLicense)
    {
        $parts.Add('## License')
        $parts.Add('')
        $parts.Add('MIT License — see [LICENSE](LICENSE).')
        $parts.Add('')
    }

    $parts.Add($EndMarker)
    return ($parts -join "`n")
}

function Update-Readme
{
    param([Parameter(Mandatory = $true)] [string]$PackageDir)

    $packageName = Split-Path -Leaf $PackageDir
    $readme = Join-Path $PackageDir 'README.md'
    if (-not (Test-Path $readme))
    {
        Write-Warning "  SKIP  $packageName :: no README.md"
        return
    }

    $content = [System.IO.File]::ReadAllText($readme)

    $needInstall = -not (Has-H2OutsideBlock -Content $content -H2Title 'Installation')
    $needUsage   = -not (Has-H2OutsideBlock -Content $content -H2Title 'Usage') `
                   -and -not (Has-H2OutsideBlock -Content $content -H2Title 'Getting started') `
                   -and -not (Has-H2OutsideBlock -Content $content -H2Title 'Quick start')
    $needLicense = -not (Has-H2OutsideBlock -Content $content -H2Title 'License')

    if (-not $needInstall -and -not $needUsage -and -not $needLicense)
    {
        # Even when nothing is needed, strip the marker block if one
        # exists -- the package has hand-written sections now.
        $beg = $content.IndexOf($BeginMarker)
        $end = $content.IndexOf($EndMarker)
        if ($beg -ge 0 -and $end -gt $beg)
        {
            $endStop = $end + $EndMarker.Length
            $before = $content.Substring(0, $beg).TrimEnd()
            $after  = $content.Substring($endStop).TrimStart()
            $new = if ($after.Length -gt 0) { $before + "`n`n" + $after + "`n" } else { $before + "`n" }
            [System.IO.File]::WriteAllText($readme, $new, [System.Text.UTF8Encoding]::new($false))
            Write-Host "  CLEAR  $packageName (all sections hand-written, managed block dropped)"
        }
        else
        {
            Write-Host "  ==     $packageName (all sections already present)"
        }
        return
    }

    $block = Build-Block -PackageName $packageName -IncludeInstall $needInstall -IncludeUsage $needUsage -IncludeLicense $needLicense

    # Replace existing managed block, or insert before docfx-pages-setup,
    # or append.
    $beg = $content.IndexOf($BeginMarker)
    $end = $content.IndexOf($EndMarker)

    if ($beg -ge 0 -and $end -gt $beg)
    {
        $endStop = $end + $EndMarker.Length
        $before = $content.Substring(0, $beg).TrimEnd()
        $after  = $content.Substring($endStop).TrimStart()
        $new = if ($after.Length -gt 0)
        {
            $before + "`n`n" + $block + "`n`n" + $after + "`n"
        }
        else
        {
            $before + "`n`n" + $block + "`n"
        }
    }
    else
    {
        $docfxIdx = $content.IndexOf('<!-- BEGIN docfx-pages-setup')
        if ($docfxIdx -ge 0)
        {
            $before = $content.Substring(0, $docfxIdx).TrimEnd()
            $after  = $content.Substring($docfxIdx)
            $new = $before + "`n`n" + $block + "`n`n" + $after
        }
        else
        {
            $new = $content.TrimEnd() + "`n`n" + $block + "`n"
        }
    }

    if ($new -eq $content)
    {
        Write-Host "  ==     $packageName (no change)"
        return
    }

    [System.IO.File]::WriteAllText($readme, $new, [System.Text.UTF8Encoding]::new($false))
    $tags = @()
    if ($needInstall) { $tags += 'Install' }
    if ($needUsage)   { $tags += 'Usage'   }
    if ($needLicense) { $tags += 'License' }
    Write-Host ("  OK     $packageName  ($($tags -join '+'))")
}

# ── Single-package mode ──────────────────────────────────────────────
if ($PackageDirectory -ne '')
{
    $resolved = (Resolve-Path -Path $PackageDirectory).Path
    Update-Readme -PackageDir $resolved
    return
}

# ── Sweep ────────────────────────────────────────────────────────────
$candidates = Get-ChildItem -Path $nugetRoot -Directory |
    Where-Object { $_.Name -like 'RetroCoreLabs.*' -or $_.Name -eq '_template' } |
    Where-Object { Test-Path -Path (Join-Path $_.FullName 'README.md') }

if ($Filter -ne '')
{
    $candidates = $candidates | Where-Object { $_.Name -like "*$Filter*" }
}

foreach ($pkg in $candidates)
{
    Update-Readme -PackageDir $pkg.FullName
}

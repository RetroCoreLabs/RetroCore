<#
.SYNOPSIS
Add a self-contained DocFX site to one Nuget package, modelled on the
canonical RetroCore.Abstractions/docfx pattern.

.DESCRIPTION
Each Nuget package will eventually live in its own GitHub repository, so
the DocFX site is per-package and contains NO cross-package references.
This script writes the five canonical files:

  <pkg>/docfx/docfx.json    -- DocFX config; metadata.src points only at
                                 the local csproj
  <pkg>/docfx/index.md      -- landing page
  <pkg>/docfx/toc.yml       -- top-level nav
  <pkg>/docfx/README.md     -- build instructions
  <pkg>/docfx/api/index.md  -- API reference landing
  <pkg>/docfx/.gitignore    -- ignores _site/, generated api/*.yml, obj/

.PARAMETER PackageDirectory
Absolute path to the package root (the directory containing the package's
.sln file).

.PARAMETER Force
Overwrite an existing docfx folder if present.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PackageDirectory,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -Path $PackageDirectory -PathType Container))
{
    throw "Package directory '$PackageDirectory' does not exist."
}

$packageDir = (Resolve-Path -Path $PackageDirectory).Path
$packageName = Split-Path -Leaf $packageDir
$docfxDir = Join-Path $packageDir 'docfx'

if ((Test-Path -Path $docfxDir) -and -not $Force)
{
    throw "docfx folder already exists at '$docfxDir' (pass -Force to overwrite)."
}

# Locate the package's primary src csproj. The convention is
# <pkg>/src/<pkg>.csproj; degrade to the first .csproj under src/ if the
# naming differs.
$srcDir = Join-Path $packageDir 'src'
if (-not (Test-Path -Path $srcDir))
{
    throw "Package '$packageName' has no src/ directory at '$srcDir'."
}

$csprojPath = Join-Path $srcDir "$packageName.csproj"
if (-not (Test-Path -Path $csprojPath))
{
    $candidates = @(Get-ChildItem -Path $srcDir -Filter '*.csproj' -File)
    if ($candidates.Count -ne 1)
    {
        throw "Cannot identify primary csproj for '$packageName' (found $($candidates.Count) candidates in $srcDir)."
    }
    $csprojPath = $candidates[0].FullName
}

$csprojRelative = "src/$(Split-Path -Leaf $csprojPath)"

# Pretty-print the package name as a friendly title -- strip the
# RetroCoreLabs. prefix and add spaces around dots so it reads as a
# sentence in browser tabs.
$friendlyTitle = $packageName -replace '^RetroCoreLabs\.', '' -replace '\.', ' '
$friendlyTitle = "RetroCore $friendlyTitle"

# Create the docfx folder + api subfolder.
New-Item -ItemType Directory -Path $docfxDir -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $docfxDir 'api') -Force | Out-Null

# ── docfx.json ───────────────────────────────────────────────────────────
$docfxJson = @"
{
  "`$schema": "https://raw.githubusercontent.com/dotnet/docfx/main/schemas/docfx.schema.json",
  "metadata": [
    {
      "src": [
        {
          "files": [
            "$csprojRelative"
          ],
          "src": ".."
        }
      ],
      "dest": "api",
      "includePrivateMembers": false,
      "disableGitFeatures": false,
      "disableDefaultFilter": false,
      "noRestore": false,
      "namespaceLayout": "nested",
      "memberLayout": "samePage",
      "allowCompilationErrors": false,
      "outputFormat": "mref"
    }
  ],
  "build": {
    "content": [
      {
        "files": [
          "api/**.yml",
          "api/index.md"
        ]
      },
      {
        "files": [
          "*.md",
          "toc.yml"
        ]
      },
      {
        "files": [
          "docs/**.md",
          "docs/**/toc.yml"
        ]
      }
    ],
    "resource": [
      {
        "files": [
          "images/**"
        ]
      }
    ],
    "output": "_site",
    "globalMetadata": {
      "_appName": "$packageName",
      "_appTitle": "$friendlyTitle",
      "_appFooter": "Copyright (c) 1985-2026 Ronny Hansen — MIT License",
      "_enableSearch": true,
      "_disableContribution": false,
      "_gitContribute": {
        "repo": "https://github.com/RetroCoreLabs/$packageName",
        "branch": "master"
      }
    },
    "template": [
      "default",
      "modern"
    ],
    "postProcessors": [
      "ExtractSearchIndex"
    ],
    "keepFileLink": false,
    "disableGitFeatures": false
  }
}
"@

Set-Content -Path (Join-Path $docfxDir 'docfx.json') -Value $docfxJson -Encoding UTF8 -NoNewline

# ── index.md ────────────────────────────────────────────────────────────
$indexMd = @"
# $packageName

$friendlyTitle.

See the [API reference](api/index.md) for the full surface area exposed by the
``$packageName`` NuGet package.
"@

Set-Content -Path (Join-Path $docfxDir 'index.md') -Value $indexMd -Encoding UTF8

# ── toc.yml ─────────────────────────────────────────────────────────────
$tocYml = @"
- name: Home
  href: index.md
- name: API Reference
  href: api/
  topicHref: api/index.md
"@

Set-Content -Path (Join-Path $docfxDir 'toc.yml') -Value $tocYml -Encoding UTF8

# ── README.md ───────────────────────────────────────────────────────────
$readmeMd = @"
# DocFX configuration

This folder builds the API documentation site for ``$packageName``.
The site is published to GitHub Pages by ``.github/workflows/docs.yml`` on
every push to ``master`` (only after this package moves out of the Azure
DevOps mono-repo into its own GitHub repo).

## Build locally

``````powershell
# One-time
dotnet tool install -g docfx

# Each build (run from the repo root, i.e. the package root)
docfx docfx/docfx.json --serve
``````

The ``--serve`` flag boots a local web server at <http://localhost:8080/>. Drop
the flag for a one-shot build into ``docfx/_site/``.

## Layout

- ``docfx.json`` — DocFX project file. Scans ``../$csprojRelative`` and writes
  YAML metadata into ``api/``, then renders the site to ``_site/``.
- ``index.md`` — landing page.
- ``toc.yml`` — top-level navigation.
- ``api/index.md`` — API reference landing.

## Live URL (after migration to GitHub)

<https://retrocorelabs.github.io/$packageName/>
"@

Set-Content -Path (Join-Path $docfxDir 'README.md') -Value $readmeMd -Encoding UTF8

# ── api/index.md ────────────────────────────────────────────────────────
$apiIndexMd = @"
# API Reference

Auto-generated from the XML documentation embedded in
``$packageName.dll``.

The TOC on the left lists every namespace, type, and member shipped by the
package.
"@

Set-Content -Path (Join-Path $docfxDir 'api' 'index.md') -Value $apiIndexMd -Encoding UTF8

# ── .gitignore ──────────────────────────────────────────────────────────
$gitignore = @"
# DocFX outputs — regenerated on every build
_site/
api/*.yml
api/.manifest
obj/
"@

Set-Content -Path (Join-Path $docfxDir '.gitignore') -Value $gitignore -Encoding UTF8

Write-Host "✓ Wrote docfx site for $packageName to $docfxDir"

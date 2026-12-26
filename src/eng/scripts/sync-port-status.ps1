#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs -- https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#

<#
.SYNOPSIS
    Synchronises src\PORT-STATUS.md from each package's TODO.md status fence.

.DESCRIPTION
    Walks every Nuget\RetroCore.Machines.*\TODO.md and every
    Nuget\RetroCore.Machines.*\TODO.md (the current name root; the PC/XT since
    2026-11-19), extracts the
    first ```status``` fenced block, and rewrites the matching block under
    PORT-STATUS.md's "## In flight" section. Headings and surrounding prose are
    preserved -- only the contents of each ```status``` fence are touched.

    Mappings are by package name: the script reads the `package:` field of each
    TODO's status fence and looks for a matching `### ... -- `<package>` --`
    heading in PORT-STATUS.md.

.PARAMETER Check
    Read-only mode. Reports drift between TODO.md fences and PORT-STATUS.md
    fences, exits 1 if any drift is found. Default behaviour when no parameter
    is supplied.

.PARAMETER Sync
    Rewrites PORT-STATUS.md in place. Use after editing a TODO.md status block
    to push the change into the master index.

.EXAMPLE
    pwsh src\eng\scripts\sync-port-status.ps1
        # Check mode -- prints any drift, non-zero exit if drift exists.

.EXAMPLE
    pwsh src\eng\scripts\sync-port-status.ps1 -Sync
        # Writes PORT-STATUS.md from current TODO.md fences.

.NOTES
    Required after any change under Nuget\RetroCore.Machines.*\
    or Nuget\RetroCore.Machines.*\
    per CLAUDE.md "PORT-STATUS sync" rule.
#>

[CmdletBinding(DefaultParameterSetName = 'Check')]
param(
    [Parameter(ParameterSetName = 'Check')]
    [switch]$Check,

    [Parameter(ParameterSetName = 'Sync')]
    [switch]$Sync
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$nugetRoot = Join-Path $repoRoot 'Nuget'
$portStatusPath = Join-Path $nugetRoot 'PORT-STATUS.md'

if (-not (Test-Path $portStatusPath)) {
    Write-Error "PORT-STATUS.md not found at $portStatusPath"
    exit 2
}

function Read-StatusFence {
    param([string]$Path)

    $text = Get-Content -Raw -Path $Path
    if ($null -eq $text) { return $null }

    # Match the FIRST ```status ... ``` fence in the file.
    $pattern = '(?ms)^```status\s*\r?\n(.*?)\r?\n```'
    $match = [regex]::Match($text, $pattern)
    if (-not $match.Success) { return $null }

    $body = $match.Groups[1].Value.TrimEnd()

    # Parse fields. We need at least 'package:' to map back to PORT-STATUS.md.
    $packageLine = [regex]::Match($body, '(?m)^\s*package:\s*(.+?)\s*$')
    if (-not $packageLine.Success) { return $null }

    return [pscustomobject]@{
        Package = $packageLine.Groups[1].Value.Trim()
        Body    = $body
        Path    = $Path
    }
}

function Get-AllTodoFences {
    $todoFiles = Get-ChildItem -Path $nugetRoot -Filter 'TODO.md' -Recurse -File |
        Where-Object { $_.FullName -match '(RetroCoreLabs\.Emulation\.Machines|RetroCore\.Machines)\.[^\\/]+\\TODO\.md$' }

    $result = New-Object System.Collections.Generic.List[object]
    foreach ($file in $todoFiles) {
        $fence = Read-StatusFence -Path $file.FullName
        if ($null -ne $fence) {
            $result.Add($fence)
        }
    }
    return $result
}

function Replace-PortStatusFence {
    param(
        [string]$PortStatusText,
        [string]$Package,
        [string]$NewBody
    )

    # Line-based search. Avoids regex escaping headaches with backticks in
    # PowerShell string literals. Find a `### ... `<package>` ...` heading,
    # then the next ```status fence below it, capture its body, replace.
    $lines = $PortStatusText -split "`r?`n"
    $backtickPackage = '`' + $Package + '`'

    $headingIdx = -1
    for ($i = 0; $i -lt $lines.Length; $i++) {
        if ($lines[$i].StartsWith('### ') -and $lines[$i].Contains($backtickPackage)) {
            $headingIdx = $i
            break
        }
    }
    if ($headingIdx -lt 0) {
        return @{ Updated = $false; Text = $PortStatusText; OldBody = $null }
    }

    # Walk down looking for the next ```status fence opening line.
    $openIdx = -1
    for ($i = $headingIdx + 1; $i -lt $lines.Length; $i++) {
        # Stop at next `###` heading -- means no fence under this section.
        if ($lines[$i].StartsWith('### ') -or $lines[$i].StartsWith('## ')) { break }
        if ($lines[$i].Trim() -eq '```status') {
            $openIdx = $i
            break
        }
    }
    if ($openIdx -lt 0) {
        return @{ Updated = $false; Text = $PortStatusText; OldBody = $null }
    }

    # Walk down looking for the matching closing ``` fence.
    $closeIdx = -1
    for ($i = $openIdx + 1; $i -lt $lines.Length; $i++) {
        if ($lines[$i].Trim() -eq '```') {
            $closeIdx = $i
            break
        }
    }
    if ($closeIdx -lt 0) {
        return @{ Updated = $false; Text = $PortStatusText; OldBody = $null }
    }

    # Extract old body (lines strictly between the fences).
    $oldBodyLines = $lines[($openIdx + 1)..($closeIdx - 1)]
    $oldBody = ($oldBodyLines -join "`r`n").TrimEnd()
    $newBodyNorm = $NewBody.TrimEnd()

    # Whitespace-tolerant comparison: trim trailing whitespace on every line,
    # normalise line endings. Avoids spurious drift from invisible diffs.
    $oldKey = (($oldBody -split "`r?`n" | ForEach-Object { $_.TrimEnd() }) -join "`n")
    $newKey = (($newBodyNorm -split "`r?`n" | ForEach-Object { $_.TrimEnd() }) -join "`n")
    if ($oldKey -eq $newKey) {
        return @{ Updated = $false; Text = $PortStatusText; OldBody = $oldBody; AlreadyInSync = $true }
    }

    # Splice: keep lines [0..openIdx], insert new body, keep lines [closeIdx..end].
    $newBodyLines = $newBodyNorm -split "`r?`n"
    $head = $lines[0..$openIdx]
    $tail = $lines[$closeIdx..($lines.Length - 1)]
    $newLines = @($head) + @($newBodyLines) + @($tail)
    $newText = $newLines -join "`r`n"

    return @{ Updated = $true; Text = $newText; OldBody = $oldBody }
}

# ---------------------------------------------------------------------------
# Collect TODO fences.
# ---------------------------------------------------------------------------

$fences = Get-AllTodoFences
if ($fences.Count -eq 0) {
    Write-Warning "No Machines.*/TODO.md status fences found under $nugetRoot."
    exit 0
}

$portStatusText = Get-Content -Raw -Path $portStatusPath

$updates = New-Object System.Collections.Generic.List[object]
$unmapped = New-Object System.Collections.Generic.List[string]
$inSync = New-Object System.Collections.Generic.List[string]

foreach ($fence in $fences) {
    $result = Replace-PortStatusFence -PortStatusText $portStatusText -Package $fence.Package -NewBody $fence.Body

    if (-not $result.Updated -and -not $result.ContainsKey('OldBody')) {
        # No matching heading found.
        $unmapped.Add($fence.Package)
        continue
    }

    if ($result.Updated) {
        $updates.Add([pscustomobject]@{
            Package = $fence.Package
            Path    = $fence.Path
            OldBody = $result.OldBody
            NewBody = $fence.Body
        })
        $portStatusText = $result.Text
    }
    elseif ($result.ContainsKey('AlreadyInSync') -and $result.AlreadyInSync) {
        $inSync.Add($fence.Package)
    }
}

# ---------------------------------------------------------------------------
# Report.
# ---------------------------------------------------------------------------

Write-Output ""
Write-Output "PORT-STATUS sync report"
Write-Output "-----------------------"
Write-Output ("  In-sync packages:  {0}" -f $inSync.Count)
Write-Output ("  Drifted packages:  {0}" -f $updates.Count)
Write-Output ("  Unmapped packages: {0}" -f $unmapped.Count)
Write-Output ""

if ($inSync.Count -gt 0) {
    Write-Output "In sync:"
    foreach ($pkg in $inSync) { Write-Output "  - $pkg" }
    Write-Output ""
}

if ($updates.Count -gt 0) {
    Write-Output "Drifted (TODO.md status differs from PORT-STATUS.md):"
    foreach ($u in $updates) {
        Write-Output ""
        Write-Output ("  Package: {0}" -f $u.Package)
        Write-Output ("  TODO:    {0}" -f $u.Path)
        Write-Output "  --- PORT-STATUS.md currently ---"
        foreach ($line in ($u.OldBody -split "`r?`n")) { Write-Output "    $line" }
        Write-Output "  --- TODO.md says ---"
        foreach ($line in ($u.NewBody -split "`r?`n")) { Write-Output "    $line" }
    }
    Write-Output ""
}

if ($unmapped.Count -gt 0) {
    Write-Output "Unmapped (status fence in TODO.md but no '### ... -- ``<package>`` --' heading in PORT-STATUS.md):"
    foreach ($pkg in $unmapped) { Write-Output "  - $pkg" }
    Write-Output ""
    Write-Output "  -> Either add an In-flight section for these in PORT-STATUS.md, or"
    Write-Output "     move them out of 'Already done' if they have an active status fence."
    Write-Output ""
}

# ---------------------------------------------------------------------------
# Apply or report-only.
# ---------------------------------------------------------------------------

if ($Sync) {
    if ($updates.Count -gt 0) {
        Set-Content -Path $portStatusPath -Value $portStatusText -NoNewline
        Write-Output ("Wrote {0} updated fence(s) to {1}." -f $updates.Count, $portStatusPath)
    }
    else {
        Write-Output "Nothing to write -- PORT-STATUS.md is already in sync with all mapped TODO.md fences."
    }
    if ($unmapped.Count -gt 0) {
        Write-Output "WARNING: $($unmapped.Count) unmapped package(s) still need manual reconciliation (see above)."
        exit 1
    }
    exit 0
}

# Default = Check mode.
if ($updates.Count -gt 0 -or $unmapped.Count -gt 0) {
    Write-Output "Drift detected. Re-run with -Sync to rewrite mapped fences automatically; unmapped packages still need a manual edit."
    exit 1
}

Write-Output "PORT-STATUS.md is in sync with all Machines.*/TODO.md status fences."
exit 0

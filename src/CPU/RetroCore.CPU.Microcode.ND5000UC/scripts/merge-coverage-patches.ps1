# Folds the per-category adjudication patches (docs\coverage-patches\*.json) into the master
# coverage matrix as per-file `auditRows`, plus a rollup count. Idempotent: re-running replaces
# the auditRows from the current patches. The auto-derived signals (caseCount/variants/status
# flags) are left untouched - only the human/agent adjudication is merged in.

param(
  [string]$Matrix     = 'E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\COVERAGE-AUDIT-MATRIX.json',
  [string]$PatchesDir = 'E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\coverage-patches'
)

$m = Get-Content $Matrix -Raw | ConvertFrom-Json

# Collect all patch rows keyed by file. A patch is EITHER a bare array of rows OR an object with
# a `rows` array (some agents used the object-with-metadata schema) - accept both.
$rowsByFile = @{}
foreach ($p in (Get-ChildItem -Path $PatchesDir -Filter '*.json' | Sort-Object Name)) {
  $parsed = Get-Content $p.FullName -Raw | ConvertFrom-Json
  if ($parsed -is [System.Array]) { $rows = $parsed }
  elseif ($null -ne $parsed.rows) { $rows = $parsed.rows }
  else {
    # fall back to the first array-valued property on the object
    $rows = @()
    foreach ($prop in $parsed.PSObject.Properties) { if ($prop.Value -is [System.Array]) { $rows = $prop.Value; break } }
  }
  foreach ($r in $rows) {
    $f = "$($r.file)"
    if (-not $rowsByFile.ContainsKey($f)) { $rowsByFile[$f] = @() }
    $rowsByFile[$f] += $r
  }
}

$verified = 0; $open = 0; $blind = 0; $bcd = 0; $filesTouched = 0
foreach ($ins in $m.instructions) {
  if ($rowsByFile.ContainsKey($ins.file)) {
    $rows = $rowsByFile[$ins.file]
    $ins | Add-Member -NotePropertyName auditRows -NotePropertyValue $rows -Force
    # File-level rollup adjudication: VERIFIED only if at least one VERIFIED row and NO undocumented
    # gap; otherwise reflect the most-severe open state so the file stays honestly non-green.
    $hasVer = $false; $hasOpen = $false; $hasBlind = $false; $hasBcd = $false
    foreach ($r in $rows) {
      switch ("$($r.adjudication)") {
        'VERIFIED'        { $hasVer = $true;   $verified++ }
        'OPEN'            { $hasOpen = $true;  $open++ }
        'BLIND-SPOT'      { $hasBlind = $true; $blind++ }
        'BCD-OTHER-AGENT' { $hasBcd = $true;   $bcd++ }
        default           { $hasOpen = $true;  $open++ }
      }
    }
    $status = if ($hasOpen) { 'OPEN' } elseif ($hasBlind) { 'BLIND-SPOT' } elseif ($hasBcd) { 'BCD-OTHER-AGENT' } elseif ($hasVer) { 'VERIFIED' } else { 'PENDING' }
    $ins.adjudication = $status
    $filesTouched++
  }
}

$m | Add-Member -NotePropertyName auditRollup -NotePropertyValue ([ordered]@{
  filesAudited = $filesTouched
  verifiedRows = $verified
  openRows     = $open
  blindSpotRows = $blind
  bcdOtherAgentRows = $bcd
}) -Force

$m | ConvertTo-Json -Depth 9 | Set-Content -Path $Matrix -Encoding UTF8
Write-Host "Merged patches into $Matrix"
Write-Host "  files audited=$filesTouched  VERIFIED rows=$verified  OPEN=$open  BLIND-SPOT=$blind  BCD-other=$bcd"

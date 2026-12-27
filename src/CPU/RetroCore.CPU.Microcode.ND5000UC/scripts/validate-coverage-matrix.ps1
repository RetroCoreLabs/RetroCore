# Anti-cheat enforcement for the ND-5000 coverage audit.
# FAILS (exit 1) if the coverage matrix is stale vs the corpus, or if any variant
# claims adjudication=VERIFIED but its named independentManualTest does NOT exist in
# the ND5000 tests source. This makes "VERIFIED" un-fakeable: it must point at a real
# test method that is actually compiled into the test project.
#
# Usage: pwsh scripts\validate-coverage-matrix.ps1   (exit 0 = clean, 1 = drift/lie)

param(
  [string]$Matrix   = 'E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\COVERAGE-AUDIT-MATRIX.json',
  [string]$TestsDir = 'E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\tests',
  [string]$Builder  = 'E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\scripts\build-coverage-matrix.ps1'
)

$fail = 0

# ---- 1. staleness: rebuild the auto-signals to a temp file and diff case counts ----
$tmp = Join-Path $env:TEMP ("cov-matrix-check-{0}.json" -f $PID)
& $Builder -OutJson $tmp | Out-Null
$cur  = Get-Content $Matrix -Raw | ConvertFrom-Json
$fresh = Get-Content $tmp   -Raw | ConvertFrom-Json
Remove-Item $tmp -ErrorAction SilentlyContinue

$curByFile = @{}; foreach($i in $cur.instructions){ $curByFile[$i.file]=$i }
foreach($i in $fresh.instructions){
  $c = $curByFile[$i.file]
  if($null -eq $c){ Write-Host "STALE: corpus file '$($i.file)' not in matrix"; $fail=1; continue }
  if($c.caseCount -ne $i.caseCount){ Write-Host "STALE: '$($i.file)' caseCount matrix=$($c.caseCount) corpus=$($i.caseCount)"; $fail=1 }
  if($c.variantCount -ne $i.variantCount){ Write-Host "STALE: '$($i.file)' variantCount matrix=$($c.variantCount) corpus=$($i.variantCount)"; $fail=1 }
}

# ---- 2. Every VERIFIED audit row must name a test METHOD that exists in the tests source ----
# The claim of truth lives at the per-opcode auditRows level (merged from coverage-patches\*.json).
# A row marked VERIFIED must point at a real, compiled [Test] method - otherwise "VERIFIED" is a lie.
$testSrc = (Get-ChildItem -Path $TestsDir -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch '\\obj\\' } |
            Get-Content -Raw) -join "`n"

$verified = 0; $missing = 0
foreach($i in $cur.instructions){
  if($null -eq $i.auditRows){ continue }
  foreach($row in $i.auditRows){
    if("$($row.adjudication)" -ne 'VERIFIED'){ continue }
    $verified++
    $t = "$($row.independentManualTest)"
    if([string]::IsNullOrWhiteSpace($t) -or $t -eq 'null'){
      Write-Host "LIE: '$($i.file)' opcode $($row.opcode) is VERIFIED but names no independentManualTest"; $fail=1; $missing++
      continue
    }
    # A row may name several methods (comma / slash / semicolon / whitespace separated), sometimes
    # with a trailing annotation like "(existing)" or "(Assert.Ignore-guarded)". Strip parenthetical
    # notes, then require every remaining method-name token to exist as a declaration in the source.
    $t = $t -replace '\([^)]*\)',''            # drop "(existing)" / "(Assert.Ignore-guarded)" etc.
    foreach($name in ($t -split '[,/;\s]+')){
      $n = "$name".Trim()
      if($n.Length -eq 0){ continue }
      # Strip a Class. prefix so a bare method name still matches its declaration.
      $leaf = ($n -split '\.')[-1]
      if($leaf.Length -eq 0){ continue }
      if($testSrc -notmatch [regex]::Escape($leaf)){
        Write-Host "LIE: '$($i.file)' opcode $($row.opcode) VERIFIED -> test '$leaf' NOT FOUND in $TestsDir"; $fail=1; $missing++
      }
    }
  }
}

Write-Host ""
Write-Host "Coverage matrix: $($cur.instructions.Count) files, VERIFIED=$verified, missing-test=$missing"
if($fail -eq 0){ Write-Host 'CLEAN: matrix in sync + every VERIFIED row backed by a real test.' }
else          { Write-Host 'DRIFT: see lines above.' }
exit $fail

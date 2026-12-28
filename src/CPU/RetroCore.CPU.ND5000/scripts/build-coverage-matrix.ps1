# Builds the ND-5000 coverage-audit matrix from the real corpus. DETERMINISTIC, no assumptions.
# For every Comprehensive corpus file it records, per leading-opcode variant:
#   caseCount, edge-input signals, which of Z/S/C/O are ever SET and ever CLEAR in the golden,
#   whether memory operands are exercised, whether registers are seeded before, and whether any
#   negative/trap case is present. Output: a JSON the agent phase fills in with manual-adjudication.

# The corpus is not in this repository. The environment variable ND500_CORPUS, or -CorpusDir, names
# its folder; without them it is looked for under the current folder.
param(
  [string]$CorpusDir = $(if ($env:ND500_CORPUS) { $env:ND500_CORPUS } else { 'Emulated.Tests.ND500\TestData\JsonTests\Comprehensive' }),
  [string]$OutJson   = (Join-Path $PSScriptRoot '..\docs\COVERAGE-AUDIT-MATRIX.json')
)

# Status bit positions in ND-500 ST word (Registers.ST): Z=5 C=6 S=7 O=9.
$bitZ = 5; $bitC = 6; $bitS = 7; $bitO = 9
function TestBit([long]$v,[int]$p){ return (($v -shr $p) -band 1) -eq 1 }

$files = Get-ChildItem -Path $CorpusDir -Filter '*.json' | Sort-Object Name
$result = @()

foreach ($f in $files) {
  $cases = Get-Content $f.FullName -Raw | ConvertFrom-Json
  if ($null -eq $cases) { continue }
  # group by leading opcode (variant). Two-byte form when first byte >= 0xFC.
  $variants = @{}
  $usesRam = $false
  $seedsRegs = $false
  $hasNegName = $false
  $hasTrapName = $false
  foreach ($c in $cases) {
    $b = $c.bytes
    if ($b.Count -eq 0) { continue }
    if ($b[0] -ge 0xFC -and $b.Count -gt 1) { $op = ('0x{0:X2}{1:X2}' -f $b[0],$b[1]) }
    else { $op = ('0x{0:X2}' -f $b[0]) }
    if (-not $variants.ContainsKey($op)) {
      $variants[$op] = [ordered]@{ opcode=$op; cases=0; zSet=$false; zClr=$false; cSet=$false; cClr=$false; sSet=$false; sClr=$false; oSet=$false; oClr=$false }
    }
    $v = $variants[$op]
    $v.cases++
    $st = 0L
    if ($c.final -and $c.final.regs -and ($null -ne $c.final.regs.st)) { $st = [long]$c.final.regs.st }
    if (TestBit $st $bitZ) { $v.zSet=$true } else { $v.zClr=$true }
    if (TestBit $st $bitC) { $v.cSet=$true } else { $v.cClr=$true }
    if (TestBit $st $bitS) { $v.sSet=$true } else { $v.sClr=$true }
    if (TestBit $st $bitO) { $v.oSet=$true } else { $v.oClr=$true }
    if ($c.initial.ram -and $c.initial.ram.Count -gt 0) { $usesRam=$true }
    if ($c.final.ram   -and $c.final.ram.Count   -gt 0) { $usesRam=$true }
    if ($c.initial.regs) {
      $names = $c.initial.regs.PSObject.Properties.Name
      foreach ($n in $names) { if ($n -ne 'pc' -and $n -ne 'st') { $seedsRegs=$true } }
    }
    $nm = "$($c.name)".ToLower()
    if ($nm -match 'neg|-1|min|illegal|invalid') { $hasNegName=$true }
    if ($nm -match 'trap|overflow|iov|ios|divzero|div0|by zero|by-zero') { $hasTrapName=$true }
  }
  $row = [ordered]@{
    file       = $f.Name
    mnemonic   = ($f.BaseName -replace '^[^_]*_','')
    category   = ($f.BaseName -split '_')[0]
    caseCount  = ($cases | Measure-Object).Count
    variantCount = $variants.Count
    variants   = @($variants.Values)
    usesMemory = $usesRam
    seedsRegistersBefore = $seedsRegs
    hasNegativeInputCases = $hasNegName
    hasTrapOverflowCases  = $hasTrapName
    # Filled in by the agent-validation phase (NOT auto-derivable):
    independentManualTest = $null   # name of a hard-asserting manual-derived test, or null
    corpusIsFunctionalGenerated = $true
    sweepBucket = $null             # match/diverge/unsupported summary, filled from sweep run
    adjudication = 'PENDING'        # PENDING / VERIFIED / BLIND-SPOT / OPEN
    notes = ''
  }
  $result += $row
}

$out = [ordered]@{
  generatedFrom = $CorpusDir
  totalFiles = $files.Count
  totalCases = ($result | Measure-Object -Property caseCount -Sum).Sum
  legend = 'zSet/zClr etc = did any golden case leave that status bit SET / CLEAR. If only one is true, that bit is under-tested for this variant.'
  instructions = $result
}
$out | ConvertTo-Json -Depth 8 | Set-Content -Path $OutJson -Encoding UTF8
Write-Host "Wrote $OutJson : $($files.Count) files, $($out.totalCases) cases."

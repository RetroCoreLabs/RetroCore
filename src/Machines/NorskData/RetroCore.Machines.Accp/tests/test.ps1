# test.ps1 - build + test with the discipline this box requires, in one command.
#
#   .\test.ps1                     # full suite
#   .\test.ps1 -Filter Sweep       # filtered (FullyQualifiedName~<filter>)
#
# WHY THIS EXISTS (do not "simplify" it away):
#  - Full-solution builds OOM on this box -> single project, shared compilation off.
#  - A FAILED build silently runs the PREVIOUS binary and reports green - this bit us
#    twice (see AI-FRICTION-REVIEW-2026-08-08.md in ND5000UC). The hard-stop below is
#    the guard: no test may run unless THIS build succeeded.
#  - dotnet build/test leave MSBuild + VBCSCompiler hosts holding the DLLs, which makes
#    the NEXT build silently keep old binaries -> always shut down and verify.
param(
    [string]$Filter = ""
)
$ErrorActionPreference = 'Stop'
$proj = Join-Path $PSScriptRoot 'RetroCore.Machines.Accp.Tests.csproj'

dotnet build $proj -v q --nologo /p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) {
    Write-Error "BUILD FAILED (exit $LASTEXITCODE) - tests NOT run. Any test output you are looking at is from a STALE binary."
    exit 1
}

$resultsDir = Join-Path $PSScriptRoot 'TestResults'
$testArgs = @('test', $proj, '--no-build', '--logger', 'trx;LogFileName=result.trx', '--results-directory', $resultsDir)
if ($Filter -ne "") { $testArgs += @('--filter', "FullyQualifiedName~$Filter") }
& dotnet @testArgs
$testExit = $LASTEXITCODE

dotnet build-server shutdown | Out-Null
$left = Get-CimInstance Win32_Process -Filter "Name='MSBuild.exe' OR Name='VBCSCompiler.exe'" -ErrorAction SilentlyContinue
if ($left) { Write-Warning "Leftover build hosts still running (check their command lines before killing - other repos use dotnet too):"; $left | ForEach-Object { Write-Warning ("  PID {0}: {1}" -f $_.ProcessId, $_.CommandLine) } }

# --- Known-red adjudication (see repo scripts\Assert-KnownRed.ps1) -------------------------
# A FULL run's exit code is permanently 1 here because of DELIBERATE red tests; that is why
# "green" used to be read from stdout instead of the exit code. This converts it to a real
# verdict: exit 0 ONLY when the failing set == the documented known reds (known-red.txt).
# A filtered run keeps its own raw exit (its red set is not the full baseline).
if ($Filter -eq "") {
    $root = $PSScriptRoot
    while ($root -and -not (Test-Path (Join-Path $root 'scripts\Assert-KnownRed.ps1'))) { $root = Split-Path $root -Parent }
    if ($root) {
        & (Join-Path $root 'scripts\Assert-KnownRed.ps1') -TrxPath (Join-Path $resultsDir 'result.trx') -BaselinePath (Join-Path $PSScriptRoot 'known-red.txt') -RawExit $testExit
        exit $LASTEXITCODE
    }
}

exit $testExit

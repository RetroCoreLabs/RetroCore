# Run every Cli.* unit + integration test suite in Release.
# Exits non-zero if any suite fails.

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$tests = @(
    "$root\RetroCore.Commands\tests\RetroCore.Commands.Tests.csproj",
    "$root\RetroCore.Commands.Scripting\tests\RetroCore.Commands.Scripting.Tests.csproj",
    "$root\RetroCore.Commands.Console\tests\RetroCore.Commands.Console.Tests.csproj",
    "$root\RetroCore.Commands.Console.Spectre\tests\RetroCore.Commands.Console.Spectre.Tests.csproj",
    "$root\RetroCore.Commands.BuiltIn\tests\RetroCore.Commands.BuiltIn.Tests.csproj",
    "$root\RetroCore.Cli.IntegrationTests\tests\RetroCore.Cli.IntegrationTests.csproj"
)

$failed = 0
$totalPassed = 0
foreach ($p in $tests) {
    $name = Split-Path -Leaf $p
    Write-Host "=== $name ===" -ForegroundColor Cyan
    $output = & dotnet test $p -c Release --nologo 2>&1
    $line = $output | Select-String -Pattern '(Passed!|Failed!)' | Select-Object -Last 1
    if ($line) {
        Write-Host $line.Line
        if ($line.Line -match 'Passed:\s*(\d+)') { $totalPassed += [int]$Matches[1] }
    }
    if ($LASTEXITCODE -ne 0) { $failed++ }
}

Write-Host ""
Write-Host "Total passed: $totalPassed" -ForegroundColor Green
if ($failed -gt 0) {
    Write-Host "$failed suite(s) failed" -ForegroundColor Red
    exit 1
} else {
    Write-Host "All suites green." -ForegroundColor Green
}

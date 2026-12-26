<#
.SYNOPSIS
    Fetch and build the test386.asm CPU test ROMs for Test386RomTests.

.DESCRIPTION
    test386.asm (github.com/barotto/test386.asm, GPL-3) is a ROM that tests an 80386 or later
    CPU. It is not checked in: this script fetches a fixed commit, sets the two ports the
    test reads, and builds the 64 KB and the 128 KB ROM with NASM (run in WSL, since NASM is
    not installed on Windows here).

    Settings changed from the defaults in src/configuration.asm:
     - POST_PORT 0x190 (the default, kept): the progress code of each test.
     - OUT_PORT 0xE9: the text results of test 0xEE, one character per OUT.
     - ROM128 1 for the 128 KB build only (it adds test 0x22, task switching).

    Output, in %LOCALAPPDATA%\RetroCore\test386:
     - test386.bin, test386.lst (64 KB ROM and its listing)
     - test386-128.bin, test386-128.lst (128 KB ROM and its listing)
     - test386-EE-reference.txt (the expected results of test 0xEE)
     - source\ (the fetched source)

.PARAMETER Commit
    The test386.asm commit to build. Default: the one the tests were written against.
#>
param(
    [string]$Commit = 'cfd052d'
)

$ErrorActionPreference = 'Stop'

$out = Join-Path $env:LOCALAPPDATA 'RetroCore\test386'
$src = Join-Path $out 'source'
New-Item -ItemType Directory -Force $out | Out-Null

if (Test-Path $src) {
    Remove-Item -Recurse -Force $src
}
git clone -q https://github.com/barotto/test386.asm.git $src
if ($LASTEXITCODE -ne 0) { throw 'git clone failed' }
git -C $src checkout -q $Commit
if ($LASTEXITCODE -ne 0) { throw "commit $Commit not found" }

$config = Join-Path $src 'src\configuration.asm'

function Set-Config([string]$name, [string]$value) {
    $text = [System.IO.File]::ReadAllText($config)
    $pattern = "(?m)^$name equ .*$"
    if ($text -notmatch $pattern) { throw "$name not found in configuration.asm" }
    $text = [System.Text.RegularExpressions.Regex]::Replace($text, $pattern, "$name equ $value")
    [System.IO.File]::WriteAllText($config, $text)
}

function Build([string]$name) {
    $wslSrc = (wsl.exe wslpath -a ($src -replace '\\', '/')) -replace "`0", ''
    $wslSrc = $wslSrc.Trim()
    wsl.exe -e sh -c "cd '$wslSrc' && nasm -i./src/ -f bin src/test386.asm -w-all -l $name.lst -o $name.bin"
    if ($LASTEXITCODE -ne 0) { throw "nasm failed for $name" }
    Copy-Item (Join-Path $src "$name.bin") $out -Force
    Copy-Item (Join-Path $src "$name.lst") $out -Force
}

Set-Config 'POST_PORT' '0x190'
Set-Config 'OUT_PORT' '0xE9'
Set-Config 'ROM128' '0'
Build 'test386'
Set-Config 'ROM128' '1'
Build 'test386-128'
Copy-Item (Join-Path $src 'test386-EE-reference.txt') $out -Force

Get-ChildItem $out -File | Format-Table Name, Length

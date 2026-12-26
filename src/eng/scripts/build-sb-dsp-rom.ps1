#
# SPDX-License-Identifier: MIT
# Copyright (c) 1985-2026 Ronny Hansen
# RetroCore Labs -- https://github.com/RetroCoreLabs
# RetroCore -- Emulating yesterday's technology with today's code
#

<#
.SYNOPSIS
    Builds the Sound Blaster 2.0 DSP program (sbv202.bin) on this machine, from the published
    listing, and puts it where the PC machines look for it.

.DESCRIPTION
    The Sound Blaster 2.0 card (RetroCore.Chips.Creative, card id sb20) runs Creative's own DSP
    program, version 2.02, on an emulated 8051. That program is Creative's code. The only public
    copy is an 8051 assembly listing read from a real chip by Eric Schlaepfer:
    https://github.com/schlae/sb-firmware (sbv202.asm). That repository carries no licence, so
    neither the listing nor the assembled bytes are in the RetroCore repository. This script
    fetches both tools and listing on your machine and builds the file there:

      1. downloads sbv202.asm from sb-firmware at a fixed commit;
      2. downloads the source of the as31 8051 assembler (BSD licence) at a fixed commit and
         compiles it with gcc (on Windows inside WSL, because as31 uses POSIX calls that the
         Windows C library does not have);
      3. assembles the listing to a 4096-byte binary;
      4. checks the result against the known fingerprint (MD5 e49590b0d13897cfa5cc8844533922f7,
         SHA-1 b3a03c38395af16a1885e30c272bf8ac8c44f7b8) and refuses anything else;
      5. copies it to <machines folder>\IsaCards\ROMs\sb20\sbv202.bin, the ROM folder shared by
         every PC model (the machines also search their own ROMs folder and every folder under it).

    Everything downloaded goes into a new folder under the system temp folder, which is deleted
    at the end.

.PARAMETER Destination
    The file to write. Default: the shared PC card ROM folder named above. The machines folder is
    the one the emulator uses, Machines in the RetroCore data folder. The data folder is, on every
    operating system: the folder the environment variable RETROCORE_HOME names when it is set; else
    the folder the pointer file RetroCore/data-root.json in your user folder names; else the
    folder RetroCore in your user folder itself.

.PARAMETER As31
    Use an as31 you already have (its path) instead of building one.

.EXAMPLE
    pwsh src\eng\scripts\build-sb-dsp-rom.ps1
#>

[CmdletBinding()]
param(
    [string]$Destination,
    [string]$As31
)

$ErrorActionPreference = 'Stop'

# The two sources, pinned so the bytes are always the same.
$FirmwareCommit = 'a45580807f0aaec4469977e6b8a9d32f060319c9'
$FirmwareUrl = "https://raw.githubusercontent.com/schlae/sb-firmware/$FirmwareCommit/sbv202.asm"
$As31Commit = '4d2286073c0c590c44c08567c4dc033b97d17749'
$As31Url = "https://github.com/lhondareyte/as31/archive/$As31Commit.zip"
$ExpectedMd5 = 'e49590b0d13897cfa5cc8844533922f7'
$ExpectedSha1 = 'b3a03c38395af16a1885e30c272bf8ac8c44f7b8'
$ExpectedSize = 4096

function Get-MachinesRoot {
    # The same folder the programs and the tests use, by the one rule of the C# code
    # (RetroCorePaths.ResolveUserDataRoot, 2026-12-26), the same on every operating system:
    #   1. the folder the environment variable RETROCORE_HOME names, when it is set and not empty;
    #   2. else the data root the pointer file %USERPROFILE%\RetroCore\data-root.json names
    #      ({"dataRoot": "..."}; house UI guide section 17, it replaced the RETROCORE_ROOT
    #      environment variable on 2026-12-04);
    #   3. else, with no pointer file, the folder RetroCore in the user's folder itself.
    # A pointer file that is there but names no folder is an error, as in the C# code: it is never
    # passed over. (Until 2026-12-26 step 3 here was a folder of its own per operating system:
    # Documents\RetroCore, ~/Library/Application Support/RetroCore, $XDG_DATA_HOME/retrocore.)
    if ($env:RETROCORE_HOME -and $env:RETROCORE_HOME.Trim()) {
        $fromVariable = $env:RETROCORE_HOME.Trim().Trim('"').Trim()
        if (-not [System.IO.Path]::IsPathFullyQualified($fromVariable)) {
            throw "The environment variable RETROCORE_HOME must name the RetroCore data folder by its full path; it is set to '$($env:RETROCORE_HOME)'."
        }
        return Join-Path $fromVariable 'Machines'
    }
    $fixedFolder = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'RetroCore'
    $pointer = Join-Path $fixedFolder 'data-root.json'
    if (Test-Path -LiteralPath $pointer) {
        $dataRoot = (Get-Content -Raw -LiteralPath $pointer | ConvertFrom-Json).dataRoot
        if (-not $dataRoot -or -not [System.IO.Path]::IsPathFullyQualified([string]$dataRoot)) {
            throw "The RetroCore pointer file $pointer names no data folder by its full path. Mend the file, delete it, or set RETROCORE_HOME."
        }
        return Join-Path $dataRoot 'Machines'
    }
    return Join-Path $fixedFolder 'Machines'
}

function Get-Hash([string]$path, [string]$algorithm) {
    return (Get-FileHash -LiteralPath $path -Algorithm $algorithm).Hash.ToLowerInvariant()
}

# Turns a Windows path into the path WSL sees (C:\a\b -> /mnt/c/a/b).
function ConvertTo-WslPath([string]$path) {
    $out = & wsl.exe wslpath -a ($path -replace '\\', '/')
    if ($LASTEXITCODE -ne 0) { throw "wslpath could not convert $path" }
    return $out.Trim()
}

if (-not $Destination) {
    $Destination = Join-Path (Get-MachinesRoot) (Join-Path 'IsaCards' (Join-Path 'ROMs' (Join-Path 'sb20' 'sbv202.bin')))
}

$onWindows = ($IsWindows -or $env:OS -eq 'Windows_NT')
$work = Join-Path ([IO.Path]::GetTempPath()) ('retrocore-sbdsp-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $asm = Join-Path $work 'sbv202.asm'
    Write-Host "Downloading sbv202.asm (sb-firmware $FirmwareCommit)"
    Invoke-WebRequest -Uri $FirmwareUrl -OutFile $asm -UseBasicParsing

    $bin = Join-Path $work 'sbv202.bin'
    if ($As31) {
        Write-Host "Assembling with $As31"
        Push-Location $work
        try { & $As31 -Fbin sbv202.asm | Out-Null } finally { Pop-Location }
        if ($LASTEXITCODE -ne 0) { throw "as31 failed (exit $LASTEXITCODE)" }
    }
    else {
        Write-Host "Downloading as31 ($As31Commit)"
        $zip = Join-Path $work 'as31.zip'
        Invoke-WebRequest -Uri $As31Url -OutFile $zip -UseBasicParsing
        Expand-Archive -LiteralPath $zip -DestinationPath $work
        $src = Join-Path $work "as31-$As31Commit\as31"
        Copy-Item -LiteralPath $asm -Destination $src
        # VERSION comes from the autoconf build, which is skipped here.
        $build = 'gcc -O1 -w -DVERSION=''"2.3"'' -o as31 as31.c emitter.c lexer.c parser.c symbol.c run.c && ./as31 -Fbin sbv202.asm > /dev/null'
        if ($onWindows) {
            if (-not (Get-Command wsl.exe -ErrorAction SilentlyContinue)) {
                throw 'as31 needs a POSIX C library to build. Install WSL with gcc (sudo apt install gcc), or pass -As31 with an as31 you have.'
            }
            Write-Host 'Building as31 and assembling inside WSL'
            & wsl.exe -e sh -c "cd '$(ConvertTo-WslPath $src)' && $build"
        }
        else {
            Write-Host 'Building as31 and assembling'
            & sh -c "cd '$src' && $build"
        }
        if ($LASTEXITCODE -ne 0) { throw "building or running as31 failed (exit $LASTEXITCODE)" }
        Copy-Item -LiteralPath (Join-Path $src 'sbv202.bin') -Destination $bin
    }

    $size = (Get-Item -LiteralPath $bin).Length
    $md5 = Get-Hash $bin 'MD5'
    $sha1 = Get-Hash $bin 'SHA1'
    if ($size -ne $ExpectedSize -or $md5 -ne $ExpectedMd5 -or $sha1 -ne $ExpectedSha1) {
        throw "The assembled program is not the DSP 2.02 image: $size bytes, MD5 $md5, SHA-1 $sha1 (expected $ExpectedSize bytes, MD5 $ExpectedMd5, SHA-1 $ExpectedSha1). Nothing was copied."
    }

    $folder = Split-Path -Parent $Destination
    if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Path $folder | Out-Null }
    Copy-Item -LiteralPath $bin -Destination $Destination -Force
    Write-Host "Wrote $Destination ($size bytes, MD5 $md5)"
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

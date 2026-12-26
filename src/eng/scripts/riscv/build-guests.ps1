<#
.SYNOPSIS
    Builds the RISC-V guest binaries in WSL and puts them in the RiscV media root.

.DESCRIPTION
    Resolves the media root the way RetroCore does (MyDocuments\RetroCore\Machines\RiscV)
    and runs build-guests.sh inside WSL. WSL on this kind of box cannot start Windows
    programs, so the path is found here and passed in.

.PARAMETER Out
    Media root to write into. Default: MyDocuments\RetroCore\Machines\RiscV.

.PARAMETER Only
    One guest set to build: riscv-tests, hello, freertos, xv6, nuttx, opensbi, linux, testfloat,
    debian or debian-desktop. Default: all but the two debian sets. testfloat writes the Berkeley TestFloat vectors for the
    Common.SoftFloat tests into softfloat\ (about 1 GB, gzipped). debian writes the kernel,
    initrd and raw disk (3 GiB) of Debian's riscv64 cloud image into debian\. debian-desktop
    installs XFCE into a 4 GiB copy of that disk under QEMU and writes it into debian-desktop\
    (build debian first). archtest builds the riscv-arch-test ELFs for this hart into
    riscv-arch-test\retrocore-rv64gc\ (needs mise in WSL; built only when asked for).

.PARAMETER ArchtestWork
    Work folder for archtest (toolchain, Sail, checkout, generated tests; about 8 GB). A Windows
    path keeps it off the WSL disk. Default: the WSL work folder.

.EXAMPLE
    pwsh src\eng\scripts\riscv\build-guests.ps1

.EXAMPLE
    pwsh src\eng\scripts\riscv\build-guests.ps1 -Only archtest -ArchtestWork "$env:USERPROFILE\riscv-arch-test"
#>
param(
    [string]$Out = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'RetroCore\Machines\RiscV'),
    [string]$Only = 'all',
    [string]$ArchtestWork = ''
)

$ErrorActionPreference = 'Stop'

# wslpath turns this script's folder into the path WSL sees.
$scriptDir = $PSScriptRoot -replace '\\', '/'
$wslScript = (wsl -e wslpath -u $scriptDir).Trim() + '/build-guests.sh'

$extra = @()
if ($ArchtestWork -ne '') {
    $extra = @('--archtest-work', (wsl -e wslpath -u ($ArchtestWork -replace '\\', '/')).Trim())
}
wsl -e bash $wslScript --out $Out --only $Only @extra
exit $LASTEXITCODE

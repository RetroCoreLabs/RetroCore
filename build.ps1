# Builds RetroCore as one file on Windows. "build.ps1 --help" shows how to use it.
# The Linux and macOS script beside it, build.sh, takes the same words: change both together.
# Written for Windows PowerShell 5.1, which every Windows has. No param() block, so that the words
# are spelled as in build.sh; one dash and two dashes both work.
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$desktop = Join-Path $root 'src\Apps\RetroCore.Desktop'

$help = @'
Builds RetroCore as one file that needs no .NET on the computer that runs it.

  .\build.ps1                build for this computer
  .\build.ps1 --install      build, then put RetroCore in the Start menu with its logo
  .\build.ps1 --uninstall    remove the installed program and its Start menu entry
  .\build.ps1 win-arm64      build for another system: win-x64, win-arm64, linux-x64, linux-arm64,
                             osx-x64, osx-arm64
  .\build.ps1 --help         show this text

If Windows says that running scripts is disabled:
  powershell -ExecutionPolicy Bypass -File build.ps1 --install

Run --install again to update. Your machines, setups and disks are never touched.
Windows does not let a script pin a program to the taskbar. After --install, find RetroCore in the
Start menu, right-click it and choose "Pin to taskbar".

The program is built to      publish\<system>\RetroCore.exe
It is installed to           %LOCALAPPDATA%\Programs\RetroCore\RetroCore.exe

Needed:
  .NET SDK, the version in src\global.json: https://dotnet.microsoft.com/download
  A GitHub login that may read the RetroIO and RetroFrame packages. With the GitHub program:
      gh auth login --scopes read:packages
      gh auth refresh --scopes read:packages      (when you are logged in already)
  or set RETROCORE_NUGET_USER and RETROCORE_NUGET_TOKEN.
'@

function Fail($text) {
    [Console]::Error.WriteLine("build.ps1: $text")
    exit 1
}

$install = $false
$uninstall = $false
$rid = ''
foreach ($word in $args) {
    switch -Regex ($word) {
        '^(--?help|-h|/\?)$'  { Write-Output $help; exit 0 }
        '^--?install$'        { $install = $true; break }
        '^--?uninstall$'      { $uninstall = $true; break }
        '^--?pin$'            { Fail 'Windows does not let a script pin a program. Use --install, then right-click RetroCore in the Start menu and choose "Pin to taskbar".' }
        '^(win|linux|osx)-(x64|arm64)$' {
            if ($rid) { Fail 'name one system only' }
            $rid = $word
            break
        }
        default { Fail "unknown word '$word'. See .\build.ps1 --help" }
    }
}

# In Windows PowerShell 5.1 there is no $IsWindows; it runs on Windows only.
$onWindows = $PSVersionTable.PSVersion.Major -lt 6 -or $IsWindows
if (($install -or $uninstall) -and -not $onWindows) { Fail 'on Linux and macOS use build.sh' }
if ($install -and $uninstall) { Fail '--install and --uninstall do not go together' }

$own = 'win-x64'
if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { $own = 'win-arm64' }
if (-not $rid) { $rid = $own }
if ($install -and $rid -ne $own) { Fail "only $own can be installed on this computer" }

# Where the program goes. Only these places are written or removed.
if ($onWindows) {
    $appFolder = Join-Path $env:LOCALAPPDATA 'Programs\RetroCore'
    $appFile = Join-Path $appFolder 'RetroCore.exe'
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'RetroCore.lnk'
}

# Windows keeps the file of a running program locked.
function Remove-InstalledProgram {
    if (-not (Test-Path $appFile)) { return }
    try { Remove-Item $appFile -Force }
    catch { Fail "close RetroCore first, then run this again. ($appFile is in use)" }
}

if ($uninstall) {
    Remove-InstalledProgram
    if (Test-Path $shortcut) { Remove-Item $shortcut -Force }
    if ((Test-Path $appFolder) -and -not (Get-ChildItem $appFolder -Force)) { Remove-Item $appFolder }
    Write-Output 'RetroCore is removed. Your machines, setups and disks are still there.'
    exit 0
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Fail 'the .NET SDK is missing. Get it from https://dotnet.microsoft.com/download'
}

if (-not $env:RETROCORE_NUGET_TOKEN -and (Get-Command gh -ErrorAction SilentlyContinue)) {
    $token = gh auth token
    if ($LASTEXITCODE -eq 0) {
        $env:RETROCORE_NUGET_USER = gh api user -q .login
        $env:RETROCORE_NUGET_TOKEN = $token
        $loginSet = $true
    }
}

$out = Join-Path (Join-Path $root 'publish') $rid
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
Write-Output "Building RetroCore as one file for $rid. This takes some minutes the first time."

Push-Location (Join-Path $root 'src')   # global.json names the SDK version, nuget.config the package sources
try {
    dotnet --version | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail 'the .NET SDK named in src\global.json is missing. Get it from https://dotnet.microsoft.com/download' }
    # nodeReuse:false: otherwise the build leaves idle .NET processes behind that hold files open.
    dotnet publish (Join-Path $desktop 'RetroCore.Desktop.csproj') -c Release -r $rid '-p:PublishProfile=SingleFile' '-nodeReuse:false' -v quiet '-clp:ErrorsOnly' -o $out
    if ($LASTEXITCODE -ne 0) {
        Fail 'the build failed. If the lines above say 401, 403 or NU1301, the GitHub login is missing: see .\build.ps1 --help'
    }
}
finally {
    Pop-Location
    # The script runs inside the user's own PowerShell, so the login must not stay behind there.
    if ($loginSet) {
        Remove-Item Env:RETROCORE_NUGET_USER, Env:RETROCORE_NUGET_TOKEN -ErrorAction SilentlyContinue
    }
}

$name = 'RetroCore'
if ($rid -like 'win-*') { $name = 'RetroCore.exe' }
$program = Join-Path $out $name
$files = @(Get-ChildItem $out -Recurse -File)
if ($files.Count -ne 1 -or $files[0].Name -ne $name) {
    $files | ForEach-Object { Write-Output $_.FullName }
    Fail "expected only $program"
}
Write-Output "Built: $program"

if ($install) {
    New-Item -ItemType Directory -Force $appFolder | Out-Null
    Remove-InstalledProgram
    Copy-Item $program $appFile
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $link.TargetPath = $appFile
    $link.WorkingDirectory = $appFolder
    $link.Description = 'Emulator of old computers'
    $link.Save()
    Write-Output "Installed: $appFile"
    Write-Output 'To pin it: find RetroCore in the Start menu, right-click it, choose "Pin to taskbar".'
}

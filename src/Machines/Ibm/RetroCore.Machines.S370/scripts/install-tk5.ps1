#requires -Version 7
<#
.SYNOPSIS
    Installs TK5 (MVS 3.8J Tur(n)key 5) for RetroCore's System/370 machine from its zip.

.DESCRIPTION
    Takes the TK5 zip (downloaded from the official site, or a zip already on disk) and puts the
    parts RetroCore uses into the S/370 machine folder, in the same layout the S/370 tests read:

        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5.zip          the zip, kept as it is
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\dasd\         the disk volumes
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\conf\         TK5's Hercules settings (reference)
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\scripts\      TK5's operator scripts (reference)
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\herclogo.txt  the 3270 greeting picture
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\README_*.txt  release notes (update level)
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\SOURCE.txt    where the zip came from, when, its SHA-256, update level
        <MachineFolder>\Downloads\prince-webdesign.nl\mvs-tk5\SHA256SUMS.txt one line per installed file

    Every file is written byte for byte as it is in the zip; nothing in TK5 is changed. After the
    unpack each file is hashed again and compared with the same entry read from the zip.

    Why these parts:
      dasd          - the machine boots from these (tk5res.390 is the IPL volume). The S/370 tests
                      read Downloads\prince-webdesign.nl\mvs-tk5\dasd.
      herclogo.txt  - the setting tn3270-greeting-file=auto looks for it beside the IPL disk image
                      and one folder up, so dasd\tk5res.390 finds mvs-tk5\herclogo.txt.
      conf, scripts - not read by RetroCore, kept as the reference for the device list and for the
                      console auto-replies (TK5's scripts\ipl.rc and friends).
      The Hercules program files, docs and packages in the zip are not unpacked: RetroCore does not
      use them. They stay in the kept zip.

    The install is the untouched original. MVS writes to its disks while it runs, so never boot
    the installed dasd folder directly: boot a copy. -RunCopy <name> makes one in
    <MachineFolder>\Media\<name> (the disk volumes, herclogo.txt and a start script tk5-start.cli).
    It refuses a folder that already exists, and it never touches Media\tk5-run.

.PARAMETER Source
    The zip: a URL (http/https) or a path to a zip on disk. Default: the official TK5 download.

.PARAMETER MachineFolder
    The S/370 machine folder. Default: %USERPROFILE%\OneDrive\Documents\RetroCore\Machines\S370.

.PARAMETER Force
    Replace an existing install (the mvs-tk5 folder and a different zip of the same name).
    Without it the script stops when either is already there.

.PARAMETER RunCopy
    Also make a working copy to boot, in <MachineFolder>\Media\<RunCopy>. Must be a new folder name.

.PARAMETER TerminalPort
    The TN3270 port written into the run copy's start script (console.mux). Default 3271.

.EXAMPLE
    pwsh install-tk5.ps1
    Downloads the official zip and installs it into the default S/370 machine folder.

.EXAMPLE
    pwsh install-tk5.ps1 -Source C:\Users\me\Downloads\mvs-tk5.zip -RunCopy tk5-new
    Installs from a zip already on disk and makes a working copy Media\tk5-new.
#>
[CmdletBinding()]
param(
    [string] $Source = 'https://www.prince-webdesign.nl/images/downloads/mvs-tk5.zip',
    [string] $MachineFolder = (Join-Path $env:USERPROFILE 'OneDrive\Documents\RetroCore\Machines\S370'),
    [switch] $Force,
    [string] $RunCopy,
    [int] $TerminalPort = 3271
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# The site the zip comes from names the Downloads subfolder, as for every other download.
$SourceSite = 'prince-webdesign.nl'

# Top-level parts of the zip that are installed. Folders are taken whole; the README_*.txt files
# carry the TK4- base update level.
$WantedFolders = @('dasd', 'conf', 'scripts')
$WantedFiles = @('herclogo.txt')
$WantedFilePattern = '^README_.*\.txt$'

# Never touched by this script: the working copy that is being run.
$ProtectedRunFolder = 'tk5-run'

function Stop-Install([string] $message) {
    Write-Host ''
    Write-Host "Stopped: $message" -ForegroundColor Red
    exit 1
}

function Get-StreamSha256([System.IO.Stream] $stream) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return [Convert]::ToHexString($sha.ComputeHash($stream)).ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Get-FileSha256([string] $path) {
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# ---------------------------------------------------------------------------------------------
# 1. Get the zip into Downloads\prince-webdesign.nl
# ---------------------------------------------------------------------------------------------
$isUrl = $Source -match '^https?://'
$zipName = if ($isUrl) { [IO.Path]::GetFileName(([Uri] $Source).AbsolutePath) } else { [IO.Path]::GetFileName($Source) }
if (-not $zipName.EndsWith('.zip', [StringComparison]::OrdinalIgnoreCase)) { Stop-Install "the source is not a .zip file: $Source" }

$downloads = Join-Path $MachineFolder (Join-Path 'Downloads' $SourceSite)
$zipPath = Join-Path $downloads $zipName
New-Item -ItemType Directory -Force -Path $downloads | Out-Null

$serverDate = ''
$newZip = Join-Path $downloads ($zipName + '.new')
if (Test-Path -LiteralPath $newZip) { Remove-Item -LiteralPath $newZip -Force }

if ($isUrl) {
    Write-Host "Downloading $Source ..."
    $response = Invoke-WebRequest -Uri $Source -OutFile $newZip -PassThru -UseBasicParsing
    if ($response.Headers['Last-Modified']) { $serverDate = [string] $response.Headers['Last-Modified'] }
    $origin = $Source
}
else {
    $full = (Resolve-Path -LiteralPath $Source).Path
    $origin = $full
    if ($full -ne (Resolve-Path -LiteralPath $downloads).Path + [IO.Path]::DirectorySeparatorChar + $zipName) {
        Copy-Item -LiteralPath $full -Destination $newZip
    }
}

if (Test-Path -LiteralPath $newZip) {
    if (Test-Path -LiteralPath $zipPath) {
        if ((Get-FileSha256 $newZip) -ne (Get-FileSha256 $zipPath)) {
            if (-not $Force) {
                Remove-Item -LiteralPath $newZip -Force
                Stop-Install "$zipPath is already there and is a different file. Run again with -Force to replace it."
            }
            Move-Item -LiteralPath $newZip -Destination $zipPath -Force
        }
        else { Remove-Item -LiteralPath $newZip -Force }
    }
    else { Move-Item -LiteralPath $newZip -Destination $zipPath }
}
$zipSha = Get-FileSha256 $zipPath
$zipSize = (Get-Item -LiteralPath $zipPath).Length
Write-Host "Zip: $zipPath ($zipSize bytes, SHA-256 $zipSha)"

# ---------------------------------------------------------------------------------------------
# 2. Look inside: one top folder (the item, e.g. mvs-tk5) holding dasd\ and herclogo.txt
# ---------------------------------------------------------------------------------------------
$zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entries = $zip.Entries
    $tops = [Collections.Generic.HashSet[string]]::new()
    for ($i = 0; $i -lt $entries.Count; $i++) {
        $name = $entries[$i].FullName.Replace('\', '/')
        $slash = $name.IndexOf('/')
        if ($slash -gt 0) { [void] $tops.Add($name.Substring(0, $slash)) }
    }
    if ($tops.Count -ne 1) { Stop-Install "expected one top folder in the zip, found $($tops.Count). This does not look like a TK5 zip." }
    $item = @($tops)[0]
    $prefix = $item + '/'

    # Pick the entries to install.
    $selected = [Collections.Generic.List[IO.Compression.ZipArchiveEntry]]::new()
    for ($i = 0; $i -lt $entries.Count; $i++) {
        $e = $entries[$i]
        $rel = $e.FullName.Replace('\', '/').Substring($prefix.Length)
        if ($rel.Length -eq 0 -or $rel.EndsWith('/')) { continue }   # folder entries
        if ($rel.Contains('..')) { Stop-Install "unsafe name in the zip: $($e.FullName)" }
        $slash = $rel.IndexOf('/')
        if ($slash -gt 0) {
            if ($WantedFolders -contains $rel.Substring(0, $slash)) { $selected.Add($e) }
        }
        elseif ($WantedFiles -contains $rel -or $rel -match $WantedFilePattern) { $selected.Add($e) }
    }

    $ipl = $zip.GetEntry($prefix + 'dasd/tk5res.390')
    if ($null -eq $ipl) { Stop-Install "the zip has no $item/dasd/tk5res.390 (the IPL volume). This does not look like a TK5 zip." }
    if ($null -eq $zip.GetEntry($prefix + 'herclogo.txt')) { Write-Warning "the zip has no $item/herclogo.txt: the 3270 greeting screen will show no TK5 picture." }

    # Update level. TK5's own update number is written in its greeting picture ("Update 6");
    # the README_*_update_NN.txt files are the TK4- release TK5 is built on.
    $tk5Update = 'not found'
    $logo = $zip.GetEntry($prefix + 'herclogo.txt')
    if ($null -ne $logo) {
        $reader = [IO.StreamReader]::new($logo.Open())
        try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $m = [regex]::Match($text, 'Update\s+(\d+)')
        if ($m.Success) { $tk5Update = $m.Groups[1].Value }
    }
    $baseUpdate = 'not found'
    $best = -1
    for ($i = 0; $i -lt $selected.Count; $i++) {
        $m = [regex]::Match($selected[$i].Name, '^README_(.*)_update_(\d+)\.txt$')
        if ($m.Success -and [int] $m.Groups[2].Value -gt $best) {
            $best = [int] $m.Groups[2].Value
            $baseUpdate = "$($m.Groups[1].Value) update $($m.Groups[2].Value)"
        }
    }
    Write-Host "Zip holds $item; TK5 update $tk5Update; built on $baseUpdate"

    # -----------------------------------------------------------------------------------------
    # 3. Never overwrite silently
    # -----------------------------------------------------------------------------------------
    $target = Join-Path $downloads $item
    $useExisting = $false
    if ((Test-Path -LiteralPath $target) -and -not $Force -and $RunCopy) {
        # Only a run copy is wanted from an install that is already there: leave the install as it is.
        Write-Host "$target is already there; it is left as it is and only the run copy is made."
        $useExisting = $true
    }
    elseif (Test-Path -LiteralPath $target) {
        if (-not $Force) { Stop-Install "$target is already there. Nothing was changed. Run again with -Force to replace it (Media\$ProtectedRunFolder and other run copies are never touched)." }
        Write-Host "Replacing $target (-Force) ..."
        Remove-Item -LiteralPath $target -Recurse -Force
    }

    # -----------------------------------------------------------------------------------------
    # 4. Unpack byte for byte, then check every file against its zip entry
    # -----------------------------------------------------------------------------------------
    $sums = [Text.StringBuilder]::new()
    $bad = 0
    if (-not $useExisting) { Write-Host "Unpacking $($selected.Count) files into $target ..." }
    for ($i = 0; $i -lt $selected.Count -and -not $useExisting; $i++) {
        $e = $selected[$i]
        $rel = $e.FullName.Replace('\', '/').Substring($prefix.Length)
        $dest = Join-Path $target ($rel.Replace('/', [IO.Path]::DirectorySeparatorChar))
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $dest, $false)

        $s = $e.Open()
        try { $want = Get-StreamSha256 $s } finally { $s.Dispose() }
        $got = Get-FileSha256 $dest
        if ($want -ne $got -or (Get-Item -LiteralPath $dest).Length -ne $e.Length) {
            Write-Host "  DIFFERENT from the zip: $rel" -ForegroundColor Red
            $bad++
        }
        [void] $sums.Append($got).Append('  ').Append($rel).Append("`n")
    }
}
finally {
    $zip.Dispose()
}

if ($bad -gt 0) { Stop-Install "$bad file(s) in $target do not match the zip. Delete $target and run again." }

if (-not $useExisting) {
[IO.File]::WriteAllText((Join-Path $target 'SHA256SUMS.txt'), $sums.ToString())
$note = @"
MVS 3.8J Tur(n)key 5 (TK5) for RetroCore's System/370 machine, installed by install-tk5.ps1.
Source: $origin
Server Last-Modified: $(if ($serverDate) { $serverDate } else { 'not known (zip came from disk)' })
Installed: $((Get-Date).ToString('yyyy-MM-dd HH:mm'))
Zip: $zipName, $zipSize bytes, SHA-256 $zipSha
TK5 update: $tk5Update (from herclogo.txt)
Built on: $baseUpdate (from the README_*_update_*.txt files)
Unpacked unchanged: $($WantedFolders -join '\, ')\, $($WantedFiles -join ', '), README_*.txt ($($selected.Count) files, hashes in SHA256SUMS.txt).
Not unpacked: the Hercules program files, doc, Packages and the rest; they are in the zip.
Do not boot from this folder: MVS writes to its disks. Boot a copy (install-tk5.ps1 -RunCopy <name>).
"@
[IO.File]::WriteAllText((Join-Path $target 'SOURCE.txt'), $note.Replace("`r`n", "`n"))
Write-Host "All $($selected.Count) files match the zip. Notes: $(Join-Path $target 'SOURCE.txt'), $(Join-Path $target 'SHA256SUMS.txt')" -ForegroundColor Green
}

# ---------------------------------------------------------------------------------------------
# 5. Device list
# ---------------------------------------------------------------------------------------------
# KEEP IN STEP WITH the S/370 machine's own TK5 boot test: BootTk5(ncpHle: true) in
# src\Machines\Ibm\RetroCore.Machines.S370\tests\S370Tk5TpLinesTests.cs (device list and the Tk5Ncps table).
# That test holds the list inline (there is no shared file to read it from), so a change there
# must be copied here. It is TK5's conf\tk5.cnf and conf\tk5_default.cnf addresses: 3350s on a
# 3830 for page and spool, the 3705s at 660-667 with the NCP high-level emulation (so VTAM, TP
# and TCAM come up), the 2703 lines, the local 3270s and 3287, and the shared TCAM 3270s.
# tk5dlb.392 is not in that list, so it is not here either.
# Disk volumes: type, address, file. Printers and punches write to files in the run folder.
$disks = @(
    @('3390', '390', 'tk5res.390'), @('3390', '391', 'tk5cat.391'),
    @('3350-3830', '248', 'page00.248'), @('3350-3830', '249', 'spool0.249'),
    @('3390', '290', 'work01.290'), @('3390', '291', 'work02.291'), @('3390', '292', 'work03.292'), @('3390', '293', 'work04.293'),
    @('3390', '298', 'tk5001.298'), @('3390', '299', 'tk5002.299'),
    @('3380', '380', 'int001.380'),
    @('3390', '190', 'tso001.190'), @('3390', '191', 'tso002.191'), @('3390', '192', 'tso003.192'))

function Get-StartLine([string] $diskFolder, [string] $outFolder) {
    $d = $diskFolder.Replace('\', '/')
    $o = $outFolder.Replace('\', '/')
    $parts = [Collections.Generic.List[string]]::new()
    for ($i = 0; $i -lt $disks.Count; $i++) { $parts.Add("$($disks[$i][0]):$($disks[$i][1]):$d/$($disks[$i][2])") }
    $parts.Add("1403:30E:$o/hardcopy.log")
    $parts.Add("1403:00E:$o/prt00e.txt"); $parts.Add("1403:00F:$o/prt00f.txt")
    $parts.Add('3505:00C:*')
    $parts.Add("3525:00D:$o/pch00d.txt")
    $parts.Add('3420:480')
    for ($i = 0; $i -lt 7; $i++) { $parts.Add("3270:0C$i") }
    $parts.Add("3287:0C7:$o/prt0c7.txt")
    for ($i = 0; $i -lt 8; $i++) { $parts.Add("3270:3C$($i):shared:2:127.0.0.1:TCAM") }
    # The NCP values of TK5's conf\tk5_default.cnf for 660-667 (the test's Tk5Ncps table).
    $ncps = @('N07:N08:7:8:00017:4', 'N10:N11:10:11:00018:4', 'N12:N13:12:13:00019:4', 'N14:N15:14:15:0001A:4',
              'T07:T08:7:8:00017:4', 'T10:T11:10:11:00018:4', 'T12:T13:12:13:00019:4', 'T14:T15:14:15:0001A:4')
    for ($i = 0; $i -lt 8; $i++) { $parts.Add("3705:66$($i):II:128:*:*:ncp-hle:$($ncps[$i])") }
    $parts.Add('2703:670:bsc:4'); $parts.Add('2703:680:tty:4'); $parts.Add('2703:688:2741c:4'); $parts.Add('2703:68C:2741e:4')
    $a = '--ipl-device=390 --extension-all=true --host-tcpip=problem'
    for ($i = 0; $i -lt $parts.Count; $i++) { $a += " --device$($i + 1)=$($parts[$i])" }
    return "machine.start s370-generic --args `"$a`""
}

function Get-StartScript([string] $diskFolder, [string] $outFolder) {
    return @(
        (Get-StartLine $diskFolder $outFolder),
        'console.auto-reply add 3215-009 "IEA101A" ""',
        'console.auto-reply add 3215-009 "IEA305A" ""',
        'panel.press load',
        "console.mux $TerminalPort") -join "`n"
}

# ---------------------------------------------------------------------------------------------
# 6. Optional run copy, then what to do next
# ---------------------------------------------------------------------------------------------
if ($RunCopy) {
    if ($RunCopy -match '[\\/:]' -or $RunCopy -eq '.' -or $RunCopy -eq '..') { Stop-Install "-RunCopy takes a folder name, not a path: $RunCopy" }
    if ($RunCopy -ieq $ProtectedRunFolder) { Stop-Install "-RunCopy $ProtectedRunFolder is the working copy in use; this script never touches it. Pick a new name." }
    $run = Join-Path $MachineFolder (Join-Path 'Media' $RunCopy)
    if (Test-Path -LiteralPath $run) { Stop-Install "$run is already there; a run copy is only made into a new folder (-Force does not change that)." }
    New-Item -ItemType Directory -Path $run | Out-Null
    for ($i = 0; $i -lt $disks.Count; $i++) { Copy-Item -LiteralPath (Join-Path $target "dasd\$($disks[$i][2])") -Destination $run }
    $logoFile = Join-Path $target 'herclogo.txt'
    if (Test-Path -LiteralPath $logoFile) { Copy-Item -LiteralPath $logoFile -Destination $run }
    $cli = Join-Path $run 'tk5-start.cli'
    [IO.File]::WriteAllText($cli, (Get-StartScript $run $run) + "`n")
    Write-Host ''
    Write-Host "Run copy made: $run" -ForegroundColor Green
    Write-Host "Start it with:   retrocore-cli --script $cli"
    Write-Host "(or 'script.run $cli' in the console of retrocore-cli or the window app)."
    Write-Host "Then connect a TN3270 client to 127.0.0.1:$TerminalPort."
}
else {
    Write-Host ''
    Write-Host 'Next: make a copy to boot (MVS writes to its disks, so never boot the install itself):'
    Write-Host "  pwsh $PSCommandPath -Source $zipPath -RunCopy <new folder name>"
    Write-Host 'The start line for a copy in folder <run> is:'
    Write-Host (Get-StartScript '<run>' '<run>')
}
exit 0

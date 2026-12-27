# PC/AT operating systems: what runs, on which board, and how to try it

This folder has one page per operating system tried on the RetroCore PC/AT. Each page says
what the OS is, which media it needs (with checksums), how to start it yourself, how the hard
disk was built, which drivers to set up, what is still wrong, and pictures taken by the tests.

The pictures are taken by the tests themselves (see "Pictures" at the end). Anything a page
says that no test or measurement backs is marked "not verified".

## The boards

| Board | Machine id | BIOS | CPU |
|---|---|---|---|
| 286 | `pcat286` | Award 286 BIOS | 80286 |
| 386 | `pcat386` | DTK 386sx BIOS 4.26 (`3cto001.bin`) | 80386 |
| 486 plain | `pcat486` | the LGPL Bochs BIOS | later 486 DX with the CPUID instruction (an SL Enhanced Intel486 DX); the math unit is always fitted |
| 486 CS4031 | `pcat486-cs4031` | the board's own AMI BIOS (`CHIPS_1.AMI`), C&T CS4031 chipset | early i486 SX; `--fpu=true` makes it a 486 DX with the math unit |

The ROM files and where they come from are listed in the package [README](../README.md).

**The plain 486 boots PC-DOS only.** Since 2026-12-26 its CPU is the later 486 DX, which has
the CPUID instruction the Bochs BIOS runs while it starts, so the BIOS starts again and PC-DOS
3.30 boots from its 360 KB floppy and from the hard disk. A 1.44 MB or 1.2 MB floppy does not
boot on this board: the Bochs BIOS never sets the floppy data rate, and the floppy controller
refuses a disk read at the wrong rate ([BUGS.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/BUGS.md), row
"PC/AT 486, Bochs BIOS: a 1.44 MB or 1.2 MB floppy cannot be read"). Every other
test on that board is red for that reason. Use the CS4031 board for a 486 with those systems.

## Index: every OS on every board

"green" = the named test passed when last run; "red" = the test exists and fails; "—" = not
tried. Test names are written `Class.Method`; every one is an `[Explicit]` test in
`tests/` and runs only when asked for by name.

Each of these tests writes a Markdown report of its last run, passed or failed, to
`Machines\PCAT\Reports\<test name>.md` in the RetroCore media folder: the board, BIOS and
cards, the disk images, each step with what was typed and a picture, every measurement with
its expected value, the reason it passed or failed, and links to the pictures and GIF films
(`Machines\PCAT\Screenshots\`), the sound recordings (`Machines\PCAT\Recordings\`, a failed
check saves `...-RED.wav`) and the run's logs. See
[OS-Test-Reports.md](../../../../docs/OS-Test-Reports.md).

| OS | 286 (`pcat286`) | 386 (`pcat386`) | 486 plain (`pcat486`) | 486 CS4031 (`pcat486-cs4031`) | Page |
|---|---|---|---|---|---|
| PC-DOS 3.30 | green: floppy and hard disk, `PcAtFloppyBootTests.Boot_286_from_pcdos_floppy`, `PcAtSeaBiosBootTests.Boot_286_from_ide_harddisk` | green: floppy and hard disk, NE2000 ping, `PcAtSeaBiosBootTests.Boot_386_from_pcdos_floppy`, `PcAtSeaBiosBootTests.Boot_386_from_ide_harddisk`, `PcAtNe2000OsTests.PcDos330_Ne2000PacketDriver_PingsTheTestGateway_On386` | green: floppy and hard disk, `PcAtSeaBiosBootTests.Boot_486_from_pcdos_floppy`, `PcAtSeaBiosBootTests.Boot_486_from_ide_harddisk` | green: BIOS setup, then DOS from the floppy, `PcAtCs4031BoardTests.AmiBios_SetupWritesTheCmos_AndBootsDosFromTheFloppy` | [pc-dos-3.30.md](pc-dos-3.30.md) |
| MS-DOS 6.22 | — | — | — | green: Setup from floppy 1 to its restart, `PcAtOtherOsBootTests.Diagnose_MsDos622_SetupRestart_OnAmi486Board`; the rest was installed by hand | [ms-dos-6.22.md](ms-dos-6.22.md) |
| Windows 3.11 | — | gets past the standard-mode fault that stopped Setup (fixed in the CPU), not tried further, `PcAtOtherOsBootTests.Diagnose_Win311_StandardModeFault_On386` (not run here) | — | green: Program Manager in 386 enhanced mode, `PcAtInstalledDesktopBootTests.Windows311_InstalledDisk_OnAmi486Board_EnhancedModeReachesProgramManager`; Sound Blaster, `PcAtWin311SoundBlasterTests.Windows311_InstallsTheSoundBlasterDriver_AndPlaysTheStartSound`; printers, `PcAtWin311PrintCaptureTests.Windows311_InstallsPrinters_AndPrints_ToTheRawFile` | [windows-3.11.md](windows-3.11.md) |
| Windows 95 | — | — | — | green: the installed disk starts to the desktop, `PcAtInstalledDesktopBootTests.Windows95_InstalledDisk_OnAmi486Board_BootsToTheDesktop`; NE2000 ping, `PcAtNe2000OsTests.Windows95_InstalledDisk_Ne2000_PingsTheTestGateway_OnAmi486Board`; Sound Blaster start sound, `PcAtWin95SoundBlasterTests.Windows95_AddNewHardwareInstallsTheSoundBlaster_AndPlaysTheStartSound` | [windows-95.md](windows-95.md) |
| OS/2 Warp 3 | — | — | — | green: the installed disk starts to the desktop, `PcAtInstalledDesktopBootTests.Os2Warp3_InstalledDisk_OnAmi486Board_BootsToTheDesktop`; CD drivers, `PcAtOtherOsBootTests.Os2Warp3_Cd_OnAmi486Board_TheCdDriversTalkToTheDrive`; restart, `PcAtOs2ShutdownDiagnosticTests.Os2Warp3_Desktop_CtrlAltDelRestartsTheMachine`; Sound Blaster plays after Selective Install, `PcAtOs2SoundBlasterTests.Os2Warp3_SelectiveInstallAddsTheSoundBlaster_AndPlaysASystemSound`; Cirrus driver at 640 x 480, 800 x 600 and 1024 x 768 in 256 colours, `PcAtOs2CirrusTests.Os2Warp3_SelectiveInstallAddsTheCirrusDriver_AndRunsInACirrusMode` | [os2-warp3.md](os2-warp3.md) |
| FreeDOS 1.3 | — | — | — | green: the Legacy CD's CD driver and installer start, `PcAtOtherOsBootTests.FreeDos13_LegacyCd_OnAmi486Board_FindsTheCdAndStartsTheInstaller` | [freedos-1.3.md](freedos-1.3.md) |
| MINIX 2.0.4 | green: `login:` from floppy and hard disk, `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin_On286`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin_On286` | green: floppy, hard disk, serial terminal, NE2000 ping, `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin`, `PcAtMinixBootTests.Minix_HardDisk_GetsALoginPromptOnASerialTerminal`, `PcAtNe2000OsTests.Minix204_HardDisk_Ne2000_PingsTheTestGateway_On386` | red (Bochs BIOS): `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin_On486`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin_On486` | green: `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin_OnAmi486Board`, `PcAtCs4031BoardTests.AmiBios_BootsMinixFromThe144Floppy_ToLogin` | [minix-2.0.4.md](minix-2.0.4.md) |
| ELKS 0.9.2 | green: root logs in, NE2000 ping, `PcAtOtherOsBootTests.Elks092_On286_BootsToLoginAndRootGetsAShell`, `PcAtNe2000OsTests.Elks092_Floppy_Ne2000_PingsTheTestGateway_On286` | — | red (Bochs BIOS): `PcAtOtherOsBootTests.Elks092_On486_BootsToLoginAndRootGetsAShell` | green: `PcAtOtherOsBootTests.Elks092_OnAmi486Board_BootsToLoginAndRootGetsAShell` | [elks-0.9.2.md](elks-0.9.2.md) |
| Slackware 3.3 | — | green: root shell from floppies, and a full install onto the hard disk, `PcAtOtherOsBootTests.Slackware33_On386_BootsToLoginAndRootGetsAShell`, `PcAtOtherOsBootTests.Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt`; NE2000 ping from the installed disk, `PcAtNe2000OsTests.Slackware33_HardDisk_Ne2000_PingsTheTestGateway_On386` | red (Bochs BIOS): `PcAtOtherOsBootTests.Slackware33_On486_BootsToLoginAndRootGetsAShell` | green: `PcAtOtherOsBootTests.Slackware33_OnAmi486Board_BootsToLoginAndRootGetsAShell` | [slackware-3.3.md](slackware-3.3.md) |
| FreeBSD 2.2.8 | — | — | — | green: installs from its boot floppy and mini CD, starts from the hard disk, root logs in, `PcAtOtherOsBootTests.FreeBsd228_OnAmi486Board_InstallsFromTheCd_StartsFromTheHardDisk_AndLogsIn`; NE2000 ping, `PcAtNe2000OsTests.FreeBsd228_HardDisk_Ne2000_PingsTheTestGateway_OnAmi486Board` | [freebsd-2.2.8.md](freebsd-2.2.8.md) |
| NetBSD 1.3.3 | — | — | — | green: installs from its boot floppy and a sets disk, starts from the hard disk, root logs in, `PcAtOtherOsBootTests.NetBsd133_OnAmi486Board_InstallsFromASetsDisk_StartsFromTheHardDisk_AndLogsIn`; no network (the kernel's NE2000 settings cannot be matched by the card's jumpers) | [netbsd-1.3.3.md](netbsd-1.3.3.md) |
| COHERENT 4.0.1 | — | — | — | green: installs from its five floppies, starts from the hard disk, root logs in, `PcAtOtherOsBootTests.Coherent401_OnAmi486Board_InstallsFromFiveFloppies_StartsFromTheHardDisk_AndLogsIn`; network not tried | [coherent-4.0.1.md](coherent-4.0.1.md) |
| NetWare 3.12 | — | — | — | green: installs from MS-DOS onto a second disk, IPX and IP on the NE2000, PING to the test gateway gets every reply, starts by itself from the hard disk, `PcAtOtherOsBootTests.NetWare312_OnAmi486Board_InstallsFromMsDos_PingsTheGateway_AndStartsFromTheHardDisk` | [netware-3.12.md](netware-3.12.md) |
| QNX 4.0 demo | — | green: Photon desktop and browser, serial mouse, `PcAtOtherOsBootTests.Qnx4Demo_On386_ShowsTheDemoBrowser`, `PcAtOtherOsBootTests.Qnx4Demo_SerialMouse_MovesThePointerAndClicksALink` | red (Bochs BIOS): `PcAtOtherOsBootTests.Qnx4Demo_On486_ShowsTheDemoBrowser` | green: Photon desktop and browser, `PcAtOtherOsBootTests.Qnx4Demo_OnAmi486Board_ShowsTheDemoBrowser` | [qnx-4.0-demo.md](qnx-4.0-demo.md) |
| QNX 4.25 | — | — | — | red: not installed by any test yet; an exploration run installs the base archive and stops at the next one with "Error reading archive", `PcAtNe2000QnxTests.Explore_Qnx425Boot` | [qnx-4.25.md](qnx-4.25.md) |
| QNX 2.15C and 2.21 | green: both boot from the floppy, `qnx` logs in, `date` and `files` answer, `PcAtQnx2Tests.Qnx215c_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands`, `PcAtQnx2Tests.Qnx221_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands` | green: the same, `PcAtQnx2Tests.Qnx215c_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands`, `PcAtQnx2Tests.Qnx221_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands`; installs on the IDE disk and starts from it in protected mode, `PcAtQnx2Tests.Qnx221_On386_BootsFromTheInstalledHardDisk_InProtectedMode` | — | — | [qnx-2.md](qnx-2.md) |
| IBM Xenix 2.00 | stops at the maintenance `#` prompt, `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_On286` | stops, `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_On386` | red (Bochs BIOS): `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_On486` | stops (no banner), `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_OnAmi486Board` | [ibm-xenix-2.00.md](ibm-xenix-2.00.md) |
| SCO UNIX 3.2.0 | — | — | — | green: installs from its floppies onto a 68 MB disk, starts from the hard disk, root logs in, `PcAtOtherOsBootTests.ScoUnix320_OnAmi486Board_InstallsFromFloppies_AndStartsFromTheHardDisk`, `PcAtOtherOsBootTests.ScoUnix320_InstalledDisk_StartsAndLogsIn` | [sco-unix-3.2.0.md](sco-unix-3.2.0.md) |
| SCO Xenix 286 2.1.3 | green: installs from floppies, starts from the hard disk, root logs in, `PcAtScoXenix286InstallTests.ScoXenix286_InstallsFromFloppies_StartsFromTheHardDisk_AndLogsIn` | stops after its boot line, `PcAtOtherOsBootTests.Diagnose_ScoXenix286_N1_On386` | — | — | [sco-xenix-286-2.1.3.md](sco-xenix-286-2.1.3.md) |
| SCO Xenix 386 2.3.4 | — | green: installs from floppies and compiles C; the kept disk logs in, over the modem, and in the desktop app on the COM2 terminal tab and as two users on COM1 and COM2 (`PcAtXenix386SerialLoginTests`); red since 2026-11-21: the older COM1 test (BUGS.md), `PcAtScoXenix386InstallTests.ScoXenix386_InstallsFromFloppies_StartsFromTheHardDisk_AndCompilesC`, `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_StartsAndLogsIn`, `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_LogsInOnASerialTerminal`, `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_AnswersACallOnTheModem_AndLogsIn` | red: `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_StartsAndLogsIn_On486` | green: `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_StartsAndLogsIn_OnAmi486Board` | [sco-xenix-386-2.3.4.md](sco-xenix-386-2.3.4.md) |

### Games

Programs installed on one of the OS disks above, from their own media.

| Game | 486 CS4031 (`pcat486-cs4031`) | Page |
|---|---|---|
| Quake shareware 1.01 | green: installs from the CD onto the MS-DOS 6.22 disk, starts from the hard disk, the demos play, `PcAtQuakeTests.QuakeShareware101_InstallsFromTheCd_AndRunsItsDemos` | [quake-shareware-1.01.md](quake-shareware-1.01.md) |
| Quake 1.06 (CUE/BIN CD) | green: installs from its CUE/BIN disc onto a second, 127.5 MB disk (D:) that MS-DOS 6.22 partitions and formats; the demos play, `PcAtQuakeTests.Quake106_FromItsCueBinDisc_InstallsOnABiggerDisk_AndRunsItsDemos` | [quake-1.06.md](quake-1.06.md) |
| Duke Nukem 3D shareware 1.3D | green: in its VESA mode at 640 x 480 in 256 colours on the Cirrus GD5428 card; the demo plays, `PcAtDuke3dVesaTests.Duke3dShareware_RunsInTheVesaMode640x480_OfTheCirrusBios` | [duke-nukem-3d-shareware.md](duke-nukem-3d-shareware.md) |

What "green" rests on: the tests that took pictures for these pages were run on 2026-11-18
(each page names them). The other green entries come from the commits and the plan
(`src/docs/pcat386-boot-plan.md`) and were not run again for these pages.

## Serial logins: every OS

Which OS gives a login on a serial port, so that a terminal on COM1 or COM2 (in the desktop app:
the terminal tabs) can be a second user. "Tested" names the test that measured it; "not tested"
means nothing here has measured it, and the answer in that row comes from what the OS is, not
from a run. The tests are `[Explicit]` desktop-app tests in `RetroCore.Desktop.Tests`
unless the name says otherwise.

| OS | Serial login | Users at once, measured | How | Tested |
|---|---|---|---|---|
| PC-DOS 3.30, MS-DOS 6.22, FreeDOS 1.3 | no login; `CTTY COM2` moves the one DOS console to the port | one (not tested) | `CTTY COM2` at the prompt, `CTTY CON` from the terminal to give it back | not tested |
| Windows 3.11, Windows 95 | none of their own | - | - | not tested |
| OS/2 Warp 3 | no login program: the installed disk (read 2026-11-22) has no getty, login or remote-shell program; serial files are the COM drivers (`COM.SYS`, `VCOM.SYS`) and `MODE.COM`. A DOS session's `COMMAND.COM` takes `CTTY COM2`, one console, no login | - | - | not tested |
| MINIX 2.0.4 | yes, on the first serial line of the hard disk | one on COM1 (two not tested) | ready on the installed disk | `PcAtMinixTerminalTabLoginTests.Minix_LoginPromptOnTheTty0Tab_AnswersWhatIsTypedThere`; `PcAtMinixBootTests.Minix_HardDisk_GetsALoginPromptOnASerialTerminal` (PC/AT tests) |
| ELKS 0.9.2 | yes | two (COM1 and COM2) | `init 6`, or the setup "ELKS 0.9.2 - serial login on COM2"; [elks-0.9.2.md](elks-0.9.2.md#serial-logins) | `PcAtElks092SerialLoginTests.Elks092_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtElks092SerialLoginTests.Elks092_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| Slackware 3.3 | yes | two (COM1 and COM2) | turn on the `s1`/`s2` lines in `/etc/inittab`, or the setup "Slackware 3.3 - serial login on COM2"; [slackware-3.3.md](slackware-3.3.md#serial-logins) | `PcAtSlackware33SerialLoginTests.Slackware33_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtSlackware33SerialLoginTests.Slackware33_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| QNX 2.21 | yes | two (COM1 and COM2) | `stty inton=3 >$term1`, `sysup`, Ctrl-z on the terminal; or the setup "QNX 2.21 - serial login on COM2"; [qnx-2.md](qnx-2.md#serial-logins) | `PcAtQnx221SerialLoginTests.Qnx221_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtQnx221SerialLoginTests.Qnx221_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| SCO Xenix 386 2.3.4 | yes | two (COM1 and COM2) | `enable tty2a`, or the setup "SCO Xenix 386 2.3.4 - serial login on COM2"; COM1 with the modem dialer is red (BUGS.md); [sco-xenix-386-2.3.4.md](sco-xenix-386-2.3.4.md#serial-logins) | `PcAtXenix386SerialLoginTests.ScoXenix386_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtXenix386SerialLoginTests.ScoXenix386_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| SCO Xenix 286 2.1.3 | yes | two (COM1 and COM2) | add `1mtty2a` (and `1mtty1a`) to `/etc/ttys` and restart, or the setup "SCO Xenix 286 2.1.3 - serial login on COM2"; [sco-xenix-286-2.1.3.md](sco-xenix-286-2.1.3.md#serial-logins) | `PcAtXenix286SerialLoginTests.ScoXenix286_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtXenix286SerialLoginTests.ScoXenix286_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| FreeBSD 2.2.8 | yes | two (COM1 and COM2) | turn on `ttyd1` (and `ttyd0`) in `/etc/ttys`, `kill -HUP 1`, no mouse on COM1; or the setup "FreeBSD 2.2.8 - serial login on COM2"; [freebsd-2.2.8.md](freebsd-2.2.8.md#serial-logins) | `PcAtBsdSerialLoginTests.FreeBsd228_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtBsdSerialLoginTests.FreeBsd228_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| NetBSD 1.3.3 | yes | two (COM1 and COM2) | turn on `tty01` (and `tty00`) in `/etc/ttys`, `kill -HUP 1`, no mouse on COM1; or the setup "NetBSD 1.3.3 - serial login on COM2"; [netbsd-1.3.3.md](netbsd-1.3.3.md#serial-logins) | `PcAtBsdSerialLoginTests.NetBsd133_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtBsdSerialLoginTests.NetBsd133_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| QNX 4.0 demo, QNX 4.25, IBM Xenix 2.00 | not measured yet | - | - | not tested |

## Where the media goes

Every disk image lives in the PC/AT media folder, `Machines/PCAT/Media/` under the RetroCore
root (the RetroCore folder in your Documents folder, unless you moved it):

| Folder | What |
|---|---|
| `Media/Disks/` | floppy images (`.img`, raw sector images) |
| `Media/HardDisks/` | hard disk images (raw, no header) |
| `Media/CD/` | CD images (`.iso`) |

A file name with no folder, given to `machine.mount`, is looked for in the folder for that
kind of drive. No OS image is in this repository except `pcdos330.img`.

**Test images and your own images (2026-11-21).** A hard disk image the tests use has a name
that starts with `unittest-` (for example `HardDisks/unittest-os2-warp3.img`). The tests only
ever run on a temporary copy of it, and the install tests that keep the disk they made write it
under that name. The same image without the prefix (`HardDisks/os2-warp3.img`) is a separate
copy for you: the setups use it, and what you do with it never reaches a test. Floppy, CD and
CUE/BIN images are only read, so there is one copy of each, under its plain name, used by both;
the setups put floppies in read-only.

**Setups for every OS on these pages.** There is a ready setup for each OS (and for each card
variant); the full list is in [Setups](#setups-every-one-by-board) below.

## Setups: every one, by board

A setup is a saved, named version of a board: its settings, its cards, the disks in its drives
and its BIOS settings. This package has 63 of them, in `setups/<board>/<setup name>/setup.json`.
The PC/XT has its own two, listed in its [README](../../RetroCore.Machines.PCXT/README.md#setups).

**How to pick one.** In the desktop app: open the machine's settings window, go to the Setups
tab, pick the setup and load it; the machine gets it when it starts again. The same is in the
console: `machine.setup.list` lists them (and says when a disk image a setup names is missing),
`machine.setup.show "<name>"` shows what one holds, `machine.setup.load "<name>" --restart` puts
it in use and starts the machine again. The Setups tab and these commands list the setups in
your own `Setups/<board>/` folder (under the PC/AT machine folder). The setups of this package
are not copied there by the program today (the copy exists in the code but only the tests call
it), so if one is missing, copy its folder from this package's `setups/<board>/` into
`Setups/<board>/` yourself.

**The disks a setup uses.** A setup names its images by their plain names in the PC/AT media
folder. Floppy and CD images are put in read-only. A hard disk is put in writable: it is your
copy, and what you do with it stays on it. The tests never use it; they use the image of the
same name with `unittest-` in front, and only ever a temporary copy of that (see
[Where the media goes](#where-the-media-goes)). **To reset a setup's hard disk** to the state
the tests know, stop the machine and copy `HardDisks/unittest-<name>.img` over
`HardDisks/<name>.img` (for example `unittest-os2-warp3.img` over `os2-warp3.img`). The one hard
disk with no `unittest-` image is `quake-1.06-empty-127MB.img`, an empty disk: make a new one
with `machine.newdisk hdd quake-1.06-empty-127MB.img --size 32` (type 32, 127.5 MB).

**BIOS settings.** Each CS4031 setup carries the BIOS settings (`Nvram/cmos-pcat486-cs4031.bin`)
that the board's own setup program saved for its disks, so the board starts without the
"Press <F1> to RESUME" stop. The 286 and 386 setups carry none; those boards take the drive types
from the disks mounted until you save your own in their BIOS setup.

**A setup that "starts the installer"** holds the installation media only. Add a blank hard disk
of the type its page gives first (`machine.newdisk`, see [How to start a machine yourself](#how-to-start-a-machine-yourself)).

"Standard cards" below means the board's cards as listed in [The cards](#the-cards); a setup
that changes them says what it changes. "16 MB" is `--ext-ram=15232` (15 232 KB above the first
MB). The page column links the OS page, which says what has been tested.

### 286 (`pcat286`)

| Setup | Page | What it starts | Disks | Cards and settings |
|---|---|---|---|---|
| ELKS 0.9.2 | [elks-0.9.2.md](elks-0.9.2.md) | ELKS from the floppy; log in as root | A: `elks-0.9.2-fd1440-minix.img` (1.44 MB) | standard cards |
| ELKS 0.9.2 - serial login on COM2 | [elks-0.9.2.md](elks-0.9.2.md#serial-logins) | ELKS from a floppy that starts logins on COM1 and COM2, with a user `tester`; open the COM2 tab | A: `elks-0.9.2-serial.img` (1.44 MB) | standard cards |
| MINIX 2.0.4 - floppy | [minix-2.0.4.md](minix-2.0.4.md) | MINIX from the floppy | A: `minix-2.0.4-1440kB.img` | standard cards |
| MINIX 2.0.4 - hard disk | [minix-2.0.4.md](minix-2.0.4.md) | the installed MINIX disk (type 29, 68 MB) | C: `minix-2.0.4-64MB.img` | standard cards |
| PC-DOS 3.30 - floppy | [pc-dos-3.30.md](pc-dos-3.30.md) | PC-DOS from the 360 KB floppy | A: `pcdos330.img` | standard cards |
| PC-DOS 3.30 - hard disk | [pc-dos-3.30.md](pc-dos-3.30.md) | PC-DOS on the 10 MB disk (type 1) | C: `hd10.img` | standard cards |
| QNX 2.15C - floppy | [qnx-2.md](qnx-2.md) | QNX 2.15C from its boot floppy, the Boot Utilities disk in B: | A: `qnx-2.15c-boot.img`, B: `qnx-2.15c-bootutil.img` | standard cards |
| QNX 2.21 - floppy | [qnx-2.md](qnx-2.md) | QNX 2.21 from its AT floppy | A: `qnx-2.21-at.img` | standard cards |
| SCO Xenix 286 2.1.3 - serial login on COM2 | [sco-xenix-286-2.1.3.md](sco-xenix-286-2.1.3.md#serial-logins) | the installed Xenix 286 disk with logins on COM1 and COM2 and a user `guest`; open the COM2 tab, press Enter | C: `sco-xenix-286-2.1.3-serial.img` | standard cards |
| SCO Xenix 286 2.1.3 - starts the installer | [sco-xenix-286-2.1.3.md](sco-xenix-286-2.1.3.md) | the installer from the N1 floppy; add a blank 20 MB disk (type 2) first | A: `sco-xenix-286-2.1.3-n1.img` | standard cards |

### 386 (`pcat386`)

| Setup | Page | What it starts | Disks | Cards and settings |
|---|---|---|---|---|
| MINIX 2.0.4 - floppy | [minix-2.0.4.md](minix-2.0.4.md) | MINIX from the floppy | A: `minix-2.0.4-1440kB.img` | standard cards |
| MINIX 2.0.4 - hard disk | [minix-2.0.4.md](minix-2.0.4.md) | the installed MINIX disk (type 28, 68 MB) | C: `minix-2.0.4-64MB.img` | standard cards |
| PC-DOS 3.30 - floppy | [pc-dos-3.30.md](pc-dos-3.30.md) | PC-DOS from the 360 KB floppy | A: `pcdos330.img` | standard cards |
| PC-DOS 3.30 - hard disk | [pc-dos-3.30.md](pc-dos-3.30.md) | PC-DOS on the 10 MB disk (type 1) | C: `hd10.img` | standard cards |
| QNX 2.15C - floppy | [qnx-2.md](qnx-2.md) | QNX 2.15C from its boot floppy, the Boot Utilities disk in B: | A: `qnx-2.15c-boot.img`, B: `qnx-2.15c-bootutil.img` | standard cards |
| QNX 2.21 - floppy | [qnx-2.md](qnx-2.md) | QNX 2.21 from its AT floppy | A: `qnx-2.21-at.img` | standard cards |
| QNX 2.21 - serial login on COM2 | [qnx-2.md](qnx-2.md#serial-logins) | the QNX 2.21 disk installed to the end, COM2 ready; open the COM2 tab, type Ctrl-z | C: `qnx-2.21-386-20MB-serial.img` | standard cards |
| QNX 2.21 - hard disk | [qnx-2.md](qnx-2.md) | the installed QNX 2.21 disk (type 2, 21 MB), in protected mode | C: `qnx-2.21-386-20MB.img` | standard cards |
| QNX 4.0 demo | [qnx-4.0-demo.md](qnx-4.0-demo.md) | the QNX 4.0 demo floppy | A: `qnx-4.0-demo.img` | standard cards; 16 MB; a serial mouse on COM1 (`--tty0=mouse`) |
| SCO Xenix 386 2.3.4 | [sco-xenix-386-2.3.4.md](sco-xenix-386-2.3.4.md) | the installed Xenix disk (type 4, 62 MB) | C: `sco-xenix-386-2.3.4-standard.img` | standard cards |
| SCO Xenix 386 2.3.4 - serial login on COM2 | [sco-xenix-386-2.3.4.md](sco-xenix-386-2.3.4.md#serial-logins) | the Xenix disk with logins on COM1 and COM2 and a user `guest`; open the COM2 tab, press Enter | C: `sco-xenix-386-2.3.4-serial.img` | standard cards |
| Slackware 3.3 - floppies | [slackware-3.3.md](slackware-3.3.md) | the boot floppy (bare.i), the root disk in B: | A: `slackware-3.3-boot-bare.img`, B: `slackware-3.3-root-color.img` | standard cards; 16 MB |
| Slackware 3.3 - hard disk | [slackware-3.3.md](slackware-3.3.md) | the installed Slackware disk (type 28, 68 MB) | C: `slackware-3.3-installed.img` | standard cards; 16 MB |
| Slackware 3.3 - serial login on COM2 | [slackware-3.3.md](slackware-3.3.md#serial-logins) | the installed Slackware disk with logins on COM1 and COM2 and a user `tester`; open the COM2 tab, press Enter | C: `slackware-3.3-serial.img` | standard cards; 16 MB |

### 486 CS4031 (`pcat486-cs4031`)

Every one of these has the board's 16 MB (the CS4031 board's default) and its own BIOS settings.

| Setup | Page | What it starts | Disks | Cards and settings |
|---|---|---|---|---|
| COHERENT 4.0.1 | [coherent-4.0.1.md](coherent-4.0.1.md) | the installed COHERENT disk (type 36, 68 MB); log in as root | C: `coherent-4.0.1.img` | standard cards |
| COHERENT 4.0.1 - starts the installer | [coherent-4.0.1.md](coherent-4.0.1.md) | disk 1 of 5; add a blank disk (type 36) as C: first | A: `coherent-4.0.1-disk1.img` | standard cards |
| Duke Nukem 3D shareware | [duke-nukem-3d-shareware.md](duke-nukem-3d-shareware.md) | the MS-DOS 6.22 disk, with the Cirrus card as the screen (VESA 640 x 480) | C: `msdos-6.22-ami486.img` | Cirrus GD5428 in slot 5 in place of the VGA card |
| ELKS 0.9.2 | [elks-0.9.2.md](elks-0.9.2.md) | ELKS from the floppy; log in as root | A: `elks-0.9.2-fd1440-minix.img` | standard cards |
| FreeBSD 2.2.8 | [freebsd-2.2.8.md](freebsd-2.2.8.md) | the installed FreeBSD disk (type 32, 127.5 MB); log in as root | C: `freebsd-2.2.8.img`, CD: `freebsd-2.2.8-mini.iso` | standard cards; CD drive on |
| FreeBSD 2.2.8 - serial login on COM2 | [freebsd-2.2.8.md](freebsd-2.2.8.md#serial-logins) | the installed disk with logins on COM1 and COM2 and a user `tester`; no mouse; open the COM2 tab | C: `freebsd-2.2.8-serial.img` | standard cards, no mouse |
| FreeBSD 2.2.8 - starts the installer | [freebsd-2.2.8.md](freebsd-2.2.8.md) | the boot floppy and the mini CD; add a blank disk (type 32) first | A: `freebsd-2.2.8-boot.img`, CD: `freebsd-2.2.8-mini.iso` | standard cards; CD drive on |
| FreeDOS 1.3 - starts the installer | [freedos-1.3.md](freedos-1.3.md) | the Legacy CD's boot floppy, the CD in the drive | A: `freedos-1.3-legacy-cd-boot.img`, CD: `freedos-1.3-legacy-cd.iso` | standard cards; CD drive on |
| MINIX 2.0.4 - floppy | [minix-2.0.4.md](minix-2.0.4.md) | MINIX from the floppy | A: `minix-2.0.4-1440kB.img` | standard cards |
| MINIX 2.0.4 - hard disk | [minix-2.0.4.md](minix-2.0.4.md) | the installed MINIX disk (type 36, 68 MB) | C: `minix-2.0.4-64MB.img` | standard cards |
| MS-DOS 6.22 | [ms-dos-6.22.md](ms-dos-6.22.md) | the installed MS-DOS disk (type 36, 68 MB) | C: `msdos-6.22-ami486.img` | standard cards |
| NetBSD 1.3.3 | [netbsd-1.3.3.md](netbsd-1.3.3.md) | the installed NetBSD disk (type 32, 127.5 MB); log in as root | C: `netbsd-1.3.3.img` | standard cards |
| NetBSD 1.3.3 - serial login on COM2 | [netbsd-1.3.3.md](netbsd-1.3.3.md#serial-logins) | the installed disk with logins on COM1 and COM2 and a user `tester`; no mouse; open the COM2 tab | C: `netbsd-1.3.3-serial.img` | standard cards, no mouse |
| NetBSD 1.3.3 - starts the installer | [netbsd-1.3.3.md](netbsd-1.3.3.md) | the boot floppy; add a blank disk (type 32) as C: and a DOS disk holding the sets as D: first | A: `netbsd-1.3.3-boot.img` | standard cards |
| NetWare 3.12 | [netware-3.12.md](netware-3.12.md) | the installed NetWare server: MS-DOS starts it by itself; console prompt `RETRO:` | C: `netware-3.12.img`, D: `netware-3.12-sys.img` | standard cards (NE2000 at 300h, interrupt 2) |
| NetWare 3.12 - starts the installer | [netware-3.12.md](netware-3.12.md) | MS-DOS with the INSTALL disk in A:; type `A:` and `INSTALL` | C: `netware-3.12-install-dos.img`, D: `netware-3.12-install-sys.img` (blank), A: `netware-3.12-install.img` | standard cards |
| OS/2 Warp 3 | [os2-warp3.md](os2-warp3.md) | the installed OS/2 disk (type 32, 127.5 MB), VGA | C: `os2-warp3.img`, CD: `os2-warp3-blue-8200-en.iso` | standard cards; CD drive on |
| OS/2 Warp 3 - Cirrus 1 MB (BIOS 1.41) | [os2-warp3.md](os2-warp3.md) | the OS/2 disk with the Cirrus card; Selective Install adds its driver from the CD | C: `os2-warp3.img`, CD: `os2-warp3-blue-8200-en.iso` | Cirrus GD5428 (1 MB, the card's own BIOS 1.41) in slot 5; no network card; CD drive on |
| OS/2 Warp 3 - Cirrus 2 MB (BIOS 1.21) | [os2-warp3.md](os2-warp3.md) | the OS/2 disk with the 2 MB Cirrus card; the driver from the CD drops to VGA (a known bug) | C: `os2-warp3.img`, CD: `os2-warp3-blue-8200-en.iso` | Cirrus GD5428 with 2 MB and the Cirrus BIOS 1.21 ROM file in slot 5; no network card; CD drive on |
| OS/2 Warp 3 - Cirrus 2 MB (BIOS 1.21, IBM driver 0.41) | [os2-warp3.md](os2-warp3.md) | the OS/2 disk for IBM's Cirrus driver 0.41 (folder `CL_54xx_041` in the PC/AT `Downloads` folder), for 1024 x 768 in 65 536 colours | C: `os2-warp3.img` (no CD) | as the one above; no CD drive |
| OS/2 Warp 3 - Sound Blaster 2.0 | [os2-warp3.md](os2-warp3.md) | the OS/2 disk; Selective Install adds multimedia from the CD | C: `os2-warp3.img`, CD: `os2-warp3-blue-8200-en.iso` | Sound Blaster 2.0 in slot 3 (IRQ 5) in place of the printer port; no network card; CD drive on |
| OS/2 Warp 3 - starts the installer | [os2-warp3.md](os2-warp3.md) | boot disk 0 in A: (disk 1 when asked), the CD in the drive; add a blank disk (type 32) first | A: `os2-warp3-cd-boot-disk0.img`, CD: `os2-warp3-blue-8200-en.iso` | standard cards; CD drive on |
| OS/2 Warp Connect - starts the installer | [os2-warp3.md](os2-warp3.md) | the Warp Connect CD; its boot disks are in the PC/AT `Downloads` folder; add a blank disk first | CD: `os2-warp-connect-3.iso` | standard cards; CD drive on |
| QNX 4.0 demo | [qnx-4.0-demo.md](qnx-4.0-demo.md) | the QNX 4.0 demo floppy with Photon | A: `qnx-4.0-demo.img` | standard cards |
| QNX 4.25 - starts the installer | [qnx-4.25.md](qnx-4.25.md) | the QNX 4.25 boot floppy and CD; add a blank disk first | A: `qnx-4.25-boot.img`, CD: `qnx-4.25.iso` | standard cards; CD drive on |
| Quake 1.06 - installs onto the second disk | [quake-1.06.md](quake-1.06.md) | the Windows 95 CD-ROM boot floppy, the Quake 1.06 CUE/BIN disc; MS-DOS 6.22 as C:, an empty 127.5 MB disk (type 32) as D: | C: `msdos-6.22-ami486.img`, D: `quake-1.06-empty-127MB.img`, A: `windows-95-oem-boot-cdrom.img`, CD: `QUAKE106.CUE` | standard cards; CD drive on; math unit (`--fpu=true`, a 486 DX) |
| Quake shareware 1.01 - starts the installer | [quake-shareware-1.01.md](quake-shareware-1.01.md) | the Windows 95 CD-ROM boot floppy and the Quake 1.01 CD, with the MS-DOS 6.22 disk | C: `msdos-6.22-ami486.img`, A: `windows-95-oem-boot-cdrom.img`, CD: `quake-shareware-1.01.iso` | standard cards; CD drive on; math unit |
| SCO Xenix 386 2.3.4 | [sco-xenix-386-2.3.4.md](sco-xenix-386-2.3.4.md) | the installed Xenix disk (type 4, 62 MB) | C: `sco-xenix-386-2.3.4-standard.img` | standard cards |
| SCO UNIX 3.2.0 | [sco-unix-3.2.0.md](sco-unix-3.2.0.md) | the installed SCO UNIX disk (type 36, 68 MB); starts by itself; log in as root (password `retro1x9`) | C: `sco-unix-3.2.0.img` | standard cards; drive A: 1.2 MB |
| SCO UNIX 3.2.0 - starts the installer | [sco-unix-3.2.0.md](sco-unix-3.2.0.md) | the N1 boot floppy with a blank 68 MB disk (type 36); put in the other disks when asked | C: `sco-unix-3.2.0-install.img` (blank), A: `sco-unix-3.2.0-n1.img` | standard cards; drive A: 1.2 MB |
| Slackware 3.3 - floppies | [slackware-3.3.md](slackware-3.3.md) | the boot floppy (bare.i), the root disk in B: | A: `slackware-3.3-boot-bare.img`, B: `slackware-3.3-root-color.img` | standard cards |
| Windows 3.11 | [windows-3.11.md](windows-3.11.md) | the MS-DOS 6.22 + Windows 3.11 disk, VGA | C: `msdos-6.22-windows-3.11-ami486.img` | standard cards |
| Windows 3.11 - Cirrus GD5428 | [windows-3.11.md](windows-3.11.md) | the same disk with the Cirrus card as the screen; install its driver in Windows Setup | C: `msdos-6.22-windows-3.11-ami486.img` | Cirrus GD5428 (1 MB) in slot 5 in place of the VGA card |
| Windows 3.11 - Sound Blaster 2.0 | [windows-3.11.md](windows-3.11.md) | the same disk; the Sound Blaster driver is on Windows disk 4, in A: | C: `msdos-6.22-windows-3.11-ami486.img`, A: `windows-3.11-disk4.img` | Sound Blaster 2.0 in slot 3 (220h, IRQ 7, DMA 1) in place of the printer port |
| Windows 95 | [windows-95.md](windows-95.md) | the installed Windows 95 disk (type 32, 127.5 MB), VGA | C: `windows-95-ami486.img`, CD: `windows-95-oem-a-000-27722.iso` | standard cards; CD drive on |
| Windows 95 - Cirrus GD5428 1 MB | [windows-95.md](windows-95.md) | the same disk with the Cirrus card (1 MB) as the screen; the CD for its driver | C: `windows-95-ami486.img`, CD: `windows-95-oem-a-000-27722.iso` | Cirrus GD5428 (1 MB) in slot 5; no network card; CD drive on |
| Windows 95 - Cirrus GD5428 2 MB | [windows-95.md](windows-95.md) | the same, with 2 MB on the card | C: `windows-95-ami486.img`, CD: `windows-95-oem-a-000-27722.iso` | Cirrus GD5428 (2 MB) in slot 5; no network card; CD drive on |
| Windows 95 - Sound Blaster 2.0 | [windows-95.md](windows-95.md) | the same disk; Add New Hardware finds the card | C: `windows-95-ami486.img`, CD: `windows-95-oem-a-000-27722.iso` | Sound Blaster 2.0 in slot 3 in place of the printer port; no network card; CD drive on |
| Windows for Workgroups 3.11 - starts the installer | [windows-3.11.md](windows-3.11.md) | WfW 3.11 disk 1 in A: (type `A:SETUP`), on the MS-DOS 6.22 disk | C: `msdos-6.22-ami486.img`, A: `wfw-3.11-disk1.img` | standard cards (NE2000 in slot 2) |

The plain 486 (`pcat486`) has no setups: it starts no OS today (see [The boards](#the-boards)).

## How to start a machine yourself

Two programs can run a PC/AT: the desktop app (`retrocore`, built by
`src/Apps/RetroCore.Desktop/build.bat`) and the console host `retrocore-cli`
(`src/Apps/RetroCore.Cli`). The pages give the lines for `retrocore-cli`; in the desktop app the
same settings are in the machine's settings and slot list, and the same lines work in its
console.

Start a board with its settings on the command line:

```
retrocore-cli --machine pcat386 --machine-args "--ext-ram=15232"
```

and put the disks in with lines like these, typed in the console or kept in the machine's
start-up script, `startup-<machine id>.cli` in the PC/AT machine folder (for example
`startup-pcat386.cli`), which runs every time that machine starts:

```
machine.mount floppy minix-2.0.4-1440kB.img
machine.mount floppy --unit 1 other-disk.img
machine.mount hdd minix-2.0.4-64MB.img
machine.mount cdrom freedos-1.3-legacy-cd.iso
```

The slots are `floppy` (units 0-3, A: is unit 0), `hdd` (units 0 and 1) and `cdrom`. The CD
drive must be switched on first: `--cdrom=true`. `machine.slots` lists them. A new empty hard
disk: `machine.newdisk hdd my-disk.img` lists the sizes (the drive types of the loaded BIOS),
`machine.newdisk hdd my-disk.img --size 4` makes one.

**Use a copy of a kept disk.** The tests always run on a copy, so the kept images stay as they
were; a disk you mount yourself is written to.

### The cards

To put the NE2000 on a real network with the PC that runs RetroCore, see [cards/networking.md](cards/networking.md).

Every board starts with these cards in its eight ISA slots, each written as the board's own
setting (`--isaN=CARD[,JUMPER=VALUE...]`):

| Slot | Card | What it is |
|---|---|---|
| 1 | `serial,port=COM1` | serial port COM1 (3F8h, IRQ 4) |
| 2 | `ne2000,irq=2` | NE2000 network card, 300h, IRQ 2 (the AT routes it to IRQ 9) |
| 3 | `parallel` | printer port LPT1, 378h, IRQ 7 |
| 4 | empty | |
| 5 | `vga` | the video card |
| 6 | `atdisk` | hard disks (1F0h, IRQ 14) and floppy drives (3F0h, IRQ 6, DMA 2) |
| 7 | `serial,port=COM2` | serial port COM2 (2F8h, IRQ 3) |
| 8 | `ide2` | the second IDE channel, where the CD-ROM drive goes (170h, IRQ 15) |

The list is `src/PcAtDefaultCards.cs`. A page that needs another card says which, for example
`--isa3=sb20` puts a Sound Blaster 2.0 in slot 3 in place of the printer port.

Other settings used on these pages: `--ext-ram=N` (KB of memory above 1 MB, on the 286, 386
and plain 486), `--ram=N` (MB in total, on the CS4031 board: 1, 2, 4, 8, 16 or 32; 16 by
default), `--tty0=mouse` (a serial mouse on COM1), `--cdrom=true`, `--fpu=true` (on the CS4031
board: fit the math unit, making the processor a 486 DX; without it the 486 is a 486 SX. The
plain 486 always has the unit).

### BIOS settings and the setup programs

Each board keeps its BIOS settings (the CMOS: hard disk types, floppy sizes, boot order) the way
a real board does. Each OS page has a "BIOS settings" table with what to set for its disks, per
board; `PcAtOsDocsTests.EveryBiosSettingsTable_NamesTheTypeTheBoardGivesThatDisk` checks every
hard disk type in those tables against the board's own BIOS.

| Board | Setup program | How to open it |
|---|---|---|
| `pcat286` | Award "CMOS SETUP" | Ctrl+Alt+Esc while the BIOS shows "<PRESS CTRL-ALT-ESC FOR SETUP>". On the board as it comes this stops on a printer port defect today ([BUGS.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/BUGS.md), row "Parallel printer card on the PC/AT and its printer", case 4); it works with the printer card taken out (`--isa3=empty`). F10 saves, F1 leaves. |
| `pcat386` | DTK "ROM SETUP PROGRAM VERSION 2.0" | F1 when the BIOS stops with "Press F1 key to enter SETUP program" (it does so on a setup problem, such as a bad CMOS checksum). No key that opens it at any start was found in the BIOS (not verified that there is none). Item 1 holds the drives. |
| `pcat486` | none (the Bochs BIOS has none) | - |
| `pcat486-cs4031` | AMI "AMIBIOS SETUP PROGRAM" | F1 at "Press <F1> to RESUME" (a blank or bad CMOS), as the tests do; the steps are below. The BIOS also says "Hit <DEL>, If you want to run SETUP" while it starts (read from the BIOS file; not tried by a test). |

![Award 286 BIOS: the CMOS setup with a type 1 hard disk and a 360 KB floppy](images/board-286-award/bios-setup/01-cmos-setup.png)
![DTK 386 BIOS: the setup program's menu](images/board-386-dtk/bios-setup/01-setup-menu.png)
![DTK 386 BIOS: item 1, the system configuration, after a bad checksum (every drive NO)](images/board-386-dtk/bios-setup/02-system-configuration.png)

The pictures are taken by `PcAtBiosSetupPicturesTests.AwardBios286_WithoutThePrinterCard_CtrlAltEsc_OpensTheCmosSetup`
and `PcAtBiosSetupPicturesTests.DtkBios386_F1AtTheSetupStop_OpensTheRomSetupProgram`.

The BIOS keeps the CMOS over a reset of the machine, and the program keeps it in a file when the
machine stops, as the coin cell on a real board does: the next start reads it back
(`PcAtCmosBatteryTests.WhatTheGuestWrites_IsInTheNextMachine`). Where the file is, under the PC/AT machine folder (`Machines/PCAT/`
under the RetroCore root):

| File | What |
|---|---|
| `Setups/<board>/.in-use/Nvram/cmos-<board>.bin` | desktop app: the CMOS of the running machine, for example `Setups/pcat486-cs4031/.in-use/Nvram/cmos-pcat486-cs4031.bin`. The machine reads and writes this one. |
| `Setups/<board>/<setup name>/Nvram/cmos-<board>.bin` | desktop app: the CMOS kept in a saved setup. Saving the setup copies the running one here; loading the setup copies it back. A change made in the BIOS setup reaches a saved setup only when the setup is saved. |
| `Nvram/cmos-<board>.bin` | `retrocore-cli`: the CMOS of the running machine. Also where the desktop app kept it before there were setups (until 2026-11-18); its first start with setups copies it into the setup "Default" and leaves the file where it is. |

`<board>` is the machine id of the table at the top (`pcat286`, `pcat386`, `pcat486`,
`pcat486-cs4031`). The network card's address is kept beside it the same way, in
`ne2000-mac-<board>.bin`.

**A saved CMOS is not changed when a disk is mounted.** As on a real board, the drive types are
what was last set in the BIOS setup (`PcAtCmosBatteryTests.ASavedCmos_KeepsItsDriveType_WhenADiskIsMounted`).
When they do not match the disk, the desktop app's status line says so and says what to set
(`PcAtBiosSettingsNoteTests.SavedType32And144_WithType1DiskAnd360Diskette_BothDrivesSaySoAndHowToFix`);
each OS page has a "BIOS settings" table with the values for its disks. A board that has never
saved its CMOS (and every test run) takes the drive types from the disks mounted.


### The CS4031 board's BIOS setup

The CS4031 board starts with an empty CMOS, so its AMI BIOS stops at "Press <F1> to RESUME"
and the drives must be set up once, as on a new real board. The tests do it the same way
(`tests/AmiCs4031Setup.cs`):

1. F1 at the prompt opens the setup program.
2. Enter on STANDARD CMOS SETUP, then any key past the warning page.
3. Down six times to "Hard Disk C:", PgDn until it shows the type of your disk (the board
   gives a mounted disk a type; `machine.slots` shows it). Down twice to "Floppy Drive A:",
   PgDn until it shows the size of your floppy (360 KB, 1.2 MB or 1.44 MB).
4. Esc back to the menu. To start from A: before C: (needed while an installer is still
   restarting from its floppy), ADVANCED CMOS SETUP, Down twelve times to "System Boot Up
   Sequence", PgDn to "A:, C:", Esc.
5. F10, Y, Enter saves and restarts.


![AMI BIOS: the blank-CMOS prompt](images/board-486-ami/bios-setup/01-blank-cmos-prompt.png)
![AMI BIOS: the setup menu](images/board-486-ami/bios-setup/02-setup-menu.png)
![AMI BIOS: standard CMOS setup with a hard disk (type 36, 1024 x 8 x 17, 68 MB)](images/board-486-ami/bios-setup/03-standard-cmos-setup-with-hard-disk.png)
![AMI BIOS: standard CMOS setup without a hard disk](images/board-486-ami/bios-setup/03-standard-cmos-setup.png)
![AMI BIOS: boot order set to A: first](images/board-486-ami/bios-setup/04-advanced-cmos-setup-floppy-first.png)
![AMI BIOS: save and exit](images/board-486-ami/bios-setup/05-save-and-exit.png)


## Pictures

The pictures under `images/<os>/` are small PNG files with a colour table, written by the tests
through one helper, `GuestDesktopDriver.DocsPicture` in `tests/GuestDesktopDriver.cs`. A normal
test run writes none. To take them again, run the test by name with the run setting
`DocsPictures` set to `1`, for example with a `.runsettings` file:

```xml
<RunSettings>
  <TestRunParameters>
    <Parameter name="DocsPictures" value="1" />
  </TestRunParameters>
</RunSettings>
```

```
dotnet test tests/RetroCore.Machines.PCAT.Tests.csproj --settings docs.runsettings --filter "Name=Minix_BootsFromTheFloppy_ToLogin"
```

## Films of a test run (GIF)

Every OS test that saves its steps as PNG frames in its run folder (under the temporary folder)
also writes `steps.gif` there: the same frames as a slide show, one second each. A change of
screen size starts a new file (`steps-02.gif` and so on), so no frame is stretched.

To film the whole run, set the run setting `GifFilm` to a number of frames per second of machine
time (1 to 50). The film is `film.gif` in the run folder (`film-02.gif` and so on after a change
of screen size), plays at the machine's own speed, and is whole after every frame, so a failed
run still leaves one that plays. Without the setting no film is made and the run is not slowed.

```xml
<RunSettings>
  <TestRunParameters>
    <Parameter name="GifFilm" value="10" />
  </TestRunParameters>
</RunSettings>
```

The film is made by `ScreenGifRecorder` (Machines.Base, folder `Recording`), which any machine
with a device scheduler and a display chip can use, through `GifAnimationWriter`
(Abstractions, folder `Imaging`). Neither file goes into git.

The test `PcAtOsDocsTests` (fast, runs in the normal suite) checks that every picture a page
shows exists, and that every test this index names exists.

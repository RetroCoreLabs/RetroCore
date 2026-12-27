# PC-DOS 3.30

[Back to the index](README.md)

IBM's PC-DOS 3.30 (1987), the DOS that came with the IBM PS/2 and was sold for the PC/AT. It
runs in real mode only, so it works on every board. It is the first OS every PC/AT board is
tested with.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | green: starts from the floppy and from the IDE disk | `PcAtFloppyBootTests.Boot_286_from_pcdos_floppy`, `PcAtSeaBiosBootTests.Boot_286_from_ide_harddisk`, `PcAtHardDiskBootTests.Boot_with_hdd_reaches_dos_prompt_without_dying` |
| 386 | green: floppy and IDE disk; the Crynwr packet driver and mTCP ping reach a test gateway through the NE2000, and through the NE1000 in an 8-bit slot | `PcAtSeaBiosBootTests.Boot_386_from_pcdos_floppy`, `PcAtSeaBiosBootTests.Boot_386_from_ide_harddisk`, `PcAtNe2000OsTests.PcDos330_Ne2000PacketDriver_PingsTheTestGateway_On386`, `PcAtNe2000OsTests.PcDos330_Ne1000PacketDriver_InAn8BitSlot_PingsTheTestGateway_On386` |
| 486 plain | red: the Bochs BIOS does not start (see the index) | `PcAtSeaBiosBootTests.Boot_486_from_pcdos_floppy` |
| 486 CS4031 | green: BIOS setup, then DOS from the floppy | `PcAtCs4031BoardTests.AmiBios_SetupWritesTheCmos_AndBootsDosFromTheFloppy` |
| PC/XT (`pcxt`, package `RetroCore.Machines.PCXT`) | green from the floppy: DOS loads, keys typed reach the `A>` prompt, `dir` lists the disk; the Crynwr `NE1000.COM` packet driver and mTCP ping get replies from a test gateway through the NE1000. Not from a hard disk: the XT does not start from its hard disk yet (the XT package's TODO.md) | `BootDiagnosticTests.Boot_from_pcdos_floppy_loads_dos`, `BootDiagnosticTests.Keyboard_input_drives_dos_to_command_prompt`, `BootDiagnosticTests.Dos_dir_command_lists_disk_contents`, `XtNe1000Tests.PcDos330_Ne1000PacketDriver_PingsTheTestGateway_OnXt` (tests of the XT package) |

Run for these pictures on 2026-11-18: `Boot_386_from_pcdos_floppy`, `Boot_386_from_ide_harddisk`,
`PcDos330_Ne2000PacketDriver_PingsTheTestGateway_On386`, all passed.

## Media

Commercial software: the files below are what the tests use; match your own copy against the
checksums.

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `pcdos330.img` | `Media/Disks/` | 368 640 (one 360 KB floppy) | `402efc0f1a4895215cdfdbf851ec678a539a6a929a9c729c43b433970536b432` |
| `hd10.img` | `Media/HardDisks/` | 10 653 696 (a 10 MB disk) | `ede5b9038c9756c4471cc2f31094fc3c108b569d30083f8ea1dd935d55bb3cc0` |

Neither file is in this repository. The old RetroCore repository kept `pcdos330.img` at
`Emulated.Tests/Intel/FDC/TestData/pcdos330.img`; it was not moved over.
How `hd10.img` was made is not recorded in this package (not verified).

The RetroCore online media list (`Sources/online-sources.json` in the media catalogue package)
names apps.irata.online/IBM_PC/, which holds a PC-DOS 3.30 folder; its files were not compared
with `pcdos330.img`.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat286` | type 1: 306 cylinders, 4 heads, 17 sectors (10 MB), for `hd10.img` | 360 KB | A: then C: (this BIOS has no setting for it) | - |
| `pcat386` | type 1: 306 cylinders, 4 heads, 17 sectors (10 MB), for `hd10.img` | 360 KB | A: then C: (this BIOS has no setting for it) | - |
| `pcat486-cs4031` | type 1: 306 cylinders, 4 heads, 17 sectors (10 MB), for `hd10.img`; Not Installed when you start from the floppy only | 360 KB | C:, A: (the BIOS's default); A:, C: to start from the floppy while `hd10.img` is in C: | - |

Measured on the CS4031 board: with type 32 and 1.44 MB saved instead (the settings of a
board set up for another disk) `hd10.img` stops with "C: drive error" and DOS does not start
(`PcAtHd10BiosSettingsTests.AmiBios_Hd10_WithType32And144Floppy_FailsWithCDriveError_AndDosNeverStarts`);
with type 1 and 360 KB it starts to `C>`
(`PcAtHd10BiosSettingsTests.AmiBios_Hd10_WithType1And360Floppy_BootsPcDosToTheCPrompt`).

The plain 486 (`pcat486`) starts no OS today (see the index); its BIOS has no setup program.

| Machine | Settings |
|---|---|
| `pcxt` (PC/XT) | none to make: the XT has no BIOS setup program and no battery-backed settings. It starts from the floppy in A:. The BIOS is a machine setting (`--bios=`, see the XT package README); the PC-DOS tests used the default. |

## Setups

| Setup | Board | What differs |
|---|---|---|
| PC-DOS 3.30 - floppy | `pcat286`, `pcat386` | the 360 KB floppy `pcdos330.img`, read-only; standard cards |
| PC-DOS 3.30 - hard disk | `pcat286`, `pcat386` | the 10 MB disk `hd10.img` (type 1); standard cards |
| PC-DOS 3.30 | `pcxt` (PC/XT) | the same 360 KB floppy, read-only, on the XT's standard cards (CGA, printer port, the NE1000 network card at 320h, IRQ 3) |

There is no PC-DOS setup for the CS4031 board.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

On the 386 board:

```
retrocore-cli --machine pcat386
machine.mount floppy pcdos330.img
```

DOS asks for the date and time; Enter twice gives the `A>` prompt. To start from the hard disk
instead, mount a copy of `hd10.img` with `machine.mount hdd <your copy>` and no floppy.

The 286 board (`pcat286`) works the same way. On the CS4031 board (`pcat486-cs4031`) set
Floppy Drive A: to 360 KB in the BIOS setup first (see the index).

## The hard disk

The tests do not build a hard disk for PC-DOS; they start the kept `hd10.img`. A test that
runs FDISK, FORMAT and SYS on a blank disk is still to be written (TODO.md).

## Drivers

Network: the Crynwr packet driver for the NE2000 (`NE2000.COM`, from crynwr.com
`pktd11.zip`, version 11.4.3) and mTCP (brutman.com/mTCP, version 2026-10-10). The test puts
`NE2000.COM`, `PING.EXE` and an mTCP configuration file onto a copy of the floppy in memory
and types:

```
SET MTCPCFG=A:\MTCP.CFG
NE2000 0x60 2 0x300
PING -count 3 10.0.2.2
```

The configuration file says `PACKETINT 0x60`, `IPADDR 10.0.2.15`, `NETMASK 255.255.255.0`,
`GATEWAY 10.0.2.2`. The card is the default one in slot 2 (300h, IRQ 2, which the AT turns
into IRQ 9). In the test the gateway is a small answering program inside the test; with the
app you need a host network setting for the card, which was not tried with PC-DOS.

The NE1000 (the 8-bit Novell card) works the same way with `NE1000.COM` from the same
collection. Its test (`PcDos330_Ne1000PacketDriver_InAn8BitSlot_PingsTheTestGateway_On386`)
takes the NE2000 out of slot 2 and COM2 out of slot 7, puts the NE1000 in the 8-bit slot 7 at
320h on IRQ 3 (`--isa2=empty --isa7=ne1000,io=320,irq=3`) and types
`NE1000 0x60 3 0x320` in place of the NE2000 line; ping gets three replies.

## Known problems

- The plain 486 does not start (BUGS.md, "PC/AT 486 with the Bochs BIOS does not boot").

## Pictures

![The DTK 386 BIOS and the DOS date prompt, started from the floppy](images/pc-dos-3.30/01-date-prompt-floppy.png)
![The same, started from the IDE hard disk](images/pc-dos-3.30/02-date-prompt-hard-disk.png)
![The NE2000 packet driver and mTCP ping](images/pc-dos-3.30/03-ne2000-ping.png)
![The NE1000 packet driver in an 8-bit slot and mTCP ping](images/pc-dos-3.30/04-ne1000-ping.png)

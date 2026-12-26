# MS-DOS 6.22

[Back to the index](README.md)

Microsoft's last stand-alone DOS (1994), on three 1.44 MB floppies. On the CS4031 486 board it
is the base Windows 3.11 is installed on.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | not tried | |
| 386 | not tried | |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: Setup runs from floppy 1, makes the partition and restarts from the floppy into "Starting MS-DOS"; the rest of the install was done by hand and the disk is kept | `PcAtOtherOsBootTests.Diagnose_MsDos622_SetupRestart_OnAmi486Board` |

Run for these pictures on 2026-11-18: `Diagnose_MsDos622_SetupRestart_OnAmi486Board`, passed.

## Media

Commercial software: product "MS-DOS 6.22", the three-floppy upgrade set (Disk 1 - Setup,
Disk 2, Disk 3). Match your copies against these (each 1 474 560 bytes, in `Media/Disks/`):

| File | Disk | SHA-256 |
|---|---|---|
| `msdos-6.22-disk1.img` | Disk 1 - Setup | `b88030401122d234ea6aafba3cfed7de2b7b1782700a67be5498edca6f9fec5d` |
| `msdos-6.22-disk2.img` | Disk 2 | `e1d48a415495a17d65316d5328a91d7df0910fb1e42b0b07e7dbf8a4b4df305a` |
| `msdos-6.22-disk3.img` | Disk 3 | `52a3b4e7f5973c38f2517dbb20426bf5c8bd62f202e84a85d3d7283401d5e63c` |

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `msdos-6.22-ami486.img` and for the blank disk Setup installs on | 1.44 MB | A:, C: while Setup still restarts from its floppy; C:, A: (the BIOS's default) for the installed disk | - |

## Setups

| Setup | Board | What differs |
|---|---|---|
| MS-DOS 6.22 | `pcat486-cs4031` | the installed disk `msdos-6.22-ami486.img` (type 36, 68 MB); standard cards |

The same disk is also C: in the setups "Windows for Workgroups 3.11 - starts the installer", "Quake shareware 1.01 - starts the installer", "Quake 1.06 - installs onto the second disk" and "Duke Nukem 3D shareware", so what one of them writes to it the others see.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The finished disk is `msdos-6.22-ami486.img` in `Media/HardDisks/` (71 303 168 bytes; SHA-256
`461bd6f79e8ef2877e79f641b314d64ede4f01114eb203b09370a4fa1305e618`).

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of msdos-6.22-ami486.img>
```

In the BIOS setup (see the index) set Hard Disk C: to the type the board gives the disk and
Floppy Drive A: to 1.44 MB.

## The hard disk

1. A blank disk of 1024 x 8 x 17 (68 MB, the size the test uses): `machine.newdisk hdd msdos.img`
   lists the CS4031 BIOS's types; pick the one with that size (type 36 on this BIOS, as the
   setup picture in the index shows).
2. BIOS setup: Hard Disk C: to that type, Floppy Drive A: 1.44 MB, and System Boot Up Sequence
   "A:, C:". The BIOS's own default is C: first, and after Setup has written a partition table
   with no active partition the restart would stop at "NO ROM BASIC - SYSTEM HALTED".
3. Disk 1 in A:, start. At "To set up MS-DOS now, press ENTER." press Enter.
4. "Configure unallocated disk space": Enter.
5. "Setup will restart your computer now.": Enter. The board starts from the floppy again
   ("Starting MS-DOS"). This far is the test.
6. The rest was done by hand on 2026-11-09 (a live session, not a test), and its steps were not
   written down. What MS-DOS 6.22 Setup normally asks after the restart (format C:, Disks 2 and
   3, take the floppy out) is general knowledge, not checked here. A full install test is in
   TODO.md.

## Drivers

None that a test checks.

## Known problems

None recorded for MS-DOS itself.

## Pictures

![Setup's welcome screen](images/ms-dos-6.22/01-setup-welcome.png)
![Configure unallocated disk space](images/ms-dos-6.22/02-configure-disk-space.png)
![Setup will restart your computer now](images/ms-dos-6.22/03-setup-restarts.png)
![Starting MS-DOS after the restart](images/ms-dos-6.22/04-starting-ms-dos.png)

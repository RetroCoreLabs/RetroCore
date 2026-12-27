# QNX 4.25

[Back to the index](README.md)

QNX 4.25 is the full QNX 4 release from QNX Software Systems: a real-time Unix-like system,
installed from a boot floppy and a CD onto a hard disk. It needs a 386 or later. The smaller
QNX 4.0 demo floppy has its own page, [qnx-4.0-demo.md](qnx-4.0-demo.md).

**No test has installed QNX 4.25 yet.** There is a setup that starts its installer, and one
exploration test that runs the installer and stops where it fails. Nothing on this page is
"green".

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tested | |
| 486 plain | not tested (the Bochs BIOS starts no OS today, see the index) | |
| 486 CS4031 | red: the installer finds the disks, the CD-ROM drive and the NE2000 (300h, IRQ 9) by itself, makes the QNX partition and installs the base archive `qnx-4.25-01.tarx`; it then stops on the next part, OS Patch Level E (`qnx-4.25-01E.tarx`), with "Error reading archive", and after Continue shows "Write Error" again and again (measured 2026-11-19) | `PcAtNe2000QnxTests.Explore_Qnx425Boot` (an exploration test, run by name) |

The cause is open: [BUGS.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/BUGS.md), row "QNX 4.25 install from its CD on the PC/AT".
What was measured there: every CD sector the guest read for the failing archive is byte for
byte the same as the ISO, so the CD path delivers the right data; the "Write Error" boxes point
at the writes to the hard disk. The TCP/IP Runtime licence key on the media is not taken by the
licence box, so there is no QNX TCP/IP either (a problem of the media; see the BUGS.md row).

## Media

Commercial software. Internet Archive item `unix_x86`, file `QNX_4.25.rar` (the full CD); the
licence keys are in the CD's `LICENSES.TXT`.

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `qnx-4.25-boot.img` | `Media/Disks/` | 1 474 560 (one 1.44 MB floppy) | `64fc3c5bfcd94dfd160cd67015ae42e4cf053b578d4ca08d272b232c508bb047` |
| `qnx-4.25.iso` | `Media/CD/` | 266 946 560 | `7c7443e24d25359f6461dd79cc89a305e9c3aa1f2bf002166f5f996be1f7f531` |

The checksums are of the files on the machine where this page was written (2026-11-21).

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 32: 1024 cylinders, 15 heads, 17 sectors (127.5 MB), the type the exploration run set (it then mounted a blank 130 MB disk); not tested with a disk of exactly that size | 1.44 MB | A:, C: (the installer starts from the floppy) | `--cdrom=true` |

The other boards were not tried with QNX 4.25.

## Setups

| Setup | Board | What it holds |
|---|---|---|
| QNX 4.25 - starts the installer | `pcat486-cs4031` | the boot floppy in A:, the CD in the CD drive (CD drive on), the board's standard cards, and BIOS settings saved by the board's setup program. No hard disk: add a blank one first (`machine.newdisk hdd qnx425.img --size 32`, then `machine.mount hdd qnx425.img`). |

How to pick a setup and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

Not tested beyond the point above. The lines the exploration run matches:

```
retrocore-cli --machine pcat486-cs4031 --machine-args "--cdrom=true"
machine.newdisk hdd qnx425.img --size 32
machine.mount hdd qnx425.img
machine.mount floppy qnx-4.25-boot.img
machine.mount cdrom qnx-4.25.iso
```

Set the boot order to A:, C: in the BIOS setup (see the index), then follow the installer
(the exploration run presses F2 through it).

## The hard disk

None is kept: no install has finished.

## Known problems

- The install stops on OS Patch Level E (see Status and the BUGS.md row).
- No QNX TCP/IP: the TCP/IP Runtime licence key on the media is refused.

# FreeDOS 1.3

[Back to the index](README.md)

FreeDOS is a free DOS, compatible with MS-DOS, still maintained. Release 1.3 is from 2022. The
"Legacy CD" edition boots from a floppy that loads a CD-ROM driver and installs from the CD.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | not tried | |
| 386 | not tried | |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: the boot floppy's CD driver finds the IDE CD-ROM drive and the installer on the CD starts | `PcAtOtherOsBootTests.FreeDos13_LegacyCd_OnAmi486Board_FindsTheCdAndStartsTheInstaller` |

Run for these pictures on 2026-11-18: that test, passed.

## Media

Free software. Official download: the FreeDOS 1.3 folder on ibiblio,
<https://www.ibiblio.org/pub/micro/pc-stuff/freedos/files/distributions/1.3/official/>
(checked 2026-11-18: it lists `FD13-LegacyCD.zip` and `verify.txt`). Unpack `FD13-LegacyCD.zip`
and rename the two images inside (the zip was checked against that folder's `verify.txt`):

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `freedos-1.3-legacy-cd-boot.img` | `Media/Disks/` | 1 474 560 | `6abebf6b74c4f0a8d419e54e7baf16ac836c8d276ef3df7939f518e74eb9a590` |
| `freedos-1.3-legacy-cd.iso` | `Media/CD/` | 244 176 896 | `5dcd08fb4ff7ccc7944d20f3f571f55a2bb0f1c085fcaf9b1b4d653ed99661ca` |

The names of the two files inside the zip were not recorded here (not verified): one is the
1.44 MB boot floppy, the other the CD image.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | Not Installed (or the type of your own disk) | 1.44 MB | C:, A: (the BIOS's default); with no hard disk the BIOS starts from A: | `--cdrom=true` |

## Setups

| Setup | Board | What differs |
|---|---|---|
| FreeDOS 1.3 - starts the installer | `pcat486-cs4031` | the Legacy CD's boot floppy in A: and the CD in the CD drive (CD drive on); no hard disk: add a blank one first |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031 --machine-args "--cdrom=true"
machine.mount floppy freedos-1.3-legacy-cd-boot.img
machine.mount cdrom freedos-1.3-legacy-cd.iso
```

In the BIOS setup set Floppy Drive A: to 1.44 MB (see the index). The floppy loads the UDVD2 CD
driver ("attempting to use the UDVD2 CD driver, success", then "successfully started the CD
driver and extenstions for drive D:", FreeDOS's own spelling) and the installer asks "What is
your preferred language?" after about 340 million instructions.

## The hard disk

Not built yet: the test stops at the installer's first screen. To install, mount a blank disk
(`machine.newdisk hdd freedos.img --size <type>`, then `machine.mount hdd freedos.img`), set its
type in the BIOS setup and follow the installer. That has not been tried (TODO.md).

## Drivers

CD-ROM: UDVD2, loaded by the boot floppy. Nothing else tried.

## Known problems

None recorded.

## Pictures

![The CD driver finds the drive](images/freedos-1.3/01-cd-driver.png)
![The installer's first screen](images/freedos-1.3/02-installer-language.png)

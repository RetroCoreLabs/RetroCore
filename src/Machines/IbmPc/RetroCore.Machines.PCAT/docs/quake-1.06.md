# Quake 1.06 (from its CUE/BIN CD)

[Back to the index](README.md)

id Software's Quake 1.06 shareware disc, as a CUE sheet with one BIN file: a data track and ten
music tracks. This page installs it from the CD under MS-DOS 6.22 and runs it. The installer
needs about 78 MB free at once (it copies a 24.7 MB archive to the disk and unpacks 53.6 MB from
it), more than the 68 MB MS-DOS 6.22 disk has, so a second, empty hard disk of 127.5 MB is
added as D:. Only the data track is read; CD music does not play yet (the last item of the
CD plan).

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run it (Quake needs a 386 or better with a math unit) | |
| 386 | not tried (the 386 board has no math unit) | |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: FDISK and FORMAT make D:, INSTALL from the CUE/BIN disc unpacks to D:\QUAKE, the start screen shows, twelve demo frames each differ from the one before, and Quake's console log shows demo1 playing until quit | `PcAtQuakeTests.Quake106_FromItsCueBinDisc_InstallsOnABiggerDisk_AndRunsItsDemos` |

Run on 2026-11-21: `Quake106_FromItsCueBinDisc_InstallsOnABiggerDisk_AndRunsItsDemos`, passed
(about 23 minutes).

## Media

Commercial software (shareware): the Quake 1.06 CD, volume label `QUAKE106`. It is not in this
repository; match your copy against this (in `Media/CD/`):

| File | Folder | Bytes | SHA-256 |
|---|---|---|---|
| `QUAKE106.CUE` | `Media/CD/` | 862 | `e5e58736d62366082e048f47198ad54c93f9d09a973ba18982a8ba511fc6eb0` |
| `QUAKE106.BIN` | `Media/CD/` | 653 235 072 | `484390c7824f728ddb0b25404666a142a7b63ce3ff5bbd0b680472f5b5e9562` |

Mount the `.cue`, never the `.bin`: the BIN holds raw sectors with no track list, and a BIN on
its own is refused with a message that names the CUE sheet beside it.

Also needed: the MS-DOS 6.22 hard disk `msdos-6.22-ami486.img` ([MS-DOS 6.22](ms-dos-6.22.md))
and, only to copy its CD driver from, the Windows 95 boot floppy `windows-95-oem-boot-cdrom.img`
([Windows 95](windows-95.md)).

## BIOS settings

What to set in the board's BIOS setup (how to open it is in the
[index](README.md#bios-settings-and-the-setup-programs)).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `msdos-6.22-ami486.img`; Hard Disk D: type 32 (1024 cylinders, 15 heads, 17 sectors, 127.5 MB) for the new disk | 1.44 MB | C:, A: (the BIOS's own order; the floppy is only read from DOS) | Numeric Processor: Present (with `--fpu=true`) |

## Setups

| Setup | Board | What differs |
|---|---|---|
| Quake 1.06 - installs onto the second disk | `pcat486-cs4031` | MS-DOS 6.22 as C:, an empty 127.5 MB disk (type 32, `quake-1.06-empty-127MB.img`) as D:, the Windows 95 CD-ROM boot floppy in A:, the CUE/BIN disc `QUAKE106.CUE` in the CD drive; CD drive on; the math unit fitted (`--fpu=true`, a 486 DX) |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

Make the new disk with the Media tab's New disk at 127.5 MB (type 32), or any empty file of
133 693 440 bytes. Then:

```
retrocore-cli --machine pcat486-cs4031 --machine-args "--fpu=true --cdrom=true"
machine.mount hdd <a copy of msdos-6.22-ami486.img>
machine.mount hdd <the new disk> --unit 1
machine.mount cdrom QUAKE106.CUE
```

Set both drive types in the BIOS setup, start from C:, and, as the test types it:

1. `FDISK`, `5` (change disk), `2`, `1` (create), `1` (primary), Enter (whole disk), Esc, Esc,
   and a key at "System will now restart".
2. `FORMAT D: /V:QUAKE106`, `Y`.
3. With the floppy in A:, put the CD driver on C: and take the floppy out:

   ```
   COPY A:\UDVD2.SYS C:\
   COPY A:\SHSUCDX.COM C:\
   ECHO DEVICE=C:\UDVD2.SYS /D:FDCDX001>>C:\CONFIG.SYS
   ECHO C:\SHSUCDX /D:FDCDX001>>C:\AUTOEXEC.BAT
   ```

4. Reset. The CD is E: (after C: and D:). `E:`, `INSTALL`, "Which drive to install to?" `D`,
   Enter for `\QUAKE`, `Y` to create it. Unlike the 1.01 CD no README is shown: LHA's SFX
   unpacks at once (several minutes of emulated time), then "Prepare to enter Quake! Press any
   key to continue". Ctrl-C and `Y` stop the batch there, at `D:\QUAKE>`.
5. `QUAKE -condebug`. With no Sound Blaster it says sound effects are off; press Enter. The
   demos play. `` ` `` opens the console, `quit` ends it.

## Drivers

CD-ROM: UDVD2.SYS and SHSUCDX.COM copied from the Windows 95 boot floppy, drive name
`FDCDX001`. No sound card, mouse or network driver was set up.

## Known problems

- No CD music: play commands are refused on purpose until the CD audio step (very low
  priority, last in the plan).
- No sound effects: no `BLASTER` setting and no sound card was set up. Not tried.

## Pictures

![FORMAT D: done on the new 127.5 MB disk](images/quake-1.06/03-format-d.png)
![The install from the CUE/BIN disc finished](images/quake-1.06/04-installed.png)
![Quake 1.06 start: 320 x 200, no Sound Blaster](images/quake-1.06/01-start.png)
![The first demo playing](images/quake-1.06/02-demo.png)

The pictures are frames of `PcAtQuakeTests.Quake106_FromItsCueBinDisc_InstallsOnABiggerDisk_AndRunsItsDemos`
(its run folder `Screenshots/quake-1.06` in the PC/AT machine folder), copied here by hand.

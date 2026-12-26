# Quake shareware 1.01 (a game installed from CD)

[Back to the index](README.md)

id Software's Quake (1996), the shareware CD. This page installs it from the CD onto the
MS-DOS 6.22 hard disk and runs it, the way a user of the time would: DOS with a CD-ROM driver,
`INSTALL` on the CD, then `QUAKE` from the hard disk. Quake needs a 486 with the math unit (a
486 DX) and runs in protected mode under its own DOS extender (CWSDPMI). CD music is not part of
this page.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run it (Quake needs a 386 or better with a math unit) | |
| 386 | not tried (the 386 board has no math unit) | |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: installs from the CD to C:, starts from the hard disk, and the demos play until quit (console log checked) | `PcAtQuakeTests.QuakeShareware101_InstallsFromTheCd_AndRunsItsDemos` |

Run on 2026-11-18: `QuakeShareware101_InstallsFromTheCd_AndRunsItsDemos`, passed (about 15 minutes).

## Media

Commercial software (shareware): the Quake shareware 1.01 CD, volume label `QUAKE101`. It is
not in this repository; match your copy against this (in `Media/CD/`):

| File | Folder | Bytes | SHA-256 |
|---|---|---|---|
| `quake-shareware-1.01.iso` | `Media/CD/` | 110 837 760 | `d21b952c04785dce2ab0c4001cbe23f6e8dea8f499b4dfef455a7623f0355127` |

Also needed, from the other pages: the MS-DOS 6.22 hard disk `msdos-6.22-ami486.img`
([MS-DOS 6.22](ms-dos-6.22.md)) and the Windows 95 boot floppy
`windows-95-oem-boot-cdrom.img` ([Windows 95](windows-95.md)), whose free UDVD2 CD-ROM driver
and SHSUCDX are what DOS uses to read the CD.

## BIOS settings

What to set in the board's BIOS setup (how to open it is in the
[index](README.md#bios-settings-and-the-setup-programs)).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `msdos-6.22-ami486.img` | 1.44 MB | A:, C: while the boot floppy is used for the install; C: starts from the hard disk once the floppy is out | Numeric Processor: Present (with `--fpu=true`) |

## Setups

| Setup | Board | What differs |
|---|---|---|
| Quake shareware 1.01 - starts the installer | `pcat486-cs4031` | the MS-DOS 6.22 disk, the Windows 95 CD-ROM boot floppy in A:, the Quake 1.01 CD; CD drive on; the math unit fitted (`--fpu=true`) |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

Start the board with the math unit and the CD drive, and put a copy of the hard disk, the boot
floppy and the CD in:

```
retrocore-cli --machine pcat486-cs4031 --machine-args "--fpu=true --cdrom=true"
machine.mount hdd <a copy of msdos-6.22-ami486.img>
machine.mount floppy windows-95-oem-boot-cdrom.img
machine.mount cdrom quake-shareware-1.01.iso
```

The boot floppy's own AUTOEXEC.BAT starts Windows 95 Setup from the CD. The test uses a copy of
the floppy in memory whose AUTOEXEC.BAT holds only `SHSUCDX /D:FDCDX001`, so the floppy ends at
`A:\>` with the CD as drive D:. By hand: press Ctrl-C when Setup starts, or answer its first
question with Esc, and you are at `A:\>` as well (not tried by a test).

The install, as the test types it:

1. `DIR D:` - the directory of the CD shows.
2. `D:`, `CD \QUAKE_SW`, `INSTALL`.
3. "Which drive to install to?" `C`. "Enter directory name to copy into:" Enter (it offers
   `\QUAKE_SW`). "Create it?" `Y`.
4. The installer shows README.TXT: press Esc.
5. It unpacks the game (several minutes of emulated time) and ends with "Prepare to enter
   Quake! Press any key to continue". Ctrl-C, then `Y` to "Terminate batch job (Y/N)?", stops it
   there.
6. Put the CD driver on the hard disk, so C: starts with the CD drive as well:

   ```
   COPY A:\UDVD2.SYS C:\
   COPY A:\SHSUCDX.COM C:\
   ECHO DEVICE=C:\UDVD2.SYS /D:FDCDX001>>C:\CONFIG.SYS
   ECHO C:\SHSUCDX /D:FDCDX001>>C:\AUTOEXEC.BAT
   ```

7. Take the floppy out (`machine.unmount floppy`) and reset. DOS starts from C:.
8. `CD \QUAKE_SW`, `QUAKE -condebug`. `-condebug` writes Quake's console to
   `ID1\QCONSOLE.LOG`. With no Sound Blaster it says sound effects are off; press Enter. The
   demos then play in a loop. The `` ` `` key opens Quake's console, `quit` ends it.

## Drivers

CD-ROM: UDVD2.SYS and SHSUCDX.COM from the Windows 95 boot floppy, drive name `FDCDX001`. No
sound card, mouse or network driver was set up.

## Known problems

- **Quake stops with "OMPT=: cannot open" when PATH is empty.** Under the Windows 95 boot
  floppy PATH is set but empty, and Quake's start code (the DJGPP go32 stub v2.00) then cannot
  find its own file. This is a bug in the stub, not in the emulator: start Quake from the hard
  disk, whose AUTOEXEC.BAT sets `PATH C:\DOS`.
- No sound: there is no `BLASTER` setting and no sound card was set up. Not tried.
- Fixed while this page was written (2026-11-18): Quake's 320 x 200 screen was drawn twice in
  the top half of the screen (the VGA model), and the demo stopped after a second with "Error:
  Demo message > MAX_MSGLEN" because a 4-byte write at offset FFFD with 32-bit addressing put
  its last byte at offset 0 of the segment instead of at 10000 (the CPU). DOS 6.22 (code in the high memory area)
  copies disk data that way, so one byte of the demo file read came out wrong.

## Pictures

![Quake's start: 320 x 200, no Sound Blaster, "Press a key"](images/quake-shareware-1.01/01-start.png)
![The first demo playing in the Necropolis](images/quake-shareware-1.01/02-demo.png)
![Quake's console over the demo, before quit](images/quake-shareware-1.01/03-console.png)

The pictures are taken by `PcAtQuakeTests.QuakeShareware101_InstallsFromTheCd_AndRunsItsDemos`.

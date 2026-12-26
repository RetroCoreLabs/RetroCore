# Duke Nukem 3D shareware 1.3D (a DOS game in a VESA mode)

[Back to the index](README.md)

3D Realms' Duke Nukem 3D (1996), the shareware episode. This page runs it in its VESA screen
mode at 640 x 480 in 256 colours on the Cirrus Logic GD5428 card, whose video BIOS (version 1.41)
offers the VESA modes. The game goes through the BIOS for all of it, measured by the test
(2026-11-19): one VESA mode list call (4F00h), seven mode information calls (4F01h), one mode set
(4F02h), and 993 window moves (4F05h) up to the end of the demo frames, all made from real mode
through its DOS extender. It also asks once for the VBE 2.0 protected-mode interface (4F0Ah),
which this BIOS does not have. It is the DOS VESA program of the Cirrus card's plan.

## Status

| Board | Status | Test |
|---|---|---|
| 486 CS4031, Cirrus GD5428 | green: the card goes into the 640 x 480 256-colour VESA mode, shows its title picture and plays its first demo (eight frames in a row differ) | `PcAtDuke3dVesaTests.Duke3dShareware_RunsInTheVesaMode640x480_OfTheCirrusBios` |

Run for these pictures on 2026-11-19: passed (about 2 minutes, Release build).

Quake shareware 1.01 ([its page](quake-shareware-1.01.md)) does not use this card's VESA modes:
on the Cirrus card it lists only its own VGA modes, as it takes VESA modes only from a BIOS
with VESA 2.0, and the card's BIOS is older (from Quake's published source; the list was seen in
Quake's console, 2026-11-19).

## Media

Shareware, free to pass on: the Duke Nukem 3D shareware 1.3D files as the Internet Archive item
`3dduke13SW` keeps them (`emulator.zip`, the game's files already unpacked). Not in this
repository; put it in the PC/AT folder `Downloads/internetarchive/3dduke13SW/`:

| File | Bytes | SHA-256 |
|---|---|---|
| `emulator.zip` | 5 899 698 | `8d5f06827050d643f5338c6ad2ca01c0135f52802f691faf1c05f0402460bf3b` |

Also needed: the MS-DOS 6.22 hard disk `msdos-6.22-ami486.img` ([MS-DOS 6.22](ms-dos-6.22.md)).

## BIOS settings

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `msdos-6.22-ami486.img` | 1.44 MB | C:, A: | `--isa5=gd5428` (the Cirrus card is the screen) |

## Setups

| Setup | Board | What differs |
|---|---|---|
| Duke Nukem 3D shareware | `pcat486-cs4031` | the MS-DOS 6.22 disk (`msdos-6.22-ami486.img`) and the Cirrus GD5428 card in slot 5 in place of the VGA card, for the VESA 640 x 480 mode |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031 --machine-args "--isa5=gd5428"
machine.mount hdd <a copy of msdos-6.22-ami486.img>
```

Copy the files of `emulator.zip` to `C:\DUKE3D` (the test does it with the disk files package
before the start). In `DUKE3D.CFG` set:

```
ScreenMode = 1
ScreenWidth = 640
ScreenHeight = 480
FXDevice = 13
MusicDevice = 13
```

`ScreenMode = 1` is the game's VESA mode (its file calls it "Vesa 2.0"; it runs with the card's
older VESA BIOS). Device 13 is no sound and no music: the file's default, 0, is a Sound Blaster
with its FM chip, and with no such card the game stops at "Could not detect FM chip". Then:

1. `CD \DUKE3D`, `DUKE3D`. The game prints its start text, then sets 640 x 480.

   ![The title picture at 640 x 480](images/duke-nukem-3d-shareware/01-title-640x480.png)

2. Press nothing: the first demo plays.

   ![The first demo at 640 x 480](images/duke-nukem-3d-shareware/02-demo-640x480.png)

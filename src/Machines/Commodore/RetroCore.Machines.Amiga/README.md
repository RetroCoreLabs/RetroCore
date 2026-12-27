# RetroCore.Machines.Amiga

Commodore Amiga 500, PAL: MC68000 at 7.09379 MHz, 512 KB chip memory, up to 1.5 MB slow memory,
original chip set (Agnus, Denise, Paula), two 8520 CIAs. One to four floppy drives, keyboard, mouse,
joystick, sound, and two hard disk units that can be fitted: the A590 (SCSI) and an IDE port.

## Kickstart

The machine holds no ROM. Put a Kickstart file (256 KB or 512 KB) in the `ROMs` folder of the
machine's data folder. Kickstart 1.0, 1.1, 1.2, 1.3,
2.04, 3.1 and 3.1.4 are known by their checksum, under any file name, and can be chosen with for
example `--rom=1.3`. With no choice the machine takes `kickstart.rom`, and without that file the first
of 3.1, 3.1.4, 1.3, 2.04, 1.2, 1.1, 1.0 that is in the folder. 3.1.4 needs `icon.library` from a disk: with
it, put the Install3.1.4 disk in a second drive (`--floppy-drives=2`) beside the Workbench disk.

Workbench has been started from floppy with Kickstart 1.3, 2.04, 3.1 and 3.1.4.

## Options

| Option | What |
|---|---|
| `--rom=1.3` | Which Kickstart |
| `--slowram=0`, `512`, `1024`, `1536` | Memory in the trapdoor, in KB |
| `--floppy-drives=1` to `4` | DF0 to DF3 |
| `--a590=on` | A590 SCSI hard disk unit; it needs its boot ROM (`a590.rom`) to start from disk |
| `--a590ram=0`, `512`, `1024`, `2048` | Memory in the A590, in KB |
| `--ide=on` | IDE port, for Kickstart 3.1.4 |
| `--keyboard=us`, `gb`, `no`, `dk`, `se` | Which keyboard the on-screen keyboard shows |

Floppy images (`.adf`, 880 KB) go in `Disks`, hard disk images in `HardDisks`. The hard disk drives show
up only when the A590 or the IDE port is fitted.

## Memory

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory, repeated; the ROM while the overlay is on |
| `$A00000-$BFFFFF` | CIA-A and CIA-B |
| `$C00000-$D7FFFF` | Slow memory (`--slowram=0`, `512`, `1024` or `1536` KB); chip registers where there is none |
| `$DA0000-$DBFFFF`, `$DD0000-$DEFFFF` | IDE port, when fitted |
| `$DE0000-$DFFFFF` | Chip registers |
| `$E80000-$EFFFFF` | Where a card in the expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |

## What is missing

See [TODO.md](TODO.md).

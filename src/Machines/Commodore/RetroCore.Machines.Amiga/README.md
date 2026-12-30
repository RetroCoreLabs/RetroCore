# RetroCore.Machines.Amiga

**First start:** [the machine's help](src/Help/Amiga/about.md) has the Kickstart ROM, floppies, hard disks. In the program:
`machine.help amiga500`.

Two machines, both PAL. They share everything but the processor, two of the three custom chips and the memory map.

- **Amiga 1200** (`amiga1200`): MC68EC020 at 14.18758 MHz, 2 MB chip memory, advanced chip set (Alice, Lisa, Paula),
  IDE port. See "Amiga 1200" below.
- **Amiga 500** (`amiga500`): described first.

## Amiga 500

MC68000 at 7.09379 MHz, 512 KB chip memory, up to 1.5 MB slow memory,
original chip set (Agnus, Denise, Paula), two 8520 CIAs. One to four floppy drives, keyboard, mouse,
joystick, sound, and two hard disk units that can be fitted: the A590 (SCSI) and an IDE port.

### Kickstart

The machine holds no ROM. Put a Kickstart file (256 KB or 512 KB) in the `ROMs` folder of the
machine's data folder. Kickstart 1.0, 1.1, 1.2, 1.3,
2.04, 3.1 and 3.1.4 are known by their checksum, under any file name, and can be chosen with for
example `--rom=1.3`. With no choice the machine takes `kickstart.rom`, and without that file the first
of 3.1, 3.1.4, 1.3, 2.04, 1.2, 1.1, 1.0 that is in the folder. 3.1.4 needs `icon.library` from a disk: with
it, put the Install3.1.4 disk in a second drive (`--floppy-drives=2`) beside the Workbench disk.

Workbench has been started from floppy with Kickstart 1.3, 2.04, 3.1 and 3.1.4.

### Options

| Option | What |
|---|---|
| `--rom=1.3` | Which Kickstart |
| `--slowram=0`, `512`, `1024`, `1536` | Memory in the trapdoor, in KB |
| `--clock=off` | Leaves out the battery clock |
| `--floppy-drives=1` to `4` | DF0 to DF3 |
| `--a590=on` | A590 SCSI hard disk unit; it needs its boot ROM (`a590.rom`) to start from disk |
| `--a590ram=0`, `512`, `1024`, `2048` | Memory in the A590, in KB |
| `--ide=on` | IDE port, for Kickstart 3.1.4 |
| `--keyboard=us`, `gb`, `no`, `dk`, `se` | Which keyboard the on-screen keyboard shows |

Floppy images (`.adf`, 880 KB) go in `Disks`, hard disk images in `HardDisks`. The hard disk drives show
up only when the A590 or the IDE port is fitted.

### Memory

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory, repeated; the ROM while the overlay is on |
| `$A00000-$BFFFFF` | CIA-A and CIA-B |
| `$C00000-$D7FFFF` | Slow memory (`--slowram=0`, `512`, `1024` or `1536` KB); chip registers where there is none |
| `$DC0000-$DCFFFF` | Battery clock, on the odd bytes |
| `$DA0000-$DBFFFF`, `$DD0000-$DEFFFF` | IDE port, when fitted |
| `$DE0000-$DFFFFF` | Chip registers |
| `$E80000-$EFFFFF` | Where a card in the expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |

### Battery clock

The clock of the A501 memory card (OKI MSM6242B). It starts from the time of the computer RetroCore runs on.
A program can set it to another time; the difference is kept in the `Nvram` folder of the machine's setup.
The Workbench 1.3 disk reads it at the start with `SetClock load`; `SetClock save` sets it.

**One disk file is for one RetroCore window at a time.** A second window starts without the disk and says so in the red
line at the top. Close the first window, or mount the disk read-only in the second one.
**On macOS the second window is not stopped**: both write their own changes, and the disk is damaged.

## Amiga 1200

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory; the ROM until the first write to CIA-A |
| `$200000-$9FFFFF` | Fast memory of a card in the trapdoor (`--fastram=0`, `1024`, `2048`, `4096`, `6144` or `8192` KB), or more chip memory (`--chipram=4096` or `8192` KB) |
| `$A80000-$B7FFFF`, `$E00000-$E7FFFF` | Kickstart, seen again |
| `$BF0000-$BFFFFF` | CIA-A and CIA-B |
| `$D80000-$DEFFFF` | Gayle: IDE port at `$DA0000-$DBFFFF`, its number at `$DE1000` |
| `$DF0000-$DFFFFF` | Chip registers |
| `$E80000-$EFFFFF` | Where a card in the expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |

Kickstart 3.0, 3.1 and 3.1.4 for the A1200 are known by their checksum, under any file name: `--rom=3.0`. With no
choice the machine takes `kick-a1200.rom`, and without that file the first of 3.1, 3.0, 3.1.4 in the folder. The options
are `--rom`, `--chipram`, `--fastram`, `--cpucard`, `--floppy-drives` and `--keyboard`. The IDE port is always there, and there is no battery clock.

### Processor card

`--cpucard=blizzard1230-16` puts a Blizzard 1230 IV (1995) in the trapdoor: a 68030 with its MMU at 50 MHz, and memory
of its own. The number is the memory in MB: 1, 2, 4, 8, 16, 32, 64 or 128. `--cpucard=none` takes the card out. The card
takes the place of `--fastram`; the two together are refused.

- The card needs its own ROM, `blizzard-1230-iv.rom` (32,768 bytes), in the `ROMs` folder.
- Its memory lies round `$48000000`, half below and half above: 128 MB is `$44000000-$4BFFFFFF`.
- Hold the key `2` while the machine starts to switch the card off, for old programs. The 68EC020 then runs, without the
  card's memory. Power off brings the card back, and so do Ctrl and both Amiga keys held for more than 10 seconds.
- Not there: the socket for a 68882, the battery clock and the SCSI kit.
- How long the card waits for the main board and for its own memory is an assumption. No source for it was found.

A folder of the host can be a disk (`PC0:`): `machine.mount folder <path>`, then a reset. Archives (`.lha`, `.lzh`) in it are
shown as open drawers. The folder is never written to: changes go to `Saves` in the machine's home. It is a made-up
Zorro II card with a driver in its ROM; the code is in `src/Folders`.

Workbench 3.0 and 3.1 start from floppy, and Workbench 3.1 has been installed on a hard disk image with its own install
program and starts from it.

Kickstart 3.0 and 3.1 read an IDE disk by cylinder, head and sector. A disk image made elsewhere should be a
multiple of 516,096 bytes (16 heads of 63 sectors); what is above that cannot be read.

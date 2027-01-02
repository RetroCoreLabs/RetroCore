# RetroCore.Machines.ZXSpectrum

**First start:** [the machine's help](src/Help/Spectrum/about.md) has the ROM files, the keys, saved games and tapes. In the program:
`machine.help zxspectrum`.

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.ZXSpectrum/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sinclair ZX Spectrum on the RetroCoreLabs NuGet stack.

- **CPU**: Zilog Z80A (`RetroCore.CPU.Z80`).
- **Video / IO / IRQ**: the ULA from `RetroCore.Chips.Sinclair`
  (256×192 attribute-cell colour, 50 Hz IM 1 interrupt, port `$FE`); on the +2A and the +3 the gate array
  variant of the same chip.
- **Sound**: 1-bit Beeper (`Chips.Sinclair`) on every model; the 128, the +2, the +2A and the +3 add the
  AY-3-8912 from `Chips.GeneralInstruments`.
- **Input**: 8×5 matrix keyboard, on-screen virtual keyboard, Kempston +
  Sinclair joysticks; the +2, the +2A and the +3 have the two Sinclair sockets built in.
- **Storage**: saved games `.sna`, `.z80`, `.szx` (16K, 48K, 128 and +2 in all three; +2A and +3 as `.z80` and
  `.szx`; loaded and written); tapes `.tap`, `.tzx`,
  `.pzx`, `.csw` (played as pulses into the EAR input of the ULA); `SAVE` recorded to a new `.tap`. See
  *Saved games* and *Tapes* below.

## Variants

One `[Machine(Id="zxspectrum")]` class, enum-variant. Adding a model is one
enum value + one config-table row + ROM bytes.

| configId | Model | Status |
|---|---|---|
| `16k` | ZX Spectrum 16K (1982) | the 48K with memory at `$4000`-`$7FFF` only; runs the 48K ROM |
| `48k` (default) | ZX Spectrum 48K (1982) | Boots — banner regression gate |
| `+` / `plus` | ZX Spectrum+ (1984) | 48K hardware + plastic keyboard + reset button |
| `128k` / `128` | ZX Spectrum 128 "Toastrack" (1985/86) | 128 KB paging + AY-3-8912 |
| `+2` | ZX Spectrum +2 (1986, made by Amstrad) | the board of the 128 with its own two ROMs and two joystick sockets; starts in its menu with its two ROM files |
| `+2a` | ZX Spectrum +2A (made by Amstrad; year not known) | four ROMs, the second paging port `$1FFD` with its four memory maps of RAM only, the gate array with its own hold rules, a printer port that says "no printer", two joystick sockets; starts in its menu with its four ROM files |
| `+3` | ZX Spectrum +3 (1987, made by Amstrad) | as the +2A, and the uPD765A disk controller with the 3 inch drive A: and the second drive B:, see [Disks](#disks) |

What the 16K, the +2, the +2A and the +3 are built from:

| Fact | Source |
|---|---|
| +2: Z80A at 3.54690 MHz, 128 KB RAM, 32 KB ROM, three sound voices, built-in cassette recorder, two joystick ports | "Spectrum +2 Service Manual" (Amstrad), page 2 |
| +2: memory pages and port `$7FFD` as on the 128; the ROM is one 32 KB chip used as two of 16 KB; sound chip clock 1.7734 MHz | "ZX Spectrum +2" manual (Amstrad, 1986), pages 166 and 167 |
| +2: 228 T-states a line, 311 lines, 70908 T-states a frame, the same as the 128 | comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "The ZX Spectrum 128K / +2" |
| +2: JOYSTICK 1 is in the half-row 6 to 0 (IN 61438), JOYSTICK 2 in the half-row 1 to 5 (IN 63486), with the bit of each switch | "ZX Spectrum +2" manual, pages 139 and 197 |
| +2: the menu has Tape Loader, 128 BASIC, Calculator and 48 BASIC; Enter on Tape Loader does `LOAD ""`; 48 BASIC shows "© 1982 Amstrad" | "ZX Spectrum +2" manual, pages 15, 128, 19 and 29 |
| +2A, +3: 128 KB RAM as 8 pages of 16 KB, 64 KB ROM as 4 pages of 16 KB, Z80A at 3.54690 MHz, three sound voices, two joystick ports, printer port; +3: "integral 3 inch disk drive" | "Spectrum +3 Service Manual" (Amstrad), PDF page 2 |
| +2A, +3: port `$7FFD` (bits 0-2 RAM page at `$C000`, 3 screen, 4 low bit of the ROM number, 5 lock) and port `$1FFD` (bit 0 map of RAM only, bits 1-2 which map or bit 2 the high bit of the ROM number, 3 disk motor, 4 printer strobe); ROM 0 editor, 1 syntax, 2 +3DOS, 3 48 BASIC; the maps of RAM only are banks 0,1,2,3 / 4,5,6,7 / 4,5,6,3 / 4,7,6,3; after the lock "no further paging operations will work" | "ZX Spectrum +3" manual (Amstrad), chapter 8, part 24 |
| +2A, +3: both paging ports are write only; port `$0FFD` is the printer data, and bit 0 of a read is BUSY, "1" with no printer | "ZX Spectrum +3" manual, chapter 8, part 23 |
| +2A, +3: the timings of the 128; port addresses (`$7FFD`: bit 1 clear, bit 14 set, bit 15 clear; `$1FFD`: bit 1 clear, bit 12 set, bits 13-15 clear); a port that no device answers reads 255; bit 6 of port `$FE` is 0 with no tape signal; the waits 1, 0, 7, 6, 5, 4, 3, 2 from T-state 14365, for the banks 4 to 7, at the start of a memory cycle only; port `$FE` is not held | comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "ZX Spectrum +2A / +3" |
| +2A, +3: the menu has Loader, +3 BASIC, Calculator and 48 BASIC; two joystick sockets "at the left-hand side" | "ZX Spectrum +3" manual, chapters 2 and 10 |
| +3: port `$2FFD` reads the main status register of the disk controller (uPD765A), port `$3FFD` is its data register, read and written | "ZX Spectrum +3" manual, chapter 8, part 23 |
| +3: the built-in drive is A:, a second drive (Amstrad FD-1) on the socket at the back is B:; the Loader of the menu first tries a boot sector, then the files `*` and `DISK`, then the tape | "ZX Spectrum +3" manual, chapters 2, 5 and 10; chapter 8, parts 20 and 26 |
| +3: the controller's US0 picks the drive (US1 is not connected), DRQ is not connected, one motor line goes to both drives | "Spectrum +3 Service Manual" (Amstrad), circuit diagram, PDF page 19 |
| +3: +3DOS takes a second drive as connected when its drive status shows "ready" or "write protected" | read from the ROM: ROM 2 of versions 4.0 and 4.1, at `$1EDD` (SENSE DRIVE STATUS of unit 1, `AND $60`, `RET Z`) |
| +3: the answers of the disk controller (the main status register, the three status registers, the ends of READ DATA, WRITE DATA, READ ID and FORMAT A TRACK, the non-DMA mode) | uPD765 data sheet (NEC, December 1978) and its application note (March 1979) |
| +3: the two forms of a `.dsk` file | "Disk image file format" and "Extended DSK image definition" (the two published descriptions of the format) |
| +2A, +3: "48 BASIC" of the menu leaves `$30` in port `$7FFD` and `$04` in port `$1FFD` | measured with the ROMs in this machine |
| 16K: memory at `$4000`-`$7FFF` only | the zx-state File Format 1.5, ZXSTRAMPAGE ("For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved") |
| 16K: the timings of the 48K | comp.sys.sinclair FAQ, "16K / 48K ZX Spectrum Reference" |
| 16K: after the start P-RAMT is 32767 and RAMTOP is 32599 | measured with the 48K ROM in this machine |

Not known, and chosen: what a real 16K gives when an address above `$7FFF` is read. Here it is `$FF`, and a write there is
lost. How the two ROMs of the +2 differ from those of the 128 is in neither manual.

Not known for the +2A and the +3, and chosen:

- Whether the gate array holds the processor at the ports `$7FFD` and `$1FFD`: the FAQ says it is not known. No port
  cycle is held here.
- Where the picture of the gate array stands against that of the 128 (the FAQ names T-state 14364 for the top-left
  pixel and does not say how that number compares with the 128's). The picture is where the 128 has it.
- The address lines that pick port `$0FFD`, and bits 1 to 7 of a read of it. Taken: bit 1 clear and bits 12 to 15
  clear; the bits read 1.
- How the sound chip's three outputs are mixed: taken as on the +2.
- The year the +2A came out.
- The address lines that pick the ports `$2FFD` and `$3FFD`. Taken by the rule of `$1FFD`: bit 1 clear, bit 13 set,
  bits 14 and 15 clear; bit 12 picks the data register.
- Whether the interrupt output of the disk controller reaches the processor. It is not connected here; the ROM looks
  at the main status register.
- What the ready line of the real drive does while the motor is off. Here a drive is ready when a disk is in it.
- How far the head of the real drive goes past track 39. Here the drive has 42 tracks.
- Whether the reset of the +3 resets the disk controller. Here it does.
- What the write protect line of an empty 3 inch drive gives. The ROM finds the second drive only when it is "ready" or
  "write protected", so an empty drive reads "write protected" here. The manual says it the other way round (chapter 8,
  part 27, DD ASK 1: "If unit 1 is not-ready and write-protected, then unit 1 is missing"); the ROM is followed.
- The +3 manual says NOPs in held memory run at "2.66Mhz as opposed to the normal 3.55MHz". That number was not
  checked against this machine.

No printer can be plugged into the printer port.

## Running

Each bootable variant is exposed to the host as its own catalogue entry (a thin
`[Machine]` subclass — the CoCo / Apple II family pattern), so it appears both in
the CLI and in the Avalonia machine gallery:

| Catalogue id | Type | Model |
|---|---|---|
| `zxspectrum` | `ZXSpectrumMachine` | 48K (default) |
| `zxspectrumplus` | `ZXSpectrumPlusMachine` | ZX Spectrum+ (48K-class) |
| `zxspectrum128` | `ZXSpectrum128Machine` | ZX Spectrum 128 |
| `zxspectrumplus2` | `ZXSpectrumPlus2Machine` | ZX Spectrum +2 |
| `zxspectrumplus2a` | `ZXSpectrumPlus2AMachine` | ZX Spectrum +2A |
| `zxspectrumplus3` | `ZXSpectrumPlus3Machine` | ZX Spectrum +3 |
| `zxspectrum16k` | `ZXSpectrum16KMachine` | ZX Spectrum 16K |

- **CLI / SDL host:** `machine.start zxspectrum128` (or `zxspectrum`, `zxspectrumplus`, `zxspectrumplus2`, `zxspectrumplus2a`, `zxspectrumplus3`, `zxspectrum16k`).
- **Avalonia UI:** pick the **ZX Spectrum 128** card in the machine gallery.

In code: `new ZXSpectrum128Machine()` or `new ZXSpectrumMachine("128k")`.

## Known limitations

- **The ULA holds the processor back as the ULA of the 48K and of the 128K
  does**, in memory and port cycles, and a port that no device answers reads
  the floating bus. The gate array of the +2A and the +3 has its own rules
  (see the table above). Not modelled: the machines that do everything one T-state
  later, and the disturbed picture ("snow") when the I register points into
  the picture memory.

## ROM

**No ROM is embedded in the assembly — every image is loaded from disk.** Put the
files in the machine's ROM folder:

```
<RetroCore root>\Machines\ZXSpectrum\ROMs\
```

(`<RetroCore root>` is the data root named by the pointer file
`%USERPROFILE%\RetroCore\data-root.json`; on the first start that is the existing
`%MyDocuments%\RetroCore` on Windows.) Each is located, size- and MD5-verified by
the machine's `[MachineRom]` slots. The Sinclair ROMs are owned by Amstrad, who
granted permission to redistribute them freely for emulator use.

| Slot | File | Used by | Size | MD5 |
|---|---|---|---|---|
| `system48` | `48.rom` | 16K, 48K, Spectrum+ | 16 KiB | `4c42a2f075212361c3117015b107ff68` |
| `editor128` | `128-0.rom` | 128 (ROM 0, editor/menu) | 16 KiB | `b4d2692115a9f2924df92a3cbfb358fb` |
| `basic128` | `128-1.rom` | 128 (ROM 1, 48-BASIC) | 16 KiB | `6e09e5d3c4aef166601669feaaadc01c` |
| `editorplus2` | `plus2-0.rom` | +2 (ROM 0, editor/menu) | 16 KiB | `4ed7af4636308b8a48d7a35e6c5b546b` |
| `basicplus2` | `plus2-1.rom` | +2 (ROM 1, 48-BASIC) | 16 KiB | `b3db95931cc844efaeb82db9c171b9f3` |
| `editorplus2a`, `editorplus3` | `plus3-41-0.rom` or `plus3-40-0.rom` | +2A, +3 (ROM 0, editor/menu) | 16 KiB | `9833b8b73384dd5fa3678377ff00a2bb` (4.0), `dae4f68d3c2000a6ad6b5c4199448015` (4.1) |
| `syntaxplus2a`, `syntaxplus3` | `plus3-41-1.rom` or `plus3-40-1.rom` | +2A, +3 (ROM 1, syntax checker) | 16 KiB | `0f711ceb5ab801b4701989982e0f334c` (4.0), `2869753363029625e9c3068f8451731c` (4.1) |
| `dosplus2a`, `dosplus3` | `plus3-41-2.rom` or `plus3-40-2.rom` | +2A, +3 (ROM 2, +3DOS) | 16 KiB | `3b6dd659d5e4ec97f0e2f7878152c987` (4.0), `ba2c346195c3b337f4dec0f40d23b200` (4.1) |
| `basicplus2a`, `basicplus3` | `plus3-41-3.rom` or `plus3-40-3.rom` | +2A, +3 (ROM 3, 48-BASIC) | 16 KiB | `a148bcc575e51389e84fdf5d555c3196` (4.0), `ef7bf942a1c1f9ed5d583d0a49e26db7` (4.1) |

The **+2A and the +3 use the same four ROMs**, each the quarter of a 64 KB set. Two versions are known, 4.0 and 4.1
(the number is in the text of the self-test program in ROM 0). Both machines take 4.1 when it is there, and 4.0 only when
4.1 is missing. All four files must be of one version.

The **+2 needs its own `plus2-0.rom` and `plus2-1.rom`**: the first and the second half of its 32 KB ROM chip. Without
them it falls back to the 48K image, as the 128 does. The sums are those of the English +2.

The **128 needs both `128-0.rom` and `128-1.rom`** to boot its menu. ROM 1 is the
128's *own* modified 48-BASIC ROM — **not** the plain `48.rom`: the editor
cross-calls ROM 1 via `RST $28`, so substituting the 48K image makes the 128 boot
48 BASIC instead of its menu (this was the original "derail" bug). Without the 128
ROMs the 128 falls back to the 48K image (boots 48 BASIC, no menu).

Source (raw images, checksum-verified against the Sinclair Wiki):
- <https://raw.githubusercontent.com/rastersoft/fbzx/master/data/spectrum-roms/128-0.rom>
- <https://raw.githubusercontent.com/rastersoft/fbzx/master/data/spectrum-roms/128-1.rom>

Checksum reference (Sinclair Wiki ROM images):
<https://sinclair.wiki.zxnet.co.uk/wiki/ROM_images>

SHA-1 of the three files in the `ZXSpectrum/ROMs` folder under the RetroCore machines folder
(measured 2026-11-16; the user supplies them, none is in this package): `48.rom`
`5ea7c2b824672e914525d1d5c419d71b84a426a2`, `128-0.rom` `4f4b11ec22326280bdb96e3baf9db4b4cb1d02c5`,
`128-1.rom` `80080644289ed93d71a1103992a154cc9802b2fa`.

`48.rom` came from the old (pre-NuGet) Spectrum machine of this repository
(`Emulated.Machines/Sinclair/ZXSpectrum/ROMChips/48.rom`, same MD5).
That machine's code names <https://sourceforge.net/projects/cse/> as its source.

The permission: `Emulated.Machines/Sinclair/ZXSpectrum/ROMChips/amstrad-roms.txt` keeps Cliff
Lawson's (Amstrad) comp.sys.sinclair post of 31 August 1999. It lets emulators include the ROMs as
long as the copyright messages are not changed and the ROMs are not sold, and asks for this note:
"Amstrad have kindly given their permission for the redistribution of their copyrighted material
but retain that copyright".

## Disks

The ZX Spectrum +3 has the NEC uPD765A disk controller (`UPD765FDC` of `RetroCore.Chips.Nec`) at the ports `$2FFD` and
`$3FFD` (`SpectrumPlus3DiskPort`), run by the scheduler at 1 MHz, with every byte moved by the processor through the data
register. Bit 3 of port `$1FFD` is the motor. The drives are the storage slot `disk`: unit 0 is the built-in drive A:.
The setting `drive-b` (off as the +3 comes out of its box; `--drive-b=true`) plugs the second drive B: into the socket at
the back, as unit 1 of the slot. +3DOS looks for the second drive at power-on and at a reset, so the setting asks for a
new start; a disk put into B: afterwards is seen at once. Without the setting the slot has one unit, and +3DOS puts B: on
the built-in drive: it asks for "the disk for B:" to be put into it. Each drive has one head.

A disk is a `.dsk` file in one of its two forms, read by `CpcDiskImage` of `RetroCore.Machines.Base`:

| | "MV - CPC" | "EXTENDED CPC DSK" |
|---|---|---|
| Disk information block: tracks at 30h, sides at 31h | read | read |
| Size of a track | one size for all, bytes 32h-33h | a table from 34h, one byte a track, in units of 256 bytes |
| A track that was never formatted | a block that lists no sector | size 0 in the table, no block in the file |
| Track information block: track, side, sector size, number of sectors, gap 3, filler | read and written | read and written |
| Sector information list: C, H, R, N, ST1, ST2 | read and written | read and written, with the length of each sector |
| Sector sizes | the size of the track for every sector; 1800h bytes for size code 6 | each sector its own |

What the controller gives back to the program from the two status bytes of a sector: a checksum error in the ID field
(DE), a checksum error in the data (DE and DD), the deleted data mark (CM), a missing data mark (MA and MD), and for a track
without sectors the missing address mark (MA). A sector that is written loses its error bits; FORMAT writes the track
information block new.

Not built:

- Sectors that the extended form keeps several times because they read differently each time: the first copy is given
  every time.
- The data rate and recording mode bytes of the extended form, and the place of each sector on the track: the track is
  laid out as the controller formats one, with the gap 3 of the file.
- A file that grows: a track is formatted only when it fits in the room the file has for it.
- The second side of a disk with two sides (the drive has one head, and the disk cannot be turned over).
- The controller commands READ A TRACK and the three SCAN commands; they answer "invalid command".

What the +3 writes goes into the file at once; a disk put in read-only, or a file marked read-only, is write-protected.

A new, empty disk: each drive offers two kinds, to "New disk…" of the Storage window and to `machine.newdisk disk
<file> --kind <id>`. Both are one side of 40 tracks of 9 sectors of 512 bytes, a file of 194816 bytes.

| Id | Name | Made by | With the ROMs |
|---|---|---|---|
| `formatted` | Spectrum +3 disk, formatted | the layout `amstrad-pcw-180k` of `BlankDiskImageMaker` (`RetroCore.Media.DiskFiles`): every data byte E5h | `CAT` says "No files found" and "173K free"; `SAVE` and `CAT` work |
| `unformatted` | Spectrum +3 disk, unformatted | `CpcDiskImage.NewUnformatted(40, 1, 9, 2)`: no sector on any track | `FORMAT "A:"`, then `SAVE` and `CAT` work |

The first sector of a disk that `FORMAT` of the +3 ROM made holds E5h in every byte, as the formatted new disk does
(measured by `ZXSpectrumPlus3NewDiskTests`).

## Saved games

| File | Read | Written | Described in |
|---|---|---|---|
| `.sna` | 48K (49,179 bytes), 128K (131,103 and 147,487 bytes) | both | comp.sys.sinclair FAQ, file formats reference, ".SNA" |
| `.z80` | versions 1, 2 and 3 | version 3 | comp.sys.sinclair FAQ, "Z80 file format" |
| `.szx` | ZX-State version 1: blocks Z80R, SPCR, RAMP, AY, the rest by their length | version 1.4 | ZX-State file format specification 1.5 |

`SnapshotFiles.Read` gives a `SpectrumSnapshot`; `ZXSpectrumMachine.RestoreState` puts it into the machine through the bus
and the ports ($7FFD, $FFFD, $BFFD, $FE), and `CaptureState` reads it back the same way. A file for hardware the machine
does not have (a 128 or +2 file on a 16K or 48K, a 48K file on the 16K, a +2A or +3 file on a machine without port
`$1FFD`, a clone, a disk interface, a paged-in add-on ROM) is refused with a message that names it, before anything in the
machine is changed. A file of a 128 loads on the +2 and the other way round, and so do files of the +2A and the +3; a file
of a 16K loads on every model. A file of a 16K, 48K, 128 or +2 loads on the +2A and the +3 with `$04` in port `$1FFD`, so
that bit 4 of `$7FFD` picks between +3DOS and the 48 BASIC ROM. The disk controller of the +3 is in no saved game.

The model in the file: `.szx` has the machine numbers 0 (16K), 1 (48K), 2 (128), 3 (+2), 4 (+2A) and 5 (+3), with port
`$1FFD` in the block SPCR; a file of a +3 also gets the block `+3` (one drive, or two with the setting `drive-b`; the
motor bit), and the blocks `DSK` that name disk files are neither written nor read. `.z80` is written with
hardware 0 (48K), 4 (128) or 7 (+3), and with bit 7 of byte 37 for the 16K, the +2 and the +2A ("any 48K machine becomes a
16K machine, any 128K machines becomes a +2 and any +3 machine becomes a +2A"); hardware 12 (+2), 13 (+2A) and 8 (+3) are
read too. A `.z80` of a +2A or a +3 has the second header of 55 bytes, whose last byte is port `$1FFD`; one with a shorter
header is refused, because its memory map cannot be known. A 16K `.z80` has the three memory pages of a 48K file, the two
above `$7FFF` full of `$FF`. `.sna` has no place for the model: one of a +2 is a 128K file, and a 16K, a +2A and a +3 are not written as
`.sna` (it has no place for port `$1FFD` either). Two cases load with a warning instead: the
values of an AY sound chip in a 48K file on a machine without the chip, and a file made with the ZX Interface 1 plugged in.
They are left out, one line of the log says so, and `TryLoadProgramFile` gives the same sentence back. `.sp`, `.zx` and the other old kinds are not
read: no published description of them was found.

Not restored: the place in the picture frame (the T-state counter in `.z80` version 2 and 3 and in `.szx`). The ULA has no
way to set it. It is written on save.

In the program: drop the file on the window or `machine.load <file>`; `zxspectrum.save <file>` writes one and never writes
over a file.

## Tapes

| File | Read | Described in |
|---|---|---|
| `.tap` | every block, as a standard speed block with a 1 second pause | comp.sys.sinclair FAQ, file formats reference, ".TAP" |
| `.tzx` | every block of version 1.20: ID 10 to 15, 18, 19, 20 to 28, 2A, 2B, 30 to 35, 5A, and the old 16, 17, 34, 40; an unknown ID is passed over by its length | TZX format, revision 1.20 |
| `.pzx` | PZXT, PULS, DATA, PAUS, BRWS, STOP; an unknown tag is passed over | PZX format specification 1.0 |
| `.csw` | version 1 and 2, RLE and Z-RLE | CSW format specification, versions 1.01 and 2.00 |

`TapeFiles.Read` gives a list of `TapeBlock`; `TapeDeck` plays them as pulses, counted in T-states of the 3.5 MHz clock, and
a device on the scheduler puts the level on the EAR input of the ULA, so the ROM loader and every custom loader read the
real signal. `LOAD ""` (or the Tape Loader of the menu of the 128 and the +2) loads it. Blocks that choose between parts of a tape (ID 28)
show no menu: the tape plays on. A "stop the tape if in 48K mode" block (ID 2A) stops a 16K, a 48K, a Spectrum+, and a
128 or +2 whose paging is locked.

`SAVE` is recorded from the MIC output: `TapeRecorder` knows the pilot, sync and bit lengths of the ROM's own routine and
writes each block that was sent to a new file `saved-NNN.tap` in the tape folder. A custom save routine with other pulse
lengths is not recorded.

In the program: drop the file on the window, `machine.load <file>` or `machine.mount tape <file>`; the commands
`tape.play`, `tape.stop`, `tape.rewind`, `tape.end`, `tape.seek` and `tape.status` work the deck.

The deck is an `ITapeTransport` (`ZXSpectrumMachine.GetTapeTransport`), so the storage window shows the cassette row
that every machine with a deck has: rewind, play, stop, wind to the end, a bar, the time, the state and the name of the
program the tape is at. The time is the real playing time of the pulses; the bar moves the tape to the start of the
block that plays at that time. The named places are the headers and the group, text and browse marks of the file. The
deck has no record key: it says that `SAVE` is recorded by itself and into which file. The deck is an `ITapeDeck` too,
which counts in bytes of the tape file; `TapeDeck` says in its remarks what the numbers mean for each kind of file.

## Controller ports

Joystick: the `joystick` setting (`.ini` line `joystick=kempston`, or `--joystick=`) picks the interface plugged in, and its sockets are the controller ports, through the shared controller code:

| Setting | Interface | Controller ports | Read as |
|---|---|---|---|
| `kempston` (default) | Kempston | `kempston` | IN 31: right 1, left 2, down 4, up 8, fire 16 |
| `sinclair` | ZX Interface 2; on the +2 its own two sockets, and the default there | `sinclair1`, `sinclair2` | joystick 1 = keys 6 7 8 9 0 (left, right, down, up, fire); joystick 2 = keys 1 2 3 4 5 |
| `cursor` | cursor interface | `cursor` | keys 5 6 7 8 (left, down, up, right), 0 fire |

It can be changed while the machine runs. The manuals are in the machine's Manuals folder. See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the screen as text: each 8 by 8 cell is matched against the ROM font (the font pointer CHARS), so text in another font reads as `?`. Typed text: a key typed twice in a row waits the whole key-up gap, and `< > ^ - + =` are typed with SYMBOL SHIFT; typed text that follows Enter at once in 128 BASIC is lost, so a script waits for the line to show before it types the next one.

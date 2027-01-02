# RetroCore.Machines.ZXSpectrum

**First start:** [the machine's help](src/Help/Spectrum/about.md) has the ROM files, the keys, saved games and tapes. In the program:
`machine.help zxspectrum`.

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.ZXSpectrum/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sinclair ZX Spectrum on the RetroCoreLabs NuGet stack.

- **CPU**: Zilog Z80A (`RetroCore.CPU.Z80`).
- **Video / IO / IRQ**: the ULA from `RetroCore.Chips.Sinclair`
  (256×192 attribute-cell colour, 50 Hz IM 1 interrupt, port `$FE`).
- **Sound**: 1-bit Beeper (`Chips.Sinclair`) on every model; the 128 and the +2 add the
  AY-3-8912 from `Chips.GeneralInstruments`.
- **Input**: 8×5 matrix keyboard, on-screen virtual keyboard, Kempston +
  Sinclair joysticks; the +2 has the two Sinclair sockets built in.
- **Storage**: saved games `.sna`, `.z80`, `.szx` (16K, 48K, 128 and +2, loaded and written); tapes `.tap`, `.tzx`,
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
| `+2` | ZX Spectrum +2 (1986, made by Amstrad) | the board of the 128 with its own two ROMs and two joystick sockets; not yet run with its ROM files |
| `+2a`, `+3` | follow-ups | ctor throws `NotImplementedException` until ROMs/paging land |

What the 16K and the +2 are built from:

| Fact | Source |
|---|---|
| +2: Z80A at 3.54690 MHz, 128 KB RAM, 32 KB ROM, three sound voices, built-in cassette recorder, two joystick ports | "Spectrum +2 Service Manual" (Amstrad), page 2 |
| +2: memory pages and port `$7FFD` as on the 128; the ROM is one 32 KB chip used as two of 16 KB; sound chip clock 1.7734 MHz | "ZX Spectrum +2" manual (Amstrad, 1986), pages 166 and 167 |
| +2: 228 T-states a line, 311 lines, 70908 T-states a frame, the same as the 128 | comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "The ZX Spectrum 128K / +2" |
| +2: JOYSTICK 1 is in the half-row 6 to 0 (IN 61438), JOYSTICK 2 in the half-row 1 to 5 (IN 63486), with the bit of each switch | "ZX Spectrum +2" manual, pages 139 and 197 |
| +2: the menu has Tape Loader, 128 BASIC, Calculator and 48 BASIC; Enter on Tape Loader does `LOAD ""`; 48 BASIC shows "© 1982 Amstrad" | "ZX Spectrum +2" manual, pages 15, 128, 19 and 29 |
| 16K: memory at `$4000`-`$7FFF` only | the zx-state File Format 1.5, ZXSTRAMPAGE ("For 16k Spectrums, only page 5 (0x4000 - 0x7fff) is saved") |
| 16K: the timings of the 48K | comp.sys.sinclair FAQ, "16K / 48K ZX Spectrum Reference" |
| 16K: after the start P-RAMT is 32767 and RAMTOP is 32599 | measured with the 48K ROM in this machine |

Not known, and chosen: what a real 16K gives when an address above `$7FFF` is read. Here it is `$FF`, and a write there is
lost. How the two ROMs of the +2 differ from those of the 128 is in neither manual.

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
| `zxspectrum16k` | `ZXSpectrum16KMachine` | ZX Spectrum 16K |

- **CLI / SDL host:** `machine.start zxspectrum128` (or `zxspectrum`, `zxspectrumplus`, `zxspectrumplus2`, `zxspectrum16k`).
- **Avalonia UI:** pick the **ZX Spectrum 128** card in the machine gallery.

In code: `new ZXSpectrum128Machine()` or `new ZXSpectrumMachine("128k")`.

## Known limitations

- **The processor does not wait for the picture memory.** Border stripes,
  multicolour and screen switches are shown as the beam draws, but a change
  made by an instruction shows at its start, 16 to 24 pixels too far left for
  an `OUT` to the border, and programs that count on the waits in contended
  memory come out wrong. Reading the floating bus gives `$FF`.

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
| `editorplus2` | `plus2-0.rom` | +2 (ROM 0, editor/menu) | 16 KiB | not checked: the file was not at hand |
| `basicplus2` | `plus2-1.rom` | +2 (ROM 1, 48-BASIC) | 16 KiB | not checked: the file was not at hand |

The **+2 needs its own `plus2-0.rom` and `plus2-1.rom`**: the first and the second half of its 32 KB ROM chip. Without
them it falls back to the 48K image, as the 128 does. Only the size of the two files is checked.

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

## Saved games

| File | Read | Written | Described in |
|---|---|---|---|
| `.sna` | 48K (49,179 bytes), 128K (131,103 and 147,487 bytes) | both | comp.sys.sinclair FAQ, file formats reference, ".SNA" |
| `.z80` | versions 1, 2 and 3 | version 3 | comp.sys.sinclair FAQ, "Z80 file format" |
| `.szx` | ZX-State version 1: blocks Z80R, SPCR, RAMP, AY, the rest by their length | version 1.4 | ZX-State file format specification 1.5 |

`SnapshotFiles.Read` gives a `SpectrumSnapshot`; `ZXSpectrumMachine.RestoreState` puts it into the machine through the bus
and the ports ($7FFD, $FFFD, $BFFD, $FE), and `CaptureState` reads it back the same way. A file for hardware the machine
does not have (a 128 or +2 file on a 16K or 48K, a 48K file on the 16K, a +2A or +3, a clone, a disk interface, a
paged-in add-on ROM) is refused with a message that names it, before anything in the machine is changed. A file of a 128
loads on the +2 and the other way round; a file of a 16K loads on every model.

The model in the file: `.szx` has the machine numbers 0 (16K), 1 (48K), 2 (128) and 3 (+2). `.z80` is written with
hardware 0 (48K) or 4 (128), and with bit 7 of byte 37 for the 16K and the +2 ("any 48K machine becomes a 16K machine, any
128K machines becomes a +2"); hardware 12 (+2) is read too. A 16K `.z80` has the three memory pages of a 48K file, the two
above `$7FFF` full of `$FF`. `.sna` has no place for the model: one of a +2 is a 128K file, and a 16K is not written as
`.sna`. Two cases load with a warning instead: the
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

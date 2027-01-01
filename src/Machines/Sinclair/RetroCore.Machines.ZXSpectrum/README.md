# RetroCore.Machines.ZXSpectrum

**First start:** [the machine's help](src/Help/Spectrum/about.md) has the ROM files, the keys, tapes. In the program:
`machine.help zxspectrum`.

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.ZXSpectrum/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sinclair ZX Spectrum on the RetroCoreLabs NuGet stack.

- **CPU**: Zilog Z80A (`RetroCore.CPU.Z80`).
- **Video / IO / IRQ**: the ULA from `RetroCore.Chips.Sinclair`
  (256×192 attribute-cell colour, 50 Hz IM 1 interrupt, port `$FE`).
- **Sound**: 1-bit Beeper (`Chips.Sinclair`) on every model; the 128K adds the
  AY-3-8912 from `Chips.GeneralInstruments`.
- **Input**: 8×5 matrix keyboard, on-screen virtual keyboard, Kempston +
  Sinclair joysticks.
- **Storage**: `.sna` / `.z80` (48K) snapshots; `.tap` cassette (pulse-level,
  feeds the ULA EAR pin — `MountTape`). See *Cassette* below.

## Variants

One `[Machine(Id="zxspectrum")]` class, enum-variant. Adding a model is one
enum value + one config-table row + ROM bytes.

| configId | Model | Status |
|---|---|---|
| `48k` (default) | ZX Spectrum 48K (1982) | Boots — banner regression gate |
| `+` / `plus` | ZX Spectrum+ (1984) | 48K hardware + plastic keyboard + reset button |
| `128k` / `128` | ZX Spectrum 128 "Toastrack" (1985/86) | 128 KB paging + AY-3-8912 |
| `16k`, `+2`, `+2a`, `+3` | follow-ups | ctor throws `NotImplementedException` until ROMs/paging land |

## Running

Each bootable variant is exposed to the host as its own catalogue entry (a thin
`[Machine]` subclass — the CoCo / Apple II family pattern), so it appears both in
the CLI and in the Avalonia machine gallery:

| Catalogue id | Type | Model |
|---|---|---|
| `zxspectrum` | `ZXSpectrumMachine` | 48K (default) |
| `zxspectrumplus` | `ZXSpectrumPlusMachine` | ZX Spectrum+ (48K-class) |
| `zxspectrum128` | `ZXSpectrum128Machine` | ZX Spectrum 128 |

- **CLI / SDL host:** `machine.start zxspectrum128` (or `zxspectrum`, `zxspectrumplus`).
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
| `system48` | `48.rom` | 48K, Spectrum+ | 16 KiB | `4c42a2f075212361c3117015b107ff68` |
| `editor128` | `128-0.rom` | 128 (ROM 0, editor/menu) | 16 KiB | `b4d2692115a9f2924df92a3cbfb358fb` |
| `basic128` | `128-1.rom` | 128 (ROM 1, 48-BASIC) | 16 KiB | `6e09e5d3c4aef166601669feaaadc01c` |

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

## Cassette (.tap)

`MountTape(path)` / `InsertTape(bytes)` insert a `.tap` image; the tape is
played at the pulse level (`Tape/TapePlayer.cs` — pilot / sync / data bits) into
the ULA EAR pin, so the real ROM loader decodes it. Then `LOAD ""` (or the 128
menu's Tape Loader) loads it. Standard header+data blocks load to completion
(regression test `RomTapeLoad_LoadsBasicProgram`).

> Note: each block must emit a trailing edge after its last data bit — the ROM's
> final `LD-EDGE-2` reads the parity byte using the *next* bit's leading edge as
> its terminator, and the block's last bit has none, so the player produces it
> explicitly (`TapePlayer.Phase.BlockGap`). Omitting it makes every byte decode
> yet the block fail its checksum.
>
> `.tzx` (turbo / custom loaders) is not yet supported.

## Controller ports

Joystick: the `joystick` setting (`.ini` line `joystick=kempston`, or `--joystick=`) picks the interface plugged in, and its sockets are the controller ports, through the shared controller code:

| Setting | Interface | Controller ports | Read as |
|---|---|---|---|
| `kempston` (default) | Kempston | `kempston` | IN 31: right 1, left 2, down 4, up 8, fire 16 |
| `sinclair` | ZX Interface 2 (also the +2/+3 sockets) | `sinclair1`, `sinclair2` | joystick 1 = keys 6 7 8 9 0 (left, right, down, up, fire); joystick 2 = keys 1 2 3 4 5 |
| `cursor` | cursor interface | `cursor` | keys 5 6 7 8 (left, down, up, right), 0 fire |

It can be changed while the machine runs. The manuals are in the machine's Manuals folder. See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the screen as text: each 8 by 8 cell is matched against the ROM font (the font pointer CHARS), so text in another font reads as `?`. Typed text: a key typed twice in a row waits the whole key-up gap, and `< > ^ - + =` are typed with SYMBOL SHIFT; typed text that follows Enter at once in 128 BASIC is lost, so a script waits for the line to show before it types the next one.

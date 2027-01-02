# RetroCore.Machines.Dragon

**First start:** [the machine's help](src/Help/Dragon/about.md) has the ROM files, tapes, floppies. In the program:
`machine.help dragon32`.

Dragon 32 / Dragon 64 machine — MC6809E @ 0.89 MHz, MC6883 SAM, dual MC6821 PIAs, MC6847 VDG, 32 KB (Dragon 32) or 64 KB (Dragon 64) RAM, 16 KB BASIC ROM (a file in the ROMs folder), 8x7 keyboard matrix, 6-bit DAC + 1-bit sound, cassette tape, cartridge slot, DragonDOS floppy (via Chips.WesternDigital). Built on the canonical SystemBus + MachineBuilder — no SystemBusAdapter.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.Dragon.html) for the full surface area exposed by this NuGet package.

## ROMs

No ROM bytes are in the code. Each ROM is a file the user puts in the machine's ROMs folder:
`<data folder>/Machines/Dragon32/ROMs` for the Dragon 32 and `<data folder>/Machines/Dragon64/ROMs`
for the Dragon 64. A ROM can also be picked in the ROM Manager or with `--rom:<slot>=PATH`.

| Machine | Slot | File name (first one found is used) | Size | Needed |
|---|---|---|---|---|
| Dragon 32 | `system` | `dragon32.rom`, `d32.rom`, `dragon.rom`, `dragon32.bin` | 16,384 | yes: the BASIC ROM at $8000-$BFFF |
| Dragon 64 | `ic17` | `dragon64ic17.rom`, `d64ic17.rom`, `dragon64_ic17.rom` | 16,384 | yes: the 32K-mode BASIC ROM (IC17) at $8000-$BFFF |
| Dragon 64 | `ic18` | `dragon64ic18.rom`, `d64ic18.rom`, `dragon64_ic18.rom` | 16,384 | yes: the 64K-mode BASIC ROM (IC18); `EXEC 48000` copies it to RAM at $C000-$FEFF and runs it there |
| both | `dragondos` | `dragondos-1.0.rom`, `ddos10.rom` | 8,192 | only to use the floppy drives: the DragonDOS cartridge ROM |

The size is checked; no checksum is checked, so another BASIC ROM version of the same size (for
example the Dragon 32 Enhanced ROM v2.2) loads when it is given one of the slot's file names.

With a needed ROM missing the machine is built with that ROM region empty, reports the slot as
missing, and the program shows which file to put in which folder instead of starting the machine.

The DragonDOS file is one file for both models: each model looks in its own ROMs folder first and
then in the other model's. Without it the machines start as usual, but the DragonDOS cartridge
cannot be put in and a floppy image does not mount; the log names the missing file.

MD5 of the original ROMs: Dragon 32 BASIC `3420b96031078a4ef408cad7bf21a33f`; Dragon 64 IC17
`5f0bee59710e55f5880e74890912ed78` (CRC-32 `60A4634C`); Dragon 64 IC18
`fd91edce7be5e7c2d88e46b76956a8aa` (CRC-32 `17893A42`); DragonDOS 1.0
`1c965da49b6c5459b8353630aa1482e7`. The `ic17` slot must hold the real IC17 ROM: a copy of IC18
under that name does not start.

The MOOH cartridge ROM (`--cart-rom=FILE`, 8 to 64 KB) is supplied by the user and not shipped; the
source of the file used in testing (`sdbdos-eprom8-all-v1.rom`) is not recorded.

## Spinx NX32 expansion card (dragon-nx32)

The **Spinx NX32** (a.k.a. *dragon-nx32*) is a cartridge-slot expansion for the
Dragon 32/64 that adds **512 KB of banked RAM** plus an **SD-card interface over
SPI** (a 65SPI-style controller). It lets the classic 8-bit machine run larger
programs and modern ports by working around its original memory and
cassette-loading limits, and it is the officially supported platform for the
8-bit Unix-like OS **FUZIX**.

### Hardware overview

- **512 KB RAM**, organised as 16 × 32 KB banks paged into the CPU window
  `$8000-$FEFF`.
  - `$FFBF` / `$FFBE` — map-enable + bank select. Bit 0 of the *address* is the
    map enable (`$FFBF` = on, `$FFBE` = off); the low nibble of the *data* byte
    selects the bank (0-15).
  - `$FFDE` / `$FFDF` — the SAM TY (map-type) strobe. The card snoops it; while
    TY = 1 (all-RAM map) the expansion window is suppressed, so the card only
    pages while TY = 0.
- **SD / SPI mass storage** via a 65SPI controller at `$FF6C-$FF6F` (data,
  control/status, clock-divider, slave-select). The SD card is accessed in SPI
  mode with 512-byte LBA sectors.
- **Optional DriveWire / "becker" port** (DriveWire over TCP) as an alternative
  mass-storage transport.

The same expansion concept also appears on the Tandy CoCo 1/2 and in the related
**MOOH** cartridge (which shares the `$FF6C` 65SPI address but uses a different
RAM-banking scheme).

### Emulating the Spinx NX32 (XRoar reference)

You do not need real hardware to test the card — the XRoar emulator models the
`nx32` cartridge profile. A typical invocation (substitute your own ROM and
image paths):

```
xroar -default-machine dragon32 -romlist d32=d32-dwload-becker.rom -cart nx32 -cart-becker
```

For SD-card boot, XRoar attaches the disk image to the cartridge's SD interface
(e.g. `-cart nx32 -load-hd0 disk.img`).

### FUZIX

The Spinx NX32 is an officially supported FUZIX target (`dragon-nx32`).
Ready-made SD-card images are published in the FUZIX *Toolshed* directory. FUZIX
addresses its disks as **boot device `2048 + drive number`** — e.g. drive 1 is
device **2049** (swapping to disk over DriveWire uses the same numbering).

### Current RetroCore status

- ✅ **512 KB RAM banking** is implemented (`Cartridge/Nx32Expansion.cs`, wired
  into `Dragon64Machine` as a pre-overlay `IMemoryIntercept`). It is inert until
  software writes `$FFBF`, so plain 64 KB workloads (e.g. NitrOS-9 Level 1) are
  unaffected.
- ✅ **65SPI and SD card** are modelled as their own packages
  (`RetroCore.Chips.Rictor` for the 65SPI, `RetroCore.Devices.SD`
  for an SD card in SPI mode, `RetroCore.Buses.SPI` between them) and are used by
  the MOOH cartridge below. The NX32 card above does not use them yet.
- ✅ The **becker / DriveWire** port is modelled on the Dragon 32 and the Dragon 64 (see "Becker port" below).

## Quick load of tapes

The setting **quick-load** (tab "Media", off by default) makes a `.cas` tape load far faster. The ROM's waiting for the
tape motor, its search for the leader and its reading of bits and bytes are done in one step each; the tape is moved on
by the time the ROM would have used, and the program still gets every byte from the tape signal. A program with its own
tape routines loads at real speed. The routines are found from the ROM itself and compared with the
Dragon ROM listing, in both ROMs of the Dragon 64; a ROM with other bytes there loads at real speed and the log says so.

| CLOADM of 16 KB | time of the machine |
|---|---|
| quick load off | 86.3 s |
| only the bit read in one step | 5.0 s |
| all four routines | 0.9 s |

While the debugger has a breakpoint or a trace, the ROM runs these routines itself, so a breakpoint inside them stops
the machine (`tests/DragonQuickLoadStepTests.cs`).

```
machine.start dragon32 --args "--quick-load=true"
```

## Colours

The colours are worked out from the voltages in Motorola's data sheet of the video chip (see the README of
`RetroCore.Chips.Motorola`). The setting **Colour** is the colour knob of the television: "As the chip gives
it", "Soft" (the colour turned down to half) or "Black and white". It can be changed while the machine runs.

```
machine.start dragon64 --args "--colour=soft"
```

## MOOH cartridge (Dragon 64)

The MOOH is a cartridge with 512 KB of RAM behind a DAT (task registers at
`$FFA0-$FFAF`, control at `$FF90`/`$FF91`), a 64 KB banked EPROM socket (bank
register `$FF64`), a 65SPI at `$FF6C` and a micro-SD slot on SPI select line 0.
RetroCore fits it on the Dragon 64 from the command line; without the option the
machine is exactly as before:

```
machine.start dragon64 --args "--cart=mooh --cart-rom=<boot ROM> --sd=<SD card image> --sd-readonly=true"
```

| Option | Meaning |
|---|---|
| `--cart=mooh` / `--cart=none` | Fit the MOOH (needs `--cart-rom`) or empty the slot. |
| `--cart-rom=FILE` | EPROM image for the ROM socket (8, 16, 32 or 64 KB), e.g. the SDBOOT ROM. Not shipped with RetroCore. |
| `--sd=FILE` | SD card image (raw 512-byte blocks) for the micro-SD slot. |
| `--sd-readonly=true` | The card answers writes with a write error and the file is never changed. |

While the MOOH is in the slot its DAT sits in front of the bus instead of the
NX32 window; when it leaves (`--cart=none`, another cartridge, or a disk mount
that brings in DragonDOS) the NX32 window is back.

`Dragon64MoohSdBootTests` boots the MOOH dual-boot SD card (FUZIX + NitrOS-9) with
the SDBOOT ROM V1 to the NitrOS-9 Level 2 shell and runs `dir`. Set
`DRAGON_MOOH_FILES` to a folder holding `sdcard.img` and
`sdbdos-eprom8-all-v1.rom`; without them the test is skipped.

## Becker port (Dragon 32 and Dragon 64)

The Becker port carries DriveWire over TCP to a DriveWire server (RetroServer,
DriveWire 4, ...). It was never part of a real Dragon. On the Dragon it answers at
`$FF49` (status, bit 1 = a byte from the server is waiting) and `$FF4A` (data),
beside the registers of the DragonDOS cartridge. It is off until the option is given:

```
machine.start dragon64 --args "--becker"                 (127.0.0.1:65504)
machine.start dragon64 --args "--becker=HOST:PORT"
machine.start dragon32 --args "--becker=HOST:PORT"
```

The device is shared with the CoCo 1, 2 and 3 (`Machines.Base/src/Expansion/BeckerPort.cs`).
`DragonBeckerPortTests` runs 6809 code on each machine that sends a byte through
`$FF4A` and waits on `$FF49` for the answer. No Dragon NitrOS-9 Becker disk was found to boot
yet; the CoCo 3 boot test (`Coco3BeckerBootTests`) and the CoCo 2 Disk BASIC test
(`Coco2BeckerDiskBasicTests`, HDB-DOS in the cartridge slot) are the full proofs.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Dragon
```

## Usage

```csharp
using RetroCore.Machines.Dragon;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->


## Controller ports

Joysticks: controller ports `left` and `right` through the shared controller code, left first: the Dragon 32 BASIC manual (page 86) makes JOYSTK(0) and (1) the left joystick, and its left button clears bit 1 of 65280, the right bit 0 (page 87). The stick is a voltage compared with the DAC (`DragonJoystick`, `AnalogJoystick`). See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the 32 x 16 text screen (the MC6847's display RAM read as its internal character set; nothing in a graphics mode).

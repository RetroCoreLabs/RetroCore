# RetroCore.Machines.Coco

**First start:** [the machine's help](src/Help/Coco/about.md) has the ROM files, tapes, floppies, NitrOS-9. In the program:
`machine.help coco3`.

Tandy / Radio Shack **Color Computer** family (CoCo 1 / 2 / 3) for the RetroCore
emulation framework.

| Model | CPU | Video | RAM | Notes |
|-------|-----|-------|-----|-------|
| CoCo 1 | MC6809E | MC6847 VDG | 16 KB | Original 1980 machine |
| CoCo 2 | MC6809E | MC6847T1 VDG, or MC6847 | 64 KB | 1983; the MC6847T1 with small letters is in the last models |
| CoCo 3 | MC6809E (HD6309 optional) | **GIME / TCC1014** | 128–512 KB | Banking MMU + enhanced video + interrupt/timer |

Built on the canonical `SystemBus` + `MachineBuilder`. CoCo 1/2 reuse the same
chip set as the Dragon (`MC6883 SAM`, `MC6821 PIA` ×2, `MC6847 VDG`). The CoCo 3
adds the **GIME**, which owns the physical RAM and presents it to the bus as a
banked memory device (8 × 8 KB pages into 512 KB/2 MB) — no MC6809 hot-path
changes, fault-free bank switching.

### Quick load of tapes

The setting **quick-load** (tab "Media", off by default) makes a `.cas` tape load far faster. The ROM's waiting for the
tape motor, its search for the leader and its reading of bits and bytes are done in one step each; the tape is moved on
by the time the ROM would have used, and the program still gets every byte from the tape signal. A program with its own
tape routines loads at real speed. The routines are compared with the listing of Color BASIC 1.2
("Color BASIC Unravelled II", pages B11 to B13); Color BASIC 1.2 and 1.3 and the ROM of the CoCo 3 have the same bytes
there. A ROM with other bytes loads at real speed and the log says so.

| CLOADM of 16 KB | time of the machine |
|---|---|
| quick load off | 86.3 s |
| only the bit read in one step | 5.0 s |
| all four routines | 0.8 s |

While the debugger has a breakpoint or a trace, the ROM runs these routines itself, so a breakpoint inside them stops
the machine (`tests/CocoQuickLoadTests.cs`). The code is shared with the Dragon (`Machines.Base/src/Cassette`).

```
machine.start coco2 --args "--quick-load=true"
```

### Colours of the CoCo 1 and 2

The colours are worked out from the voltages in Motorola's data sheet of the video chip (see the README of
`RetroCore.Chips.Motorola`). The setting **Colour** is the colour knob of the television: "As the chip gives
it", "Soft" (the colour turned down to half) or "Black and white". It can be changed while the machine runs.

```
machine.start coco2 --args "--colour=soft"
```

### Small letters on the CoCo 2

The CoCo 2 was made with two video chips. The MC6847T1, which has small letters, is in the last models only:
26-3127B, 26-3134B and 26-3136B (Radio Shack Technical Bulletin CC:28, 1984). The others have the MC6847 of the
CoCo 1. This machine has the MC6847T1; `--vdg=mc6847` puts the other one in:

```
machine.start coco2 --args "--vdg=mc6847"
```

A program switches the MC6847T1 with port B of the second PIA, at `$FF22`:

| Bit | Value | What it does on a text screen |
|---|---|---|
| 4 | 16 | small letters, instead of the inverse capital letters that BASIC uses for them |
| 5 | 32 | the whole screen inverse |
| 6 | 64 | a green or orange border instead of a black one (the window does not show the border) |

BASIC puts the bits back when it prints, unless it is told not to:

```
POKE 359,57: POKE 65314,PEEK(65314) OR 16
```

### Goal

Boot Color BASIC (CoCo 1/2) and Super Extended Color BASIC + **NitrOS-9 Level 2
into GIME graphics** (CoCo 3), with WD1773 floppy and DriveWire / ATA hard-disk
support, at high performance.

### ROMs

The Microsoft/Tandy BASIC ROMs are copyrighted and are **not** shipped with this
package. Supply your own dumps — drop them into the machine-home ROMs folder:

```
<RetroCore root>/Machines/Coco/ROMs/
```

(`<RetroCore root>` is the data root named by `%USERPROFILE%\RetroCore\data-root.json`;
on the first start that is the existing `Documents/RetroCore`.)

Required / accepted files (resolved by the generic `RomManager`):

| File | Size | Slot | Used by |
|------|------|------|---------|
| `bas13.rom` (or `bas12`, `bas11`, `bas10`, `bas14`) | 8 KB | `basic` (required) | CoCo 1 / 2 Color BASIC |
| `extbas11.rom` (or `extbas10`) | 8 KB | `extbasic` (optional) | Extended Color BASIC |
| `coco3.rom` | 32 KB | `system` (CoCo 3) | Super Extended Color BASIC + GIME |
| `disk11.rom` (or `disk10`, `fd502`) | 8 KB | `disk` ($C000 cartridge) | Disk Extended Color BASIC (boots NitrOS-9 floppies). On the CoCo 1 / 2 it goes in with the first disk, so without a disk they start as before |
| any cartridge ROM, e.g. `hdbdw3bck.rom` | 8 or 16 KB | `cart` (CoCo 1 / 2, `$C000-$FEFF`) | Only when given: `--rom:cart=FILE`. Empty otherwise, so a `disk11.rom` in the folder does not change how the CoCo 1/2 boots. An 8 KB ROM repeats at `$E000`. Extended Color BASIC starts it when it finds `DK` at `$C000` |

Known-good download sources (Color Computer Archive):

- BASIC / OS ROMs (bas*, extbas*, coco3): <https://colorcomputerarchive.com/repo/ROMs/XRoar/CoCo/BASIC_OS/>
- Disk controller ROMs (disk11, disk10, fd502): <https://colorcomputerarchive.com/repo/ROMs/XRoar/CoCo/DOS/>
- Complete ROM sets: <https://colorcomputerarchive.com/repo/ROMs/MAME-MESS/>

#### Checksums and sources of each ROM

The machine checks only the size, not a checksum. The files below are the ones in the `Coco/ROMs`
folder under the RetroCore machines folder, measured 2026-11-16; the user supplies every one and
none is in the repository. (`bas14` in the table above is not one of the names the code accepts.)

| File | Slot | Size | MD5 | SHA-1 | Where it came from | Licence |
|---|---|---|---|---|---|---|
| `bas12.rom` (Color BASIC 1.2) | `basic` | 8,192 | `c933316c7d939532a13648850c1c2aa6` | `0f14dc46c647510eb0b7bd3f53e33da07907d04f` | the Color Computer Archive, links above (the folder it was taken from is not recorded) | not known (Microsoft / Tandy copyright) |
| `bas13.rom` (Color BASIC 1.3) | `basic` | 8,192 | `c2fc43556eb6b7b25bdf5955bd9df825` | `28b92bebe35fa4f026a084416d6ea3b1552b63d3` | the same archive | not known |
| `extbas11.rom` (Extended Color BASIC 1.1) | `extbasic` | 8,192 | `21070aa0496142b886c562bf76d7c113` | `ad927fb4f30746d820cb8b860ebb585e7f095dea` | the same archive | not known |
| `coco3.rom` (Super Extended Color BASIC) | `system` | 32,768 | `7233c6c429f3ce1c7392f28a933e0b6f` | `e0d82953fb6fd03768604933df1ce8bc51fc427d` | the same archive | not known |
| `disk11.rom` (Disk Extended Color BASIC 1.1; `fd502.rom` is the same bytes) | `disk` | 8,192 | `8cab28f4b7311b8df63c07bb3b59bfd5` | `10bdc5aa2d7d7f205f67b47b19003a4bd89defd1` | the same archive | not known |
| `disk10.rom` (Disk Extended Color BASIC 1.0) | `disk` | 8,192 | `a64b3ef9efcc066b18d35b134068d1cc` | `04115be3f97952b9d9310b52f806d04f80b40d03` | the same archive | not known |
| `hdblba.rom` (HDB-DOS for the Glenside IDE disk) | `disk` | 8,192 | `3274c1e66c8bb45bd271bba269a9418c` | `ddc7c1fff07c6cbe95e747ebb7839db5c4e6105f` | <https://github.com/n6il/eou_ide>, named in `RetroCore.UI.Sdl3/start-coco3.bat`; the file in that repository has the same git blob hash | not known (none stated there) |
| `hdbdw3bc3.rom` (HDB-DOS for DriveWire on the Becker port, CoCo 3) | `disk`, given with `--rom:disk=` | 8,192 | `14a30960825fc8d7660e2895904cf345` | `19856bafdb5105ccfdb62a40a3cd0d991296b025` | built from the Toolshed sources, <https://github.com/nitros9project/toolshed> (`hdbdos/Makefile`, flags `-DDW -DLevel=2 -DBECKER`), as `tests/Coco3BeckerBootTests.cs` records; the Toolshed releases carry no ROM images | not known (no licence file in Toolshed) |
| `hdbdw3bck.rom` (the same, CoCo 1 / 2) | `cart`, given with `--rom:cart=` | 8,192 | `ab60228a785940decd04cb77135448d3` | `50a225e25b0baa8861d42244a50c4aa2ba17992e` | built from the Toolshed sources (flags `-DDW -DLevel=1 -DBECKER`), as `tests/Coco2BeckerDiskBasicTests.cs` records | not known |

Built in (in the repository): the CoCo 3 GIME's character font, `src/Gime/GimeFont.cs` (128 glyphs
of 8 rows). Its comment says it was copied from the `hires_font` table of the MAME source file
`gime.cpp`. Licence: not stated in this repository.

### Disks / NitrOS-9

NitrOS-9 (the modern OS-9 distribution for the CoCo) boot disks are free to
download. Put `.dsk` images in the machine-home disks folder:

```
<RetroCore root>/Machines/Coco/Media/Disks/
```

- NitrOS-9 releases: <https://sourceforge.net/projects/nitros9/files/releases/>
- CoCo 3 Level-2 (6809) boot disks (v3.3.0): `nos96809l2v030300coco3.zip`
  (the `_40d_1.dsk` is a standard floppy boot disk; `_becker.dsk` / `_dw.dsk`
  boot over DriveWire). The 6309 build is `nos96309l2v030300coco3.zip`.
- Direct download mirror (the `…/download` URL returns an HTML interstitial):
  `https://master.dl.sourceforge.net/project/nitros9/releases/v3.3.0/<file>?viasf=1`

Booting a NitrOS-9 *floppy* also needs the Disk Extended Color BASIC controller
ROM (`disk11.rom`, $C000 autostart cartridge) from the DOS ROM source above.

### Storage support

What the CoCo machines support **today** versus what is planned. This is the
single source of truth for the storage surface — it is called out explicitly
because the **DriveWire / becker transport** and a **CF / IDE / SD mass-storage**
path overlap directly with the Dragon machine (the two share the MC6809 +
Western-Digital floppy core and the same DriveWire and 65SPI/SD card designs).
**Build these as shared, machine-agnostic components, not per-machine copies.**

| Transport | Bus address | Backing | Status |
|-----------|-------------|---------|--------|
| **WD179x floppy** (Disk Extended Color BASIC) | `$FF40` DSKREG + `$FF48-$FF4B` | `StorageManager` block device per drive (`coco-floppy0..3`), `.dsk` / `.jvc` / `.vdk` | ✅ Implemented — `Floppy/CocoDiskController.cs` (WD179x modelled as FD1793). DSKREG decode, drive mux, /INTRQ→NMI and the HALT-mode read handshake (`update_lines`: `HALT = !DRQ && DSKREG b7`, `NMI = INTRQ && DSKREG b5`) are wired, DSKREG bit 6 drives the side line, and the controller is clocked by the device scheduler (Accurate timing). On the CoCo 1, 2 and 3 (`CocoMachineBase.WireDiskInterface`), storage slot `disk`, drives 0-3; what the guest writes goes into the file. On the CoCo 1 / 2 the interface goes into the cartridge port with the first disk; when the machine was already running it has to be switched off and on, because BASIC looks for the disk ROM only then. The NitrOS-9 6809 Level 2 boot floppies boot to a working shell (`tests/Coco3NitrOs9BootTests.cs`). |
| **Cassette** | PIA1 `$FF20` (DAC out, bit 0 in), CA2 = motor | `.cas` file | ✅ CoCo 1, 2 and 3 — storage slot `tape`; the recorder (`Machines.Base/src/Cassette/CasTape.cs`) is shared with the Dragon. `CLOAD` reads the file, `CSAVE` writes it; a file name that does not exist is a new tape (`tests/CocoTapeAndDiskTests.cs`). |
| **DriveWire / "becker" port** | `$FF41` status (bit 1 = byte waiting) / `$FF42` data | TCP connection to a DriveWire server (RetroServer, DriveWire 4, ...) | ✅ CoCo 3 (boots NitrOS-9), CoCo 1 and CoCo 2 (Disk BASIC from the server) — `Machines.Base/src/Expansion/BeckerPort.cs`, shared with the Dragon 32 and 64 (`$FF49`/`$FF4A`). Off until `--becker[=HOST:PORT]` (default `127.0.0.1:65504`). With the HDB-DOS DriveWire Becker ROM (`hdbdw3bc3.rom`, built from the Toolshed sources) in the disk slot, `DOS` boots the NitrOS-9 `_becker` disk from the server to a working shell (`tests/Coco3BeckerBootTests.cs`). On the CoCo 1/2, `--becker --rom:cart=hdbdw3bck.rom` (HDB-DOS DriveWire Becker, CoCo 1/2 build: `FLAGS = -DDW -DLevel=1 -DBECKER`) signs on, `DIR` lists the server's disk and `RUN` loads a program from it (`tests/Coco2BeckerDiskBasicTests.cs`). The PIA bit-banger serial line the `_dw` disks use is not being built (owner's decision, 2026-10-31); use the `_becker` disks. |
| **CF / IDE hard disk** (Glenside cart, NitrOS-9 / HDB-DOS) | `$FF50-$FF58` (Glenside, 8↔16-bit latch) | raw `.img` / `.vhd` via `StorageManager` | ✅ Implemented — reusable **`Buses.ATA`** (channel + task file + `AtaDevice`) + **`Devices.ATA`** (`AtaHardDisk` / `AtaCompactFlash`), mapped by `Cartridge/CocoIdeCartridge.cs`. Mount via `Coco3Machine.MountIdeDisk`. Base address is configurable so a SuperIDE profile can be added. The NitrOS-9 "Ease of Use" IDE image boots through HDB-DOS to a working shell (`tests/Coco3NitrOs9BootTests.cs`). Dragon reuses `Buses.ATA`. |
| **SD / SPI (65SPI) mass storage** | `$FF6C-$FF6F` (65SPI) | SD image, 512-byte LBA | ⏳ Not modelled. The Dragon NX32 / MOOH cartridges use the **same** 65SPI `$FF6C` controller; the agreed plan (Dragon `README.md` → "shared Spinx 65SPI + SD-card model across Dragon and the CoCo 1/2/3 machines") is to build **one** SD/65SPI model and reuse it here. |



Notes for the overlapping (Dragon) work:

- The Dragon already implements **512 KB NX32 RAM banking** (`Machines.Dragon/src/Cartridge/Nx32Expansion.cs`) and snoops the **SAM TY** strobe (`$FFDE`/`$FFDF`) exactly as the CoCo 3 GIME now does — the TY-bit handling is the same concept on both machines.
- DriveWire, the 65SPI/SD card, and the ATA/IDE task-file core are the three pieces that should live in shared chip/device packages so neither team duplicates them.

### Hardware references (GIME / CoCo 3)

Hardware references for the GIME (TCC1014) and the CoCo memory map —
cite these before guessing register behaviour:

- Sock's GIME register reference: <https://www.cococommunity.net/socks-gime-register-reference/>
- tlindner CoCo / GIME memory-map reference: <https://tlindner.macmess.org/?page_id=767>
  (one-page PDF: <https://www.macmess.org/downloads/CoCo%20Hardware%20Reference.pdf>) —
  has the full `$FF90` INIT0 / `$FFDE-$FFDF` map-type (TY) / MMU bank / interrupt-vector tables.
- CoCo3FPGA (Verilog, Gary Becker): <https://github.com/richard42/CoCo3FPGA>
  (`FFF0.v` = `$FFxx` register decode, `coco3vid.v` = video) — register-level ground truth.

### Status

In development.

## Controller ports

Joysticks: every model has controller ports `right` and `left` (right first, SEL 2 low) through the shared controller code; the CoCo 1 and 2 have one button per joystick (FF00 bits 0 and 1), the CoCo 3 two (bits 0-3, Color Computer 3 Service Manual section 1.4). The stick is a voltage compared with the DAC, as on the real machine (`CocoJoystick`, `AnalogJoystick`). See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the 32 x 16 text screen on the CoCo 1 and 2 (the MC6847's display RAM read as its internal character set). The CoCo 3 cannot read its GIME screen back yet.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\Coco\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).

## License

MIT License, as the [whole repository](https://github.com/RetroCoreLabs/RetroCore/blob/main/LICENSE).

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

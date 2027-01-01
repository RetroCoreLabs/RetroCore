# RetroCore.Machines.C128

The Commodore 128 — 8502 (+ Z80 for CP/M) with the MOS 8722 MMU banking, the
40-column VIC-IIe and the 80-column VDC, twin SIDs path, dual CIAs and the IEC
serial bus.

**First start, drives, GEOS 128 and CP/M:** [the machine's help](src/Help/C128/about.md), in the program with
`machine.help c128`.

## GEOS 128

GEOS 128 2.0 runs on the 40- and the 80-column screen, with mouse, two drives, a RAM disk and a printer that makes PDF
files. The guide, from the first start to a printed page: **[GEOS.md](GEOS.md)**. The technical notes:
[GEOS128.md](GEOS128.md).

## ROMs

The C128 ROMs (BASIC lo/hi, KERNAL, the C64-mode KERNAL, CHARGEN) are Commodore
copyright and are **not** embedded — supply them via the ROM-slot mechanism.

Download the C128 ROMs from the Zimmers CBM firmware archive:
<https://www.zimmers.net/anonftp/pub/cbm/firmware/computers/c128/>

The C64 ROMs (used by the C128's C64 mode) are at:
<https://www.zimmers.net/anonftp/pub/cbm/firmware/computers/c64/index.html>

### Where the ROMs are found (in this repo + at runtime)

**Runtime (the machine loads from here):** the parameterless `C128Machine` ctor resolves each
`[MachineRom]` slot via `RomManager` from the machine ROM folder
`<MyDocuments>\RetroCore\Machines\C128\ROMs\`. Slots → expected file names:

 - `basic-lo`  → `basic-4000-lo-part.bin` (16 KiB, $4000-$7FFF)
 - `basic-hi`  → `basic-8000-hi-part.bin` (16 KiB, $8000-$BFFF)
 - `kernal`    → `kernal.bin` (16 KiB editor+KERNAL, $C000-$FFFF)
 - `chargen`   → `characters.bin` (8 KiB)
 - `c64rom`    → `c128_c64part.kernal.bin` (16 KiB, optional — C64 mode)
 - `z80bios`   → `z80bios.bin` (optional — CP/M)

**In-repo reference dumps** (used by the unit tests, and the source to copy into the runtime
folder above) live under the legacy ROM tree:

 - C128 set: `Emulated.Machines/ROMS/C128Roms/` (the files named above; regional originals under
   `Emulated.Machines/ROMS/C128Roms/originals/`).
 - **1571 drive ROM** (used by the LLE 1571 over the IEC bus, and required to boot CP/M):
   `Emulated.Machines/ROMS/Drives/1571/1571-rom.310654-05.bin` (32 KiB; `-03` variant alongside it).

**ROM identity (verified SHA-1, vs the MAME `c128`/`c1571` romset names):**

 - `basic-4000-lo-part.bin` = MAME `318018-04.u33` — `d53a7884404f7d18ebd60dd3080c8f8d71067441` ✔ standard.
 - `basic-8000-hi-part.bin` = MAME `318019-04.u34` — `c4fb4a714e48a7bf6c28659de0302183a0e0d6c0` ✔ standard.
 - `1571-rom.310654-05.bin` = MAME `310654-05.u2`  — `f1be619c106641a685f6609e4d43d6fc9eac1e70` ✔ standard.
 - `1571-rom.310654-03.bin` = MAME `310654-03.u2`  — `e649ef4419d65829d2afd65e07d31f3ce147d6eb` ✔ standard.
 - `kernal.bin` (`ff57f6e2…`) and `c128_c64part.kernal.bin` (`4708d667…`) are a
   **non-standard (Norwegian) variant** — they do NOT match any stock MAME `c128` BIOS dump.
   For tooling that needs the stock dumps (e.g. a stock MAME `c128` romset) substitute
   `318020-05.u35` + `251913-01.u32`.
 - `characters.bin` differs between the two places. The copy in this repository
   (`Emulated.Machines/ROMS/C128Roms/characters.bin`, `8875db19…`) is the Norwegian character ROM.
   The copy the machine loads today, in the runtime `ROMs` folder above, is the **standard**
   character ROM `390059-01` (`29ed066d…`); the Norwegian one is kept beside it there as
   `characters.norwegian.bin.bak`. So the machine runs the Norwegian KERNAL with the standard
   character ROM.

### The files in use today, with checksums

The user's files in the `C128/ROMs` folder under the RetroCore machines folder, measured
2026-11-16. Each is the same as a file in `Emulated.Machines/ROMS/C128Roms/originals/` (except the
character ROM, see below), and each original is listed on the zimmers.net C128 page above at its
size. The code checks names and sizes only. Licence of all of them: not known (Commodore's
copyright; the archive states none).

| Slot | File | Size | MD5 | SHA-1 | Original file name on zimmers.net |
|---|---|---|---|---|---|
| `basic-lo` | `basic-4000-lo-part.bin` | 16,384 | `b86ce827c9108fbc7b9e02c690e81a23` | `d53a7884404f7d18ebd60dd3080c8f8d71067441` | `basic-4000.318018-04.bin` |
| `basic-hi` | `basic-8000-hi-part.bin` | 16,384 | `87bb251707d0a2c915d6e0c69fdb0fed` | `c4fb4a714e48a7bf6c28659de0302183a0e0d6c0` | `basic-8000.318019-04.bin` |
| `kernal` | `kernal.bin` (Norwegian KERNAL + screen editor) | 16,384 | `84f4bfd02476fe364fd67741f5c87c7b` | `ff57f6e26cb8d9ab5f270a1772c7bdb6cbbfc716` | `kernal.norwegian.325177-02.bin` ("Norwegian C128 KERNAL ROM") |
| `chargen` | `characters.bin` (the standard character ROM) | 8,192 | `46b3cb2140f244c0ed1150c819e7bdc4` | `29ed066d513f2d5c09ff26d9166ba23c2afb2b3f` | `characters.390059-01.bin` (listed at 8,192); the same bytes as `Emulated.Machines/ROMS/C128Roms/K/characters.rom`, whose origin is not recorded |
| `c64rom` | `c128_c64part.kernal.bin` (Norwegian C64-mode ROM) | 16,384 | `37868cedfa759f586cc22edf31f2e121` | `4708d6678cfff5be9b6a217aa45102d4f4dc20c7` | `c128_c64part.norwegian.325179-01.bin` |
| `z80bios` | `z80bios.bin` | 4,096 | `894dad6f8fc898dd4c1174163ed1838a` | `38662a024f1de2f4417a5f9df4898a9985503e06` | `z80bios.bin` (listed at 4,096; its checksum was not compared online) |

This differs from the list above in one point: the `characters.bin` in use today is the standard
chip, not the Norwegian one. The Norwegian character ROM (SHA-1 `8875db19…`) is kept beside it as
`characters.norwegian.bin.bak`. So the machine runs the Norwegian KERNAL with the standard
character ROM. The KERNAL and the C64-mode ROM are the Norwegian set (`325177-02`, `325179-01`),
which is a published regional set, not a one-off.

### Choosing the character ROM

The machine configuration window (Machine > Configure…) has a **character-rom** dropdown. It lists
the character ROMs in the `ROMs` folder: first the usual `characters.bin` (named by what its
checksum says it is), then every other version found there. The choice is saved with the machine
and used from the next start; when it changes the ROM, the machine restarts, because the KERNAL
copies the font into the 80-column (VDC) chip at start.

A version is found in one of two ways:

 - **By checksum, whatever the file is called.** Any 8 KB file in the `ROMs` folder whose SHA-1 is
   in the table below is listed under that name. The Norwegian copy kept as
   `characters.norwegian.bin.bak` (see above) is found this way. A file with the same contents as
   `characters.bin` is not listed twice.
 - **By its name, for any other version.** Name the file `characters.NAME.bin` (letters, digits,
   `-` and `_` in NAME) and it is listed as NAME, marked as a version the machine does not know.

The same choice as a line of an .ini startup script:

    machine.start c128 --args "--character-rom=norwegian"

`default` means `characters.bin` (or whatever the ROM slot loaded). `machine.info c128` lists the
option and the names it takes. If the chosen file is not in the folder when the machine starts,
the machine keeps the ROM it has and the status bar says which file is missing and where it
looked; it does not quietly use another ROM.

Versions the machine knows (all 8,192 bytes; each is listed on the zimmers.net C128 page above
under the file name given; SHA-1 measured on those files 2026-11-17; licence not known, Commodore's
copyright):

| Name | Shown as | Original file name on zimmers.net | SHA-1 |
|---|---|---|---|
| `standard` | Standard (390059-01) | `characters.390059-01.bin` | `29ed066d513f2d5c09ff26d9166ba23c2afb2b3f` |
| `norwegian` | Norwegian (325078-02) | `characters.norwegian.325078-02.bin` | `8875db19c12da68cfb14709bd9ab524e140b3197` |
| `swedish` | Swedish (325181-01) | `characters.swedish.325181-01.bin` | `aca3f7321ee7e6152f1f0afad646ae41964de4fb` |
| `danish` | Danish (325175-01) | `characters.danish.325175-01.bin` | `4ccd4e16bf3c48a0716df6fc690e6ab531a257a5` |
| `danish-d` | Danish, C128D (325175-02) | `characters.danish-d.325175-02.bin` | `6aa4d21fa8a31731f22de736790dd7be57c617bf` |
| `german` | German (315079-01) | `characters.german.315079-01.bin` | `638f8aff51c2ac4f99a55b12c4f8c985ef4bebd3` |
| `french` | French (325167-01) | `characters.french.325167-01.bin` | `9119b27a1bf885fa4c76fff5d858c74c194dd2b8` |
| `ifb` | I/F/B (325167-02) | `characters.ifb.325167-02.bin` | `eb50b78b0faa7f4c8ab8a285700cbdf8667d8f40` |
| `spanish` | Spanish (325171-01) | `characters.spanish.325171-01.bin` | `528a1bb86bc162e4d2e0cc90e50fecea793f9d0f` |
| `swiss` | Swiss, C128D (325173-01D) | `characters.swiss.325173-01D.bin` | `c995aeb892becc312389f745d030397e1c26c532` |

The 16 KB Norwegian file on that page (`characters.norwegian.325178-01..bin`) is not in the table:
the slot takes 8 KB.

The 1571 drive ROM is described in the `RetroCore.Devices.IEC` README.

## CP/M

CP/M 3.0 starts from its system disk to `A>`, with the drive kind `lle1571` and `z80bios.bin`: see
[GEOS 128 and CP/M](src/Help/C128/install.md).

## 2 MHz and the picture

The 8502 clocks the other chips before each of its bus accesses, so a program that changes the
picture in the middle of a line finds the beam where a real one does. Bit 0 of `$D030` gives the
8502 two accesses in each clock of the chips:

- The video chip cannot take the bus then. It reads what the processor has there: in the first half
  of the clock the dots, in the second half the colour (the low four bits), with `$FF` as character.
- The processor is not stopped by the video chip, but it loses one access in each of the five
  refresh clocks of a line, and waits for the second half when it uses a chip at `$D000-$DFFF`.
- The new speed begins one clock after the one with the store.

Bit 1 of `$D030` (the test bit) moves the raster one line on in every clock.

These rules were read off the public C128 test programs: `2mhztest` (four photos of a real C128D, all four
come out the same), `2mhzVIC` (four pictures, no dot differs) and `d030tester` (clocks in a frame and
lines cut).

## Disk drives

A new C128 has one disk drive, on device 8. The device numbers 9, 10 and 11 hold nothing
until a drive is added, so a program that asks gets "device not present" there, as on a real
C128 with one drive. To add a drive, attach a device kind to the number and then put a disk
in it (unit 0 is device 8, unit 1 is device 9, and so on):

```
machine.iec.list
machine.iec.attach 9 lle1571
machine.mount drive "disk.d71" --unit 1
machine.iec.detach 9
```

`machine.iec.list` shows the kinds and the numbers each may take. In code the same is
`IIecBusMachine.AttachIecDevice(9, IecDeviceFactory.KindLle1571)` followed by
`IStorageMountable.MountFile("drive", 1, path)`. A disk cannot be mounted on a number that
holds no drive. GEOS needs a real-ROM kind (`lle1541`, `lle1571`, `lle1581`): it loads its
own code into the drive, which the plain kinds (`1541`, `1571`, `1581`) cannot run.

A hard disk is the kind `cmdhd`, a CMD HD: how to make its disk and set it up for GEOS is in
[GEOS.md](GEOS.md#4-hard-disk).

## Controller ports

Joysticks: control ports `control1` and `control2`, the same shared code as the C64. See `src/docs/architecture/controller-input-design.md`.

Mouse: a Commodore 1351 is part of the machine. Option `mouse` = `none`, `port1` (the default: GEOS 128's mouse driver reads control port 1) or `port2`. While the mouse is plugged in, the POT registers `$D419`/`$D41A` of that port give the mouse's counters, not a paddle, and the host takes the pointer for the machine; with `none` the host leaves the pointer free. The C64 has the same option with `none` as its default.

## Expansion port and VDC options

- `expansion` = `none` (default), `reu1700`, `reu1764`, `reu1750`, `georam512`, `georam1024` or `georam2048`: a RAM Expansion Unit or a geoRAM in the expansion port (`RetroCore.Devices.CommodoreExpansion`, see its README for what is and is not modelled).
- `expansion-file` = a file that keeps the memory of the REU or geoRAM, so a RAM disk is there again at the next start; empty (default) = not kept. The memory is read from the file when the device goes into the port and written back when the device is taken out or the machine closes. A file that does not exist yet is made then. A file that is not exactly as long as the device's memory is refused with a message; it is never cut or filled up. Example: `machine.start c128 --args "--expansion=reu1750 --expansion-file=ramdisk.reu"`. A relative path is taken from the program's current folder.
- `vdc-ram` = `16` (default) or `64`: the VDC's video RAM in KB. Changing it restarts the machine, because the KERNAL sizes the video RAM at start-up.
- `vdc-version` = `1` (default, the 8563-R8), `0` (the first version, 8563-R7A) or `2`: the version of the VDC, which its status register shows in bits 0-2. Programs made for the later version look wrong on the first one, GEOS 128 in black and white among them: the picture is moved to the right.

`machine.screen.text` reads the 40-column VIC screen (not the 80-column VDC screen). Known defect: a typed `;` arrives as `[` and `:` as the pound sign.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\C128\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).

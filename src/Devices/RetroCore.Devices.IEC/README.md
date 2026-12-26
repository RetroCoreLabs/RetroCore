# RetroCore.Devices.IEC

HLE (high-level-emulation) Commodore IEC peripherals for the RetroCore ecosystem.

- **`IECDiskDrive`** — a 1541 / 1571 / 1581 disk drive that serves a `.d64` /
  `.d71` image **or a host folder**, addressed 8–11 on the IEC bus. It answers
  `LOAD"$",8` with the classic CBM directory program, and `LOAD"name",8` with the
  file's bytes.
- **`CbmDiskImage`** — parses the CBM directory (track 18) of a `.d64` (35/40
  track) or `.d71` (70 track, double-sided) image.
- **`FolderDiskImage`** — presents a host folder as a virtual disk, each file an
  entry, so you can `LOAD` straight from a directory of programs.
- **`CbmDirectory`** — builds the `LOAD"$"` BASIC directory program from any
  `IDiskImage`.
- **`CpmDirectory`** — a CP/M 32-byte directory-entry reader, for listing the
  C128's 1571 CP/M disks.

Built on `RetroCore.Buses.IEC`. The drive is an `IECDevice`, so a
true LLE 1541/1571 (its own 6502 + ROM, ticked by the machine clock via
`IECDevice.Tick`) can later drop in beside these HLE drives with no machine
changes.

## ROMs

**1571 drive ROM** (the drive's own 6502 program, used only by the low-level 1571 drive,
`Lle1571Drive`). The user supplies it; it is not in this package. The drive looks in the
`Drives/1571/ROMs` folder under the RetroCore root (next to the machines folder), tries
`1571-rom.310654-05.bin` first and then `1571cr-rom.318047-02.bin`, and checks only the size
(32 KB). A host can also hand the bytes over through `IecDeviceFactory`.

| File | Size | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|
| `1571-rom.310654-05.bin` | 32,768 | `dae964d64b7843ff86c008d396dda208` | `f1be619c106641a685f6609e4d43d6fc9eac1e70` | the Commodore firmware archive at zimmers.net, <https://www.zimmers.net/anonftp/pub/cbm/firmware/drives/new/1571/index.html>, which lists it at this size (recorded in `src/docs/architecture/lle-1571-drive-plan.md` and a link file beside the legacy copy in `Emulated.Machines/ROMS/Drives/1571/`, which holds the same bytes) |
| `1571cr-rom.318047-02.bin` (the C128D's built-in 1571) | 32,768 | `f9158328494b3e269f86ef419792c2e5` | `14ee7a0fb7e1c59c51fbf781f944387037daa3ee` | the same zimmers.net folder, which lists it at this size and calls that dump suspicious (the same as 318047-01) |

Checksums measured 2026-11-16 on the files in the user's folder. Licence: not known (Commodore's
copyright; the archive states none). The high-level drives (`IECDiskDrive`) need no ROM, and no
1541 ROM is loaded anywhere.

**Commodore MPS-803 printer** (`CommodoreMpsPrinter`): needs no ROM. Its own 7 x 6 dot font is not
used yet; text is drawn in a Courier stand-in. No search for a dump of that font has been made.

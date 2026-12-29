# RetroCore.Devices.IEC

HLE (high-level-emulation) Commodore IEC peripherals for the RetroCore ecosystem.

- **`IECDiskDrive`** — a 1541 / 1571 / 1581 disk drive that serves a `.d64` /
  `.d71` image **or a host folder**, addressed 8–11 on the IEC bus. It answers
  `LOAD"$",8` with the classic CBM directory program, and `LOAD"name",8` with the
  file's bytes.
- **`CbmDiskImage`** — parses the CBM directory (track 18) of a `.d64` (35/40/42
  track) or `.d71` (70 track, double-sided) image.
- **`FolderDiskImage`** — presents a host folder as a virtual disk, each file an
  entry, so you can `LOAD` straight from a directory of programs.
- **`CbmDirectory`** — builds the `LOAD"$"` BASIC directory program from any
  `IDiskImage`.
- **`CpmDirectory`** — a CP/M 32-byte directory-entry reader, for listing the
  C128's 1571 CP/M disks.

Built on `RetroCore.Buses.IEC`. A drive is an `IECDevice`, so the drives that run
their own ROM on their own processor (1541, 1571, 1581 and CMD HD, in `src/Lle`)
sit on the bus beside these. Such a drive has its own clock, 1 or 2 MHz, whatever
the clock of the computer is: it counts the bus clocks as time
(`src/Lle/LleDriveBoard.cs`, tests `LleDriveClockTests`).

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
copyright; the archive states none). The high-level drives (`IECDiskDrive`) need no ROM.

**CMD HD boot ROM** (used only by `CmdHdDrive`). The user supplies it; it is not in this package. It goes
into the folder `Drives/CMDHD/ROMs` of the data folder under this name, and the size is checked. Without it
no drive is attached, and the message names the file, the size and the folder.

| File | Size | MD5 | SHA-1 |
|---|---|---|---|
| `cmd_hd_bootrom_v280.bin` | 32,768 | `d0d97a52d3455aac4e23afcfadaa3a59` | `defd8bc04a52904b8a3560f11c82126619513a10` |

It is licensed software that is still sold.

## The hard disk of a CMD HD

The disk is a file with a name ending in `.dhd`: the sectors of the disk, 512 bytes each, and nothing else. On
device 8 to 11 it goes in and out through the storage slot `drive`, like the disk of every other drive, and the
drive offers four sizes for a new one (`HD-20`, `HD-40`, `HD-100`, `HD-200`). Every change of the disk turns the
power of the drive off and on. One drive at a time can write to a file; a second one is refused.

The number the drive is attached on is only its place in the list. On the bus it answers with the number kept
on its own disk: 30 until its system is on the disk, 12 after CREATE SYS, until CMD's program HD-TOOLS sets
another one (menu 1). A SWAP button makes it 8 or 9.

`CmdHdDrive.FrontPanel` holds the buttons and lamps of its front; the IEC Devices window draws them and
`machine.iec.press` presses them. Two of the buttons are RESET with others held: install mode (SWAP 8 and
SWAP 9) and configuration mode (WRITE PROTECT).

**Commodore MPS-803 printer** (`CommodoreMpsPrinter`): needs no ROM. Its own 7 x 6 dot font is not
used yet; text is drawn in a Courier stand-in. No search for a dump of that font has been made.

## What the built-in drive can do

The built-in drive (`IECDiskDrive`) needs no ROM. It reads and writes files on a `.d64`, `.d71` or
`.d81` image or in a folder of the host, and carries out these commands on channel 15:

| Command | What it does |
|---|---|
| `S:NAME,NAME` | Scratch: deletes files. `*` and `?` work, and `=S` at the end takes only sequential files (`=P` programs, `=U` user files). Locked files stay. |
| `R:NEW=OLD` | Renames a file. |
| `C:NEW=A,B` | Copies one to four files, one behind the other, into a new one. Not for relative files. |
| `N:NAME,ID` | Formats: wipes the disk. Without `,ID` it only empties the directory. |
| `V` | Validates: works out again which blocks are free, and removes files that were never closed. |
| `I`, `UI`, `UJ` | Reads the disk again; starts the drive again. |

`OPEN` takes a drive number, a file type and a mode: `"0:NAME,S,W"`, `,R` to read, `,A` to add at the
end, `@0:` in front to replace a file. The answers are those of the real 1541, 1571 and 1581: one
table of commands (`tests/DriveCommandTable.cs`) is run on the built-in drive and on the three ROMs.
Not carried out: memory and block commands (`M-R`, `U1`, `B-P` and so on, answer 31) and relative
files. Programs that send code into the drive need a drive that runs its ROM.

In a folder of the host, a program is kept as `NAME.prg`; other file types, and names a host file
cannot have, are kept as PC64 files (`NAME.S00`), which hold the type and the name. Scratch and
rename work on the real files of the folder. Two things protect them: a file marked read-only on the
host is not deleted, and a folder is never formatted (answer 26).

## `.g64` disks

A `.g64` file holds the raw bytes of each track and the speed they were written at, so it can hold
disks with copy protection, which a `.d64` cannot. The real-ROM 1541 and 1571 read it (`G64Disk`; the
file itself is read by RetroIO's `G64Image`): tracks of any length, half tracks, tracks up to 42 and a
speed that changes inside a track. What the drive writes goes into the file as soon as the head stops
writing (`G64WriteBack`). Mount a copy, or mount read-only, to keep an original as it is. The file has one
side, so a 1571 cannot write side two. The built-in drives, the 1581 and the CMD HD
refuse the file, and `IecDriveBay.MediaProblem` gives the reason for the user.

## A `.d64` disk written on side two by the real-ROM 1571

A `.d64` file holds one side of a disk. The real-ROM 1571 in 1571 mode writes both sides
when it formats (on a C128, `HEADER` does that). From the first write to side two:

- a new file with the same name ending in `.d71` is made beside the `.d64` and gets both
  sides; side one starts as the drive holds it at that moment. A `.d71` of that name that
  is there already is never written over: the new file is then named `name (2).d71`, or
  the first free number after that;
- the `.d64` file is put back to what it held before the run of writes that reached side
  two (for a format: before the format), and nothing more is written into it;
- the drive goes on with the `.d71` file, one log line names both files, and
  `GcrDriveMechanism.ImageFileChanged` is raised once. The C128's drive slot shows the new
  file from then on.

A 40- or 42-track `.d64` cannot become a `.d71` (a `.d71` holds 35 tracks per side, and its tracks
36 to 70 are side two). The drive does not write side two of such a disk, so a format in
1571 mode ends with the ROM's `20,READ ERROR` (measured 2026-12-26), where the second side
would otherwise be lost. A disk mounted from bytes with no file is write protected, as before.
The code and the reasons are in `src/Lle/GcrImageWriteBack.cs`.

## Running the tests

A plain run leaves two groups of slow tests out: those of the real-ROM 1581 (category `Slow1581`,
33 tests: each powers the drive on and runs its ROM) and those that check the table of drive
commands on the 1541, 1571 and 1581 ROMs (category `SlowDriveRom`, 243 tests). The rule is in one place,
`tests/everyday.runsettings`, which the test project names in `RunSettingsFilePath`; the
runner script `eng/scripts/run-all-tests.ps1` and the build workflow both run a plain
`dotnet test`, so both follow it.

```
dotnet test src/Devices/RetroCore.Devices.IEC/tests -c Release
dotnet test src/Devices/RetroCore.Devices.IEC/tests -c Release --filter "TestCategory=Slow1581"
dotnet test src/Devices/RetroCore.Devices.IEC/tests -c Release --filter "TestCategory=SlowDriveRom"
```

The first is the everyday run (498 tests on 2026-12-28). The others run a slow group alone (about a
minute, and about five minutes); run them before a merge and whenever the drive code changes. A run
with `--filter` is not narrowed by the settings file (measured 2026-12-26 with the two
commands above), so a filter that names a slow test runs it.

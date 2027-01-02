# RetroCore.Machines.C64

The Commodore 64 — MOS6502 @ ~1 MHz, 64 KB RAM, the iconic VIC-II / SID / dual-CIA
hardware, and the PLA + 6510-port memory-banking scheme — built on the canonical
`SystemBus` + `MachineBuilder`.

**First start, programs, disks and cartridges:** [the machine's help](src/Help/C64/about.md), in the program with
`machine.help c64`.

## Where to read what

Start with `C64Board`: its constructor lists the chips and gives the memory map, the clocks and the
interrupt lines in one chain, and the methods below it are the wires between the pins.

| File in `src/` | What is in it |
|---|---|
| `C64Board.cs` | The chips and how they are connected |
| `C64MemoryMap.cs` | What the processor and the VIC-II see at each address, and the memory at power-on |
| `C64IoBlock.cs` | `$D000-$DFFF`: the I/O chips, the character ROM or the RAM |
| `C64UltimaxMemory.cs` | The addresses an Ultimax cartridge leaves empty |
| `C64Cartridge.cs`, `C64CrtImage.cs` | The cartridge slot, and the `.crt` file |
| `Cartridges/` | What each type of cartridge does: ROM banks, registers, RAM, flash chips |
| `C64CartridgeRam.cs` | Shows a cartridge with RAM the accesses to `$8000-$BFFF` |
| `C64ExpansionPort.cs` | RAM expansions: access to the memory, IRQ, the `$FF00` listener |
| `C64KernalTraps.cs`, `C64ProgramLoader.cs`, `C64KernalZeroPage.cs` | The fast LOAD and SAVE, and loading a `.prg` file |
| `C64Roms.cs` | Finding the ROMs and choosing the character ROM |
| `C64Machine.cs` | The machine as the host sees it: running, reset, settings, screen, keyboard, sound, drives |

The PLA decides what is visible from three pins of the 6510 port at `$00/$01` (LORAM, HIRAM, CHAREN)
and two pins of the cartridge (GAME, EXROM). `C64MemoryMap.Apply` asks it again each time one of them
changes.

## ROMs

The BASIC / KERNAL / CHARGEN ROMs are Commodore copyright and are **not**
embedded — supply them via the ROM-slot mechanism; the package ships with inert
placeholder ROMs so the machine constructs and banks correctly for testing.

Without them the C64 can run [Open ROMs](https://github.com/MEGA65/open-roms), free replacements under the GNU LGPL
version 3: `machine.rom.download` fetches them, and so does the Download button in the window program.

With the genuine ROMs (BASIC `901226-01`, KERNAL `901227-03`, CHARGEN
`901225-01`) the machine boots to `**** COMMODORE 64 BASIC V2 ****` / `READY.`.

Download the C64 ROMs from the Zimmers CBM firmware archive:
<https://www.zimmers.net/anonftp/pub/cbm/firmware/computers/c64/index.html>

Expected files / sizes: `c64-basic.rom` (8 KB), `c64-kernal.rom` (8 KB),
`c64-chargen.rom` (4 KB).

The user supplies all three, in the `C64/ROMs` folder under the RetroCore machines folder (or with
`--rom:<slot>=PATH`); the machine checks the name and size, not a checksum. Copies are also kept in
the old (pre-NuGet) ROM tree of the repository, `Emulated.Machines/ROMS/C64/`, whose
`Rom source.txt` gives the zimmers.net link for each file. Checksums of the user's files
(measured 2026-11-16):

| Slot | File (also accepted) | Chip | Size | MD5 | SHA-1 |
|---|---|---|---|---|---|
| `basic` | `c64-basic.rom` (`basic.901226-01.bin`) | 901226-01 | 8,192 | `57af4ae21d4b705c2991d98ed5c1f7b8` | `79015323128650c742a3694c9429aa91f355905e` |
| `kernal` | `c64-kernal.rom` (`kernal.901227-03.bin`) | 901227-03 | 8,192 | `39065497630802346bce17963f13c092` | `1d503e56df85a62fee696e7618dc5b4e781df1bb` |
| `chargen` | `c64-chargen.rom` (`characters.901225-01.bin`) | 901225-01 | 4,096 | `12a4202f5331d45af846af6c58fba946` | `adc7c31e18c7c7413d54802ef2f4193da14711aa` |

Licence: not known (Commodore's copyright; the archive states none).

### Choosing the character ROM

The machine configuration window (Machine > Configure…) has a **character-rom** dropdown, the same
mechanism as the C128's (see that README). It lists the usual `c64-chargen.rom` (named by what its
checksum says it is), then every other 4 KB file in the `ROMs` folder whose SHA-1 is in the table
below, whatever the file is called, then any file named `c64-chargen.NAME.rom`, listed as NAME. The
choice is saved with the machine and used from the next start. As an .ini line:

    machine.start c64 --args "--character-rom=danish"

A chosen file that is not in the folder is reported in the status bar by name; the machine keeps
the ROM it has.

| Name | Shown as | Source | SHA-1 |
|---|---|---|---|
| `standard` | Standard (901225-01) | zimmers.net `characters.901225-01.bin` | `adc7c31e18c7c7413d54802ef2f4193da14711aa` |
| `swedish` | Swedish (325018-02) | zimmers.net `characters.325018-02.bin` | `20df25e0ba1c88f31689c1521397c96968967fac` |
| `swedish-c2g007` | Swedish, labelled C2D007 (325018-02) | zimmers.net `characters.325018-02.C2G007.bin` | `446ae58f7110d74d434301491209299f66798d8a` |
| `danish` | Danish (901225-01-DK) | zimmers.net `characters.901225-01-DK.bin` | `41b2ee311b022980144cf8abbf74c00494f34265` |
| `spanish` | Spanish C64C (325056-03) | zimmers.net `characters.325056-03.bin` | `4f57259fff9ef1963a4e87165a6f35ca23864c76` |
| `japanese` | Japanese (906143-02) | zimmers.net `characters.906143-02.bin` | `0fad19dbcdb12461c99657b2979dbb5c2e47b527` |
| `turkish` | Turkish | zimmers.net `characters.turkish.bin` | `b6e04fc98061085f1020d505a3ce5b41ef8047cb` |
| `open-roms` | Open ROMs (free replacement) | MEGA65 open-roms project (github.com/MEGA65/open-roms); the copy in this repository is `Emulated.Machines/ROMS/C64_OpenRom/chargen_openroms.rom` | `466e399a5e994b52f6cef6019b32b9f6b504cd14` |

The zimmers.net checksums were measured on the files from the C64 page above, 2026-11-17; their
licence is not known (Commodore's copyright). The open-roms licence is stated on the project page
and was not checked here.

## Video chip

**video-chip** in the machine configuration window (Machine > Configure…) chooses between the two chips the
PAL C64 was sold with. As an .ini line:

    machine.start c64 --args "--video-chip=8565"

| Value | Chip | What a program shows with it |
|---|---|---|
| `6569` | The first C64. The setting a new machine has | None of what is named below |
| `8565` | The C64C | A light grey dot where a program writes a colour. A change of ECM or BMM in the middle of a line comes three or four dots later, a sprite's change of colour mode one dot earlier. A light pen reads one step further left |

All other parts stay as they are: the SID is a 6581 and the CIAs are 6526 with both.

## Loading programs & disks

### Drag-and-drop a program (`.prg` / `.p00`)

Drop a `.prg` (or a PC64 `.p00`–`.p99` container) onto the running machine and it
is loaded straight into RAM at the address in its header — a `.p00` has its 26-byte
PC64 header stripped first. A BASIC program (load address `$0801`) has its
end-of-program pointers fixed up and is **auto-RUN**. When BASIC does not wait for a line,
because another program runs or the machine is still starting up, the C64 is switched off and on
first, so the new program always starts. A machine-language program
(any other address) is placed in memory but not started — there is no portable
entry point to call. `C64Machine` implements `IProgramLoadable`, so this also
works from any host that drives that capability.

### Disk drives (devices 8–11)

A new C64 has **one HLE disk drive**, on device 8. The device numbers 9, 10 and 11 hold nothing
until a drive is added (`machine.iec.attach 9 1541`; unit 0 = device 8 … unit 3 = device 11), so a
program that asks gets "device not present" there. More drives than needed do harm: each one answers
on the serial bus, and some fast loaders (the demo Edge of Disgrace) wait for ever when a second one
does. Settings saved by an older version may still list drives on 9 to 11: take them off with
`machine.iec.detach 9`. Each drive serves either a CBM disk image (`.d64` / `.d71`)
or a **host folder as a disk** (see below). `C64Machine` implements
`IStorageMountable`, so the RetroCore **Storage / Disks** window shows one row per
device with **Mount… / Change… / Folder… / Eject**. Dropping a `.d64` / `.d71`
onto the window mounts it into the first free drive.

From BASIC:

  - `LOAD"$",8` — list the directory of device 8 (then `LIST`).
  - `LOAD"NAME",8` — load `NAME`, relocating it to the BASIC start (`$0801`).
  - `LOAD"NAME",8,1` — load `NAME` at the address stored in its own header.
  - Use `,9` / `,10` / `,11` to address the other drives, once they are added.

> Gotcha (authentic): `LOAD"$",8,1` loads the **directory** at its own address
> `$0401`, which is screen RAM — so you see garbage on the screen and `LIST` shows
> nothing. This is exactly what a real C64 does; use `LOAD"$",8` (no `,1`) to get a
> LISTable directory.

### Drives that run their own ROM

The drives above answer as a disk service: they have no processor. A program that sends its own
code to the drive (GEOS, most fast loaders and copy protections) needs a drive that runs the real ROM.
Attach one in the drive window, or from the command line, and then put the disk in:

```
machine.iec.attach 8 lle1541
machine.mount drive "disk.d64" --unit 0
```

The kinds are `lle1541`, `lle1571`, `lle1581` and `cmdhd`. The ROM comes from `Drives/<model>/ROMs` in
the data folder; without it the drive is not attached and the message names the folder. LOAD and SAVE
to such a drive always go over the serial bus. The 1541, 1571 and 1581 are tested on the C64
(`C64RealRomDriveTests`); the CMD HD is tested on the C128 only.

The CMD HD is a hard disk drive. Its disk is a `.dhd` file: attach the drive on a number from 8 to 11, then make a
new disk with the **New disk…** button or `machine.newdisk drive "hd.dhd" --unit 1 --size HD-20`, and put it in
like any other disk. The buttons and lamps of its front are in the IEC Devices window; from the command line,
`machine.iec.press 9` lists the buttons and `machine.iec.press 9 install` presses one. A new disk must first get
the drive's own system from CMD's utilities disk.

The real-ROM 1541 and 1571 also take `.g64` files, copies of the raw tracks that keep the copy
protection of an original disk. SAVE writes into the file, as with a `.d64`. The other drives refuse them and say why.

### Folder as a disk

Point a drive at a host folder (the **Folder…** button, or mount a directory path)
and every file in it becomes a directory entry: `LOAD"$",8` lists the folder and
`LOAD"NAME",8` loads a file straight from it. Two file forms are recognised:

  - **Plain files** (`prog.prg`, `data.bin`): names are upper-cased, truncated to 16
    characters, and a `.prg` extension is stripped for display (so the authentic form
    is `LOAD"PROG",8`, just like a real 1541) — the bare name and the full host
    filename both resolve, so `LOAD"PROG.PRG",8` works too.
  - **PC64 containers** (`prog.p00`/`.s00`/`.u00`/`.r00`/`.d00`): the single-file
    wrapper used by old PC emulators. The file is listed under the **original CBM
    name and type stored inside it** (not the host filename), and the 26-byte header
    is stripped on load so a `.p00` (PRG) loads exactly like a plain `.prg`.

The folder is re-scanned on every directory read, so dropping a new file in is
picked up live.

### Fast load (KERNAL LOAD trap)

Loads use an HLE fast-path: a trap on the published KERNAL `LOAD` entry (`$FFD5`)
serves the request directly from the drive and returns instantly, skipping the
slow bit-serial loop, while still running BASIC's normal post-load relink so
LIST / RUN behave exactly as after a real load. Only a disk device (8–11) that has
media mounted is intercepted — tape, an empty drive, and the verify path fall
through to the real KERNAL (an absent drive then reports `DEVICE NOT PRESENT`,
as on hardware). `SAVE` (`$FFD8`) is handled the same way. After a fast `LOAD` the
status, the secondary address, the bus timer and the serial lines are as the real
`LOAD` leaves them. The bit-level setting in the drive window
(`C64Machine.KernalTrapEnabled = false`) turns the trap off; every file then goes
over the serial bus with the KERNAL's own routines.

## Keyboard

The C64 keyboard is an 8×8 scanned matrix (CIA1 Port A selects a column on
`$DC00`, Port B reads the rows on `$DC01`). The emulation is fully matrix-driven:
the modifier keys *hold their matrix cell* and the **KERNAL** decodes every
combination, so the result is exactly what real hardware produces — including the
PETSCII graphics that Shift and the Commodore key select, and the
uppercase/graphics ↔ lowercase character-set toggle.

### Modifiers and the Commodore key

The C64 has no dedicated PC equivalents for some keys, so they are mapped to PC
keys that don't collide with the host:

| C64 key            | PC key      | Notes                                                       |
|--------------------|-------------|-------------------------------------------------------------|
| **SHIFT**          | Shift       | Held in the matrix — Shift + letter gives the graphic.      |
| **Commodore (C=)** | **Tab**     | Hold Tab + key for the C= graphic. (Left-Alt is taken by the Windows menu.) |
| **CTRL**           | Ctrl        | Ctrl + digit = colour codes, etc.                           |
| **RUN/STOP**       | **Esc**     | On the on-screen keyboard it is a *sticky* key (see below). |
| **RESTORE**        | **PageUp**  | Not a matrix key — wired to the CPU NMI.                    |
| **CLR/HOME**       | Home        |                                                             |
| **INST/DEL**       | Backspace   |                                                             |
| Cursor keys        | Arrow keys  | Left/Up are synthesised as Shift + Right / Shift + Down.    |
| Function keys      | F1 to F8    | F2/F4/F6/F8 are synthesised as Shift + F1/F3/F5/F7.         |

### Key combinations

  - **Shift + letter** → one PETSCII graphic (e.g. Shift + A = the spade ♠).
  - **C= (Tab) + letter** → the other PETSCII graphic (the Commodore graphic).
    These are the two symbols printed on the front of each key; the actual glyph
    also depends on the active character set.
  - **C= + Shift** (Tab + Shift) → toggle the character set
    (uppercase/graphics ↔ lowercase/uppercase). The KERNAL flips the VIC
    character base in `$D018`.
  - **RUN/STOP + RESTORE** (Esc + PageUp) → warm reset (clears the screen back to
    `READY.`). Note this is RUN/STOP + RESTORE, *not* C= + RESTORE.

### On-screen (virtual) keyboard

Open it from the RetroCore UI; it renders the real C64 layout with the two
character-ROM graphics on each letter-key front. The modifier keys (SHIFT, C=,
CTRL, SHIFT-LOCK) are click-to-latch — click one (it highlights), then click the
target key. **RUN/STOP is a sticky key** so RUN/STOP + RESTORE works with a
single mouse: click **RUN/STOP** (it stays down), click **RESTORE**, then click
**RUN/STOP** again to release. Pressing a physical key lights the matching
on-screen key.

### Typing notes

  - Layout-correct characters arrive via the host's text-input path, so a Nordic
    `Shift+2` produces `"` and `AltGr+4` produces `$` (the synthetic Ctrl that
    Windows pairs with AltGr is dropped so it is not read as Ctrl + 4).
  - Physical Shift reaches the matrix, so `Shift + A` types the spade graphic —
    the authentic C64 behaviour, not a plain `A`.

## Controller ports

Joysticks: control ports `control1` and `control2` through the shared controller code (pad 1 and the numeric keypad drive port 2 by default). See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the text screen (the VIC-II screen memory read as characters, upper case or lower case set as the machine shows it).

## Cartridges

Put a `.crt` file in with the cartridge window. The machine starts again with it.

| Type in the file | Cartridge | What works |
|---|---|---|
| 0 | Normal, 8 KB, 16 KB or Ultimax | all |
| 1 | Action Replay 4 to 6 | ROM banks, RAM, and the freeze button |
| 5, 15, 17, 19 | Ocean, C64GS, Dinamic, Magic Desk | ROM banks |
| 8 | Super Games | ROM banks and the lock |
| 9 | Atomic Power, Nordic Power | ROM banks, RAM, the RAM at `$A000`, and the freeze button |
| 32 | EasyFlash | ROM banks, RAM, and erasing and writing its two Am29F040 flash chips |
| 36 | Retro Replay; with subtype 1 Nordic Replay | ROM banks, RAM, both registers, and the freeze button |
| 53 | Pagefox | both EPROMs and the RAM |

Any other type shows its first bank only. The cartridge window says so.

Not there: the flash mode of the Retro Replay.

**The freeze button.** Press **Freeze** in the cartridge window, or give the command
`machine.cartridge.press freeze`. The running program stops and the menu of the cartridge comes up; "restart"
in that menu lets the program go on where it was. As on the real cartridge, the freeze waits for the next
interrupt the processor takes. A program that shut out the IRQ and holds the NMI line low is not stopped, and
on a Retro Replay a program can switch the button off.

How the memory looks during a freeze was measured on a Retro Replay and a Nordic Replay. The Action Replay,
Atomic Power and Nordic Power are taken to be the same; that is not measured.

What a program writes into an EasyFlash, a saved game for example, goes into a copy beside the file:
`game.crt` gets `game.saved.crt`, a second after the last write. The next time `game.crt` is put in, the copy
is used. `game.crt` itself never changes; delete the copy to begin again with it. The cartridge window shows
whether the copy could be written.

## Memory below the ROMs and the I/O area

- A write to a ROM address, or to `$D000-$DFFF` while the character ROM is shown, goes to the RAM below.
  A write to `$D000-$DFFF` while the I/O is shown reaches the chip only.
- `$00/$01` are the CPU port. The RAM there is seen by the VIC only, and a write to the port leaves the
  byte the VIC read in the same clock in it.
- With an Ultimax cartridge only `$0000-$0FFF` is RAM for the CPU. The VIC still sees all RAM, has no
  character ROM, and finds the upper 4 KB of ROMH at `$3000-$3FFF` of its bank. With a Retro Replay that
  is so for the screen codes and the first and third sprite bytes only: it pulls GAME low in the
  processor's half of the clock.
- At the first start the RAM holds `00 00 FF FF FF FF 00 00`, over and over, and the inverse in
  `$4000-$7FFF` and `$C000-$FFFF`, as read out of a real C64C. Other boards have other patterns. A reset keeps the RAM; a cold reset clears it to `00`.

Source for the first three: "The C64 PLA Dissected", Thomas Giesel.

## C64 test programs

A public collection of C64 programs checks the machine against real ones: the chip timing down to
single clocks and dots, the undocumented opcodes, and the sound registers. A program reports its own
result by writing `$00` (right) or `$FF` (wrong) to `$D7FF`, or is judged by comparing the screen
with a reference picture. Each one has its own cycle limit.

The programs are not in this repository. Two scripts in `src/eng/scripts/c64/` handle them:

    src/eng/scripts/c64/get-test-programs.sh              # fetch them, once
    src/eng/scripts/c64/run-test-programs.sh failing      # run those that do not pass yet
    src/eng/scripts/c64/run-test-programs.sh passing      # run those that pass (hours)
    src/eng/scripts/c64/run-test-programs.sh CIA/tod/     # run those whose name holds this text
    src/eng/scripts/c64/run-test-programs.sh VICII/ 12000000   # stop each one after 12 million clocks

They are kept in `Machines/C64/test-programs` under the RetroCore data folder, or in the folder
named by `C64_TEST_PROGRAMS`; the C64 ROMs are needed too. `JOBS` sets how many run at once. The run
ends with the count for each group and the name of a table with every program. Without the
programs these tests fail and name the script that fetches them. The code is in `tests/TestPrograms/`.

An ordinary test run starts none of them. They are in three sets, each a test category:

| Set | Category | Programs |
|---|---|---|
| `passing` | `C64ProgramsPassing` | every program that is in neither list |
| `failing` | `C64ProgramsFailing` | `tests/TestPrograms/failing-programs.tsv`, with the reason for each. A program that passes is reported, so its line can be taken out |
| `wrong-pictures` | `C64ProgramsWrongPicture` | `tests/TestPrograms/wrong-pictures.tsv`: the reference picture is wrong in the dots named there, with the proof. All other dots are compared |

`tests/TestPrograms/start-delays.tsv` holds the programs that must wait at the BASIC prompt before they are
started, because their result depends on the moment, with the reason. `tests/TestPrograms/real-drives.tsv` holds the
programs that need a drive that runs its own ROM, and which one.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\C64\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).

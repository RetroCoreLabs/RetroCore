# RetroCore.Machines.CommodoreLCD

Emulation of the **Commodore LCD** prototype (shown at Winter CES, January 1985) — a
3-pound clamshell laptop that, despite the nickname, shares almost nothing with the
Commodore 64 or 128.

## Hardware (verified against the surviving prototype)

| Part | Role |
|------|------|
| GTE **G65SC102** (CMOS 65C02) | Main CPU, fed a 4 MHz crystal; 1 MHz peripheral bus (XTAL/4) |
| Custom **MMU gate array** | 18-bit (256 KB) address space banked into the CPU's 64 KB view |
| Custom **LCD gate array** + 4 KB char ROM | 480 x 128 mono LCD, 80 x 16 text, 25-line virtual screen with Y-scroll |
| **R65C22 VIA** x 2 (`$F800`, `$F880`) | Keyboard scan, RTC bus, beeper, IEC, Centronics |
| **MOS6551 / G65SC51 ACIA** (`$F980`) | RS-232 / built-in 300 bps modem |
| OKI **MSM58321 RTC** | Real-time clock (driven over VIA1 port A) |

Address space: lower 128 KB RAM, upper 128 KB ROM. Stock RAM was 32 KB (internally
expandable to 64 KB, externally to 128 KB). 96 KB of CMOS ROM holds BASIC 3.6 plus the
built-in office suite (word processor, spreadsheet, calculator, terminal, etc.).

## ROMs

The five ROMs (the `13apr` 1985 prototype set) are **not in the package**. The user puts the ROM
files in `<data folder>/Machines/CommodoreLCD/ROMs`, under one of the file names in the table (or
picks a file with `--rom:<slot>=PATH`). Every slot is required: with a file missing or of the
wrong size that ROM is empty, the slot is reported in the machine's ROM report, and the host shows
which file to put where instead of a running machine. The LCD reads its characters from the loaded
`character` file. No checksum is checked; the checksums below are of the 13apr set.

| Slot | What it is | File names accepted | Size | MD5 | SHA-1 |
|---|---|---|---|---|---|
| `kernal` | U102 KERNAL (holds the reset and interrupt vectors) | `kizapr-u102.bin`, `k12apr.u102` | 32,768 | `d9dd6d882389a648a126b669c9f95b30` | `e49c20b237a78b54c2cb26b133d5903bb60bd8ef` |
| `applications` | U103 applications | `sizapr-u103.bin`, `s12apr.u103` | 32,768 | `be8ec24a51448d82775bf5705918b0ee` | `f0842f370607f95d0a0ec6afafb81bc063c32745` |
| `wordprocessor` | U104 word processor, terminal, memo | `sept-M-13apr-u104.bin`, `wp-t-m-13apr.u104` | 32,768 | `89add503e878a7b1d08c484896e29322` | `fcab6f0bbeef178eb8e5ecf82d9c348d8f318a8f` |
| `spreadsheet` | U105 spreadsheet, calculator | `SS-CALC-13apr-u105.bin`, `ss-calc-13apr.u105` | 32,768 | `81b28887f2c19fb8a322a93049899fa2` | `b08f3169b7cd696bb6a9b6e6e87a077345377ac4` |
| `character` | U16 LCD character ROM | `lcd-char-rom-u16.bin` | 4,096 | `7873eb30b025e29d54047fb3500ce164` | `cb594801438849f933ddc3e64b03b56f42f59f09` |

**Where they came from:** the comments in the source files say
"ROMS from <http://www.zimmers.net/anonftp/pub/cbm/firmware/computers/lcd/index.html>" (first
committed 2026-06-25, commit `3f4e40dd3`). The per-file links in those comments no longer work:
the page now lists the same set (dumped by Bil Herd) under other names - `kiz-apr-u102.bin`,
`siz-apr-u103.bin`, `term-sept-M-13apr-u104.bin`, `calc-13apr-u105.bin`, `char-rom-u16.bin` - at
the same sizes; their checksums were not compared. The original dumps are also offered as
`commodore-lcd-roms-bil-herd.zip` at <https://mikenaberezny.com/2008/10/04/commodore-lcd-firmware>.
(The comment in `sept-M-13apr-u104.cs` names the wrong file, `lcd-char-rom-u16.bin`.)

**Licence:** not known; neither page gives terms for the dumps.

## Input

The real machine is **keyboard-only** — a full-stroke QWERTY plus an F1–F8 soft-key row
(used as on-screen menu buttons by the built-in software). There is **no touchscreen**;
the often-cited "touch + Jane GUI" was a planned future feature never built into the
prototype. The on-screen virtual keyboard provides click/tap interaction.

## Status

Port in progress. See `Docs/` for the original schematics and hardware/MMU/LCD spec
scans. The KERNAL, application and character ROMs (the `13apr` prototype set) are files
the user puts in the machine ROMs folder; see "ROMs" above.

> Clean-room implementation. MAME's `clcd.cpp` and lgb's `xemu` were used only as
> behavioural **specifications**; no third-party code was copied. RetroCore is MIT.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\CommodoreLCD\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).

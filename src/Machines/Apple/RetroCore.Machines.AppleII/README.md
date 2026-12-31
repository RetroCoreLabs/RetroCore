# RetroCore.Machines.AppleII

**First start:** [the machine's help](src/Help/AppleII/about.md) has the ROM files, floppies, tapes. In the program:
`machine.help appleiiplus`.

Minimal Apple II machine package — validator for the `CPU.MOS6502` NuGet port.

See `src/docs/README.md` for usage, memory map, and port status.

## Build

From this folder:

```
dotnet build RetroCore.Machines.AppleII.sln
```

## Test

```
dotnet test RetroCore.Machines.AppleII.sln
```

## ROMs

The user supplies every ROM; none is in the repository. All variants read the `AppleII/ROMs`
folder under the RetroCore machines folder. A slot can be pointed at a file with
`--rom:<slot>=PATH` (also `--rom=PATH`, `--monitor-rom=`, `--system-rom=`). No checksum is checked;
the machine goes by name and size. Checksums below are of the user's files, measured 2026-11-16.

Most of the files are on the Asimov Apple II archive,
<https://mirrors.apple2.org.za/ftp.apple.asimov.net/emulators/rom_images/>: `apple.rom` and
`apple2o.rom` as loose files, `APPLE2E.ROM` inside `apple_iie_rom.zip`, and the chip files inside
`Apple II ROMs.zip`. The file list with SHA-1 and CRC32 in `docs/ROMS.md` of
<https://github.com/twistdroach/cortland> names these same files from that archive and gives the
same checksums. Licence of every Apple ROM: **not known** (Apple's copyright).

| Slot | Variant | File | Size | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|---|---|
| `system` | Apple ][ | `apple2o.rom` (Integer BASIC + Monitor) | 12,288 | `2a68f049d44e326574b95c0ec638c1ca` | `78008be557f643e956a106121bcc182c0fb9ea6d` | Asimov, loose file `apple2o.rom` |
| `system` | Apple ][+ | `apple.rom` (Applesoft + Autostart Monitor) | 12,288 | `5be2fd85a99905d57785390b8b6c4ed6` | `8c5ca0c39005dfb0898af2c0992f797cc77530c0` | Asimov, loose file `apple.rom` |
| `system` | //e | `apple2eu.rom` (the //e ROM of 1983, 6502) | 32,768 | `e14eae591b3569f54802f99c0355c817` | `9b041a861ae6ff99e466ad428700269db509ced6` | Asimov, `apple_2e_unenhanced_rom.zip` |
| `system` | Enhanced //e and clone; //e when it has no other | `APPLE2E.ROM` (the Enhanced //e ROM, 65C02) | 32,768 | `003a780b461c96ae3e72861ed0f4d3d9` | `d756eba578a6c5a4807510dfee30ee585c63755e` | Asimov, `apple_iie_rom.zip` |
| `system` | J-Plus | a J-Plus ROM (`apple2jp.rom`, `a2jp.rom`) | - | - | - | **NOT FOUND** (checked the user's folder and the Asimov listing); the J-Plus falls back to `apple.rom`, the US ][+ ROM |
| `video` | //e, Enhanced //e, ][ / ][+ and clone (as a fallback) | `APPLE2E_VIDEO.ROM` and `3420265A.bin` (the same bytes: character ROM 342-0265-A, with MouseText) | 4,096 | `9123fff3442c0e688cc6816be88dd4ab` | `b2b5d87f52693817fc747df087a4aa1ddcdb1f10` | Asimov, `Apple II ROMs.zip` |
| `video` | ][ / ][+ | `3410036.bin` (uppercase character ROM 341-0036) | 2,048 | - | - | not in the ROMs folder; a copy (CRC32 `64f415c6`) is inside `allroms/ROMS.ZIP` in that folder; Asimov, `Apple II ROMs.zip` |
| `video` | J-Plus | `a2jp.chr`, `3410070.bin` (Katakana character ROM) | - | - | - | **NOT FOUND** (checked the user's folder and the Asimov listing) |
| `video` | //e | `342-0133.bin` (the unenhanced //e character ROM) | - | - | - | **NOT FOUND**; the //e uses 342-0265-A instead |
| Disk II boot PROM (P5), not a slot | all | `3410027A.bin` (341-0027) | 256 | `2020aa1413ff77fe29353f3ee72dc295` | `d4181c9f046aafc3fb326b381baac809d9e38d16` | Asimov, `Apple II ROMs.zip` (CRC32 `ce7144f6`); where this copy was downloaded is not recorded |
| Disk II sequencer PROM (P6), not a slot | all | `3410028A.bin` (341-0028) | 256 | `c4f38c35eae48ec5416f7c8d670aa068` | `9a6fa10cd238772d3a64cf80288d6d364b9bb46f` | Asimov, `Apple II ROMs.zip` (listed by Cortland as `3420028A.bin`, CRC32 `9796a238`); `DiskIISequencer.cs` names Christer Ericson's P6 dump on retro.co.za, which could not be opened to compare |

Notes:

- The //e (not enhanced) takes `apple2eu.rom` when it is there. It starts with "Apple ][" at the top of the screen.
- The Disk II PROMs are looked for under `3410027A.bin`, `341-0027A.bin`, `341-0027.bin`,
  `3410027.bin`, `DISK2.ROM`, `disk2.rom`, `diskii.rom` (P5) and `3410028A.bin`, `341-0028A.bin`,
  `341-0028.bin`, `3410028.bin` (P6), 256 bytes each.
- `allroms/ROMS.ZIP` holds a second `3410027A.BIN` that is a scrambled read of the chip (its
  `ROMS.ZIP.TXT` says so) and a `3420028A.BIN` with its bytes in another order. Neither may be
  used in place of the files above.

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [apple2js](https://github.com/whscullin/apple2js), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.AppleII
```

## Usage

```csharp
using RetroCore.Machines.AppleII;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->


## Controller ports

Game I/O: one controller port, `gameport` (a joystick on PDL0 and PDL1, 0 to 150K ohms each, and three buttons), through the shared controller code. Any access to $C070-$C07F fires the four timers of the shared NE558 (`Ne558QuadTimer`), each running R x 0.022 uF counted in CPU cycles (Apple IIe Technical Reference Manual, pages 41-42 and 190); PDL2 and PDL3 have nothing connected and stay 1 once fired. See `src/docs/architecture/controller-input-design.md`.

## Display

The display draws what the soft switches `$C050` to `$C057` select, on page 1 or 2: 40-column text, low resolution (40 x 48
blocks, 16 colours), high resolution (280 x 192) and mixed graphics with four lines of text. The IIe models and the clone add
80-column text (`$C00D`, or `PR#3` in BASIC) and double high resolution (80 columns with `$C057` and `$C05E`). The picture is 560 x 192 dots, each
drawn twice as high as wide.

High-resolution colours follow the rules of the Apple IIe Technical Reference Manual, page 24: a lone dot is purple or green,
with bit 7 of its byte on blue or orange, and dots beside each other are white. This is the picture of
a colour monitor, the default. Text is white in text mode; the four lines of text under graphics have purple and green edges, as
on the real machine, because the signal carries colour then.

The picture is made line by line and column by column with the CPU's cycles (65 to a line, 262 lines), so a program can show
two modes in one picture by changing a switch at the right moment.

The option `monitor` connects another one: `color`, `white`, `green` or `amber`. It can be changed while the machine runs. A
monochrome monitor shows the dots of the signal, lit or dark: each of the 560 dots of double high resolution, and a block of
low resolution as its four bits over and over. No Apple manual gives values for the green and the amber; they are chosen.

The option `board` of `appleii-original` chooses the revision of the board, `1` or `0`. Revision 0 has only black, white, violet
and green in high resolution, and coloured edges on all text (Apple II Reference Manual, page 26). Its other differences, no reset
at power-on and the memory map fault with 20 or 24 KB, are not there.

`machine.screen.text` prints the text on the screen, 24 rows of 40 or 80 characters. In mixed mode the rows under the graphics
are empty, and with graphics alone it prints nothing.

## Cards

The options `slot1` to `slot5` and `slot7` choose the card in each slot; slot 6 holds the two floppy drives. A new choice takes
effect at the next power-on.

| Card | Value | What it is |
|---|---|---|
| Mockingboard A | `mockingboard` | Two AY-3-8913 sound chips, the first for the left loudspeaker and the second for the right one, each behind a 6522. The sockets for speech chips are empty. |
| AppleMouse II | `mouse`, usually slot 4 | A 6821 and the small processor of the mouse. It needs its ROM 342-0270-C, `342-0270-C.bin` (2,048 bytes, MD5 `22563ab338024dac7b03510371d49c57`). The program inside the small processor has not been read: RetroCore gives the answers that this ROM and Apple's manual expect. |
| TimeMaster II H.O. | `clock` | A clock behind a 6821, with interrupts 1,024 times a second and every second, minute or hour. ProDOS finds it by itself. It starts with the time of the computer it runs on and cannot be set. It needs its ROM, `TimeMaster II H.O. rev 5.bin` (4,096 bytes, MD5 `56cc526ebb3c33142c401a581afa622e`). |
| Super Serial Card | `ssc`, slots 1 and 2 | A 6551 with a printer, a terminal, a modem or the shared serial server on its cable (options `serial1` and `serial2`). It needs its ROM 341-0065-A, `3410065A.BIN` (2,048 bytes, MD5 `67c0d61ab0911183faf05270f881a97e`). |
| Videoterm | `videoterm`, slot 3, not on a //e | 80 columns by 24 rows from a 6845 with 2 KB of its own RAM, shown through the Soft Video Switch (annunciator 0). It needs `Videx Videoterm ROM 2.4.bin` (1,024 bytes, MD5 `acdb3732b38ddaee5ad357e08eea7676`) and `Videx Videoterm Character ROM Normal.bin` (2,048 bytes, MD5 `b90cd5032ad234308dbf5d7e89199ba5`); `Videx Videoterm Character ROM Inverse.bin` (MD5 `b7c6e5fde8dfa265c547b9139392aa43`) is the second character set. |
| SoftCard | `softcard`, on a //e not slot 3 | A Z80 at 2.04 MHz for CP/M. A write to the page `$Cn00` of its slot stops the 6502 and starts the Z80; the next one, by the Z80, goes back. Both use the same memory and slots, but the Z80 sees them moved: its `0000` is `$1000`, `B000`-`DFFF` is `$D000`-`$FFFF`, `E000` is `$C000` and `F000` is `$0000`. The debugger lists it as the processor `z80`; a `phys:` address is that of the 6502. |
| Apple II SCSI Card | `scsi`, slot 7 | An NCR 5380 with 8 KB of RAM and up to seven hard disks, the drives `scsi` 0 to 6 of the machine. ProDOS starts from the first one. It needs its ROM 341-0437-A, `341-0437-A.bin` (16,384 bytes, MD5 `d260e5ea815f73c8b15155fa2ffb97c3`). |

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\AppleII\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).

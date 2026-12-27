# Tandberg TDV 2200/9 S (ND-320) with the TD720 graphics board: hardware facts

What the emulated machine is built from. Every line says where it comes from:

- **READ** - read in the ROM bytes or the Ghidra listing for this document, with the address.
- **PEER** - read in Ghidra by another session (retroterm-ibm), not yet read again here.
  Its notes are kept outside the repository, in the folder beside the ROM dumps
  (`TDV-2200-9S-ROMs/README.md`).
- **OPEN** - not known. Nothing is built on it until it is read, measured or photographed.

Started 2026-12-05.

## The two computers

| | Main board | Graphics board ("TD720") |
|---|---|---|
| Processor | Intel 8085 (READ: no Z80-only opcode in U93/U32; reset `F3 C3 E8 01` as on the 2215) | Zilog Z80 (READ: `LDIR` in the reset code at 0E8C, `RETN` at 0D5C) |
| Firmware | U93 965090-24 (16 KB) at 0000, U32 965094-24 (8 KB) at 8000 | U61 067141 (8 KB) at 0000, U53 067142 (8 KB) at 2000 |
| Work RAM | 5800-5FFF (READ: stack 5FFF at 0213, work bytes 5953, 5E1A, 5F00-5F36) | E000-FFFF (READ: reset clears it at 0E98-0EA3) |
| Label check | - | READ: byte sum of U61 = 92AF, of U53 = 229C, the numbers on the labels |

ROM dumps: Tandberg archive folder `TDV-2200S Base Unit TDV-2200-9S` (GitHub Supermagnum/Tandberg).
MD5: U93 `6f4961cbcd83e53a961bfc311e66f3a5`, U32 `9552fe2a7a18acb3c70233cae73d9e99`,
U61 `fdf91cda6786736df0c918ff8a9f84ee`, U53 `19a82d17491d8d94eb8b6ae834ac943c`,
U27 `258ea6e326013cced61fec35b3b65f8d`, U63 `1c46e32bf277cc0fa5d95367b49580d4`,
U55 `da55c95b991b2360f144ed4d3f61df85` and U67 `0b8e329b195fbe6c978d8f2dff9586f3` (READ: both
the same as the TDV 2215's chips).

## Main board

### It is a close relative of the TDV 2215 board

READ, reset code side by side (9 S at 01E8, 2215 at 01E9):

| | port 50 | port 60 | 30 | 31 | 32 | 33 | 34 | 35 | 36 |
|---|---|---|---|---|---|---|---|---|---|
| TDV 2215 | 48 | DF | 6F | 6F | 6D | 18 | 49 | 20 | 18 |
| TDV 2200/9 S | 08 | DF | 71 | 7F | 6D | 18 | 51 | 28 | 18 |

Same ports, same order, same control latches at 50h / 60h / 70h (the 2215 has them too; the
peer notes say otherwise and are wrong on this point). Port 50 bit 2 maps the set-up store over
6000-63FF (PEER), which is the 2215's NVSEL bit in the same place.

READ, every port the main board touches more than once: 00-03 Z80 SIO, 10/11 keyboard MC6850,
18/19 printer MC6850, 20-23 8253, 30-36 / 39 / 3A / 3C-3E TMS9927, 50, 60, 70, and 80 / 90 for the
graphics board (U32 96D0-96FF only). Same set as the 2215 plus 80/90.

### Video timer (TMS9927), READ with the formulas of `Tms9927.cs`

| | 2215 | 9 S |
|---|---|---|
| Characters per line (total) | 112 | 114 |
| Scan lines per frame | 402 | 418 |
| Rows x scans per row | 25 x 14 | 25 x 14 |
| Characters per row | 80 | 80 |
| Frame rate at the 2215's 2.2512 MHz character clock | 50.0 Hz | 47.2 Hz |

OPEN: the 9 S character clock. At the 2215's crystal the 9 S frame is 47.2 Hz, so either its
crystal differs or it really runs slower.

### Memory map PROM U27 (965190), READ

Decoded as on the 2215 (A11-A15 on PROM A0-A4, C0/C1 on A5/A6, A7 = interrupts enabled). Normal
running (A7 = 1), same for all four C0/C1 values; output = select (bits 0-2), bit 3 = internal bus:

| Address | Output | Select | What is there |
|---|---|---|---|
| 0000-3FFF | 8 | 0 | U93 |
| 4000-57FF | 9 | 1 | OPEN: the firmware has no code reference to it |
| 5800-5FFF | F | 7 | RAM (the firmware's stack and work area); on the 2215 select 7 is "none", so the select-to-chip wiring differs here |
| 6000-7FFF | 6 | 6 | screen RAM / set-up store window, as on the 2215 |
| 8000-9FFF | A | 2 | U32 (the firmware jumps to 8000 at 23D5) |
| A000-BFFF | B | 3 | OPEN, no code reference found |
| C000-DFFF | C | 4 | OPEN; the start-up ROM check at 0271 looks at C000 |
| E000-FFFF | D | 5 | OPEN, no code reference found |

With A7 = 0 the rows 8000-DFFF give 0 and E000-FFFF follow C0/C1 (A, B, C, D).

### Interrupt vectors, READ

0000-003F of U93 against U31 of the 2215: the same entries in the same places (RST 1, 2, 3, 4,
4.5 TRAP, 5, 5.5, 6, 6.5, 7, 7.5), only the handler addresses differ. So the interrupt wiring is
the 2215's: RST 7.5 = VSYNC, RST 5.5 = keyboard ACIA, INTR with RST 5 = SIO, RST 6 = printer.
Confirmed by running: the emulated 9 S boots, leaves its frame wait and runs its host line on
that wiring (tests in `RetroCore.Machines.TDV2200`).

### The shared INTR line and the SIO acknowledge, MEASURED 2026-12-10

SIOINT and PRINT share the 8085's INTR ("Either one of the signals SIOINT or PRINT will generate
an interrupt request (INTR) to the CPU which will respond with an INTA when ready", mainboard
description, Interrupt Logic). The SIO marks a request "under service" when it is acknowledged
(the INTA cycle), and raises nothing more until the firmware ends that service with WR0 Return
From Interrupt. So the acknowledge must happen when the CPU TAKES the RST 5, not when the chip
asks. The emulation acknowledged on the ask until 2026-12-10, and live NOTIS-BG drawing hung the
terminal: a receive request raised while a transmit request still waited was acknowledged too,
the firmware ended one service, and the transmit request stayed under service for ever. Signs:
SIO channel A RR0 = 7E (transmit empty, interrupt waiting), the transmit flag at 5D51 = 01 for
ever (the send routine at 0C53 waits for the transmit interrupt), nothing more sent or read.
Fixed in `TdvTerminalMachine.cs`; test
`Tdv2200HostLineTests.HostByteDuringAWaitingTransmitInterrupt_KeysStillGoToTheHost`. Which of
SIOINT and PRINT wins when both wait is "under software control" on the real board and not known
(BUGS.md); the emulation serves the SIO first.

### Power-on self test, READ (065F-0702) and run

Same order as the 2215: RAM test 5800-5FF0 (065F), screen and attribute RAM (0777), host line
loopback, keyboard, then the set-up store walks (06DC RAM records, 069B ROM sum).

**The test table records are two bytes on the 9 S** (0751-0776), not one as on the 2215:

- 50h and 5Fh must be 80h, else error 1Ah (0740, 06E0).
- Records sit at (51,52), (53,54) ... (5D,5E). First byte: bits 7-6 the type (10 = add to the ROM
  sum, 01 = RAM test), bits 4-0 the length in KB. Second byte: the start address's high byte.
- The ROM sum must be AAh at 06B6, else error 19h. U93 (0000-3FFF) sums to F5h, U32
  (8000-9FFF) to B5h: AAh together.
- The emulator's factory table is `80 | 90 00 | 88 80 | 00 ... | 80` (U93 then U32). Built from
  the rule above; the real terminal's table has not been read. Run: A = AAh at 06B6, no error.

**The attribute RAM is 8 bits wide on the 9 S, 4 on the 2215** (READ, then run). The screen test
at 0777 writes a counter to the attribute register (port 70) and to each character cell, then
reads each cell back and compares port 70 with the character. The 2215's copy of the test masks
both sides with `ANI 0Fh` (U31 0C20 / 0C28); the 9 S compares the whole byte (U93 07A4). With a
4-bit register the emulated 9 S stops with ERROR NO.:11 (the error at 07C5); with 8 bits it
passes. OPEN: what the upper four bits drive (U55 is the same 512 x 4 PROM with four attribute
address lines, so they do not reach it).

**Start-up signatures** (0256-027A): before the self test the firmware looks at 2100 and C000
for two bytes that add up to 100h and jumps past them when found. U93 has `80 80` at 2100. An
empty select 4 (C000) does not match whether it reads 00 or FF, so the emulator leaves it empty.

### Set-up parameter bytes, READ

Unpacked at 10D3 through the mask table at 0999: `E8 E8 E8 FF F8 AF 80 80 80 80 80`, byte for
byte the 2215's table at 0AA0. Same eleven parameter bytes, same bit fields. The set-up store is
read a nibble pair at a time with port 50 bit 2 set (1018-1046), the 2215's NVSEL.

### Set-up screen, run

MODE twice (on the 4580: Ctrl + HJELP, control code F8) opens the set-up screen. Its header is
U93's strings `TDV 2200/9 S` (2422) and `Rev. Lev. 24  / ` (2431).

### Character generator

U63 965115 is a 27128 (16 KB); the 2215's is a 2732 (4 KB). READ: its first 4 KB has the 2215's
layout (16 bytes a character, `A` at 410h drawn the same as the 2215's); the second 4 KB holds
accented letters (at 1410h an `A` with an accent above). No 4 KB slice equals the 2215's chip.
OPEN: which lines choose the page (character sets chosen by `ESC A`-`L`, PEER; perhaps the upper
attribute bits).

### Keyboard 4580 (layout 965313), READ

ROM 965313 (2716). Key tables at 600 (flags), 680 (normal), 700 (shifted), 780 (control), 128
entries each. The key routine (ProccessKey .. ActuateCtrlKey in the listing beside the dump):

- Ctrl: the key counts only with flag bit 3; with bit 4 too it sends FFh first, then the control
  code (that is the 4580's `FF 86` for Ctrl+1).
- Shift: flag bit 1 sends the shifted code; bit 2 sends it with Shift only, not with a lock.
- Neither: flag bit 0 sends the normal code.
- Operation 16 (command 2Fh) sends ROM bytes 680-682 then 780-782 (routine L03C3): `531300`. The
  2215's keyboard ROM 961299 holds `129903` at the same places.
- Command set and replies are the 4076's (jump table at DoKeyboardAction); command 30h sets port
  2 bit 2 (2200 S only, L03A1). OPEN: what that bit does.
- The codes in the tables are codes by key POSITION, not characters: B10 (keycap "- _") sends
  2F/3F, the codes of the US "/" key; C11 (Æ) sends 3A/2A. The main board firmware turns them into
  characters by set-up switch Terminal Nationality (user guide note 4: the switch "decides which
  keyboard interpretation and character generator set are used"). MEASURED on the 9 S firmware,
  Nationality Norwegian (2026-12-06): every typewriter key sent the character on its legend, the
  Norwegian letters as 7-bit Norwegian codes (æ ø å = 7B 7C 7D, Æ Ø Å = 5B 5C 5D). OPEN: where
  the firmware's translation lives (no table of it in U93, U32 or the keyboard ROM, searched
  both directions).
- What the terminal sends to the host for the editing keys. MEASURED on the 9 S firmware
  (2026-12-06), each key's own ROM code fed in, host-line bytes read back:

  | Key | Keyboard code | Mode Off | Mode Off + Shift | Mode On | Mode On + Shift |
  |---|---|---|---|---|---|
  | E14 DEL | - | 7F | 7F | 7F | 7F |
  | B47 left arrow | - | 08 | 08 | 08 | 08 |
  | right / up / down / home | - | 18 / 1C / 0B / 1D | same | same | same |
  | E13 NewParagraph | EE / FE | 08 | 08 | ESC [ 8 6 _ | ESC [ 8 7 _ |
  | F47 TAB+ TAB- | 87 / D3 | 09 | 09 | ESC [ 1 6 _ | ESC [ 1 7 _ |
  | A49 tab right | 99 / 86 | 09 | 09 | ESC [ 4 0 _ | ESC [ 4 1 _ |
  | G9 MERK | BD / 80 | 0E | 0E | - | - |
  | G10 FELT | BC / 81 | 02 | 02 | - | - |
  | G53 HJELP [MODE] | CB / B7, Ctrl F8 | nothing (local) | nothing | - | - |

  "Mode" is the set-up switch Extended Control Mode. With Ctrl, F47, A49, E13, G9 and G10 send
  nothing: their control-table entry is 00. The user guide's table of extended codes is wrong
  as scanned: it prints `ESC X` for `ESC [`, 86/87 for F47 and 66/87 for E13.

### Extended Control Mode

- A set-up switch: Function Switches, row "Extended Control Mode", On / Off. MEASURED: switched
  on through the set-up menu in the emulated 9 S, the function keys change to ESC [ nn _ codes.
- User guide notes 2) under the Function Switches table: it must agree with "Graphic Rendition
  Mode" (SGR goes with On, Attr. with Off), and programs such as NOTIS-WP switch the terminal to
  SGR / On themselves and do not switch it back when they exit.
- From the host (MEASURED, see the tables below): CSI 66 l turns it off; ESC Q turns it on, with
  Graphic Rendition SGR and with the factory Attr. setting alike (MEASURED 2026-12-07 by the spec
  generator, see "Measured by the spec generator" below).
  ~~ESC Q turns it on when Graphic Rendition is SGR, but not with the factory Attr. setting.~~
  (earlier hand measurement, wrong)

#### When it is On and when Off (user guide, read 2026-12-07)

Source: TDV 2200/9 user guide (ND), section 6.5 note 2, chapter 7 intro, chapter 9 intro.

- The two switches go as a pair: Graphic Rendition SGR with Extended Control On is the 9 S's own
  full mode (CSI sequences, SGR attributes, function keys send ESC [ nn _). Attr. with Off makes
  the terminal "TDV 2115 compatible" (the older terminal): function keys send single control
  bytes and ESC [ is not a sequence.
- On: "Application systems (NOTIS-WP,... etc) designed to take advantage of many of the TDV
  2200/9 S features automatically set the terminal to 'SGR On' state." The host cannot read the
  switches back, so the terminal stays On after such a program exits.
- Off: "When running earlier written software, it may therefore be necessary to check that the
  terminal is in 'Attr. Off' state."
- Chapter 7: control codes 00-1F from the function keys need the switch Off; with Ctrl in the
  typewriter area they work in both states. Chapter 9: the CSI function-key codes need it On.
- The guide's OCR prints the CSI codes as 1B 58 (ESC X); the firmware sends 1B 5B (ESC [),
  measured above.
- PED and LED at SINTRAN terminal type 93 send CSI cursor addressing (ESC[001;001H) from their
  first screen (seen in the nd-120 test's captured PED start-up), so they need the mode On.
  Whether PED switches the terminal On itself (ESC Q) is not checked yet.

Owner's decision, 2026-12-07: the 2115-compatible Off state is ancient; every TDV 2200 emulator
(RetroCore, RetroTerm, ndterm/ndtermx, the nd-120 FPGA terminal) defaults to Graphic Rendition SGR
with Extended Control On. The real terminal's factory set-up is Off; in RetroCore that is changed
in the set-up memory the emulator starts from, never by patching the firmware.

### Every key's host bytes, both modes (MEASURED 2026-12-06)

Each 4580 key's own ROM code fed to the 9 S firmware, Nationality Norwegian, waiting until the
line is quiet. "no code" = the key has no code in that state (control-table entry 00 or flag
bit not set); "nothing" = the key has a code but the terminal sends nothing for it. Typewriter
keys, the arrows, Home, DEL, ESC and the numeric pad are the same in both modes and send the
character on their legend; they are left out except the ones below.

  | Key | Legend | Off | Off+Shift | Off+Ctrl | On | On+Shift | On+Ctrl | Note |
  |---|---|---|---|---|---|---|---|---|
  | A50 | --- | no code | 09 | no code | no code | ESC [ 41 _ | no code |  |
  | A49 | TABRight | 09 | 09 | no code | ESC [ 40 _ | ESC [ 41 _ | no code |  |
  | A48 | Down | 0B | 0B | 0B | 0B | 0B | 0B |  |
  | A47 | TABLeft | 15 | 15 | no code | ESC [ 38 _ | ESC [ 39 _ | no code |  |
  | C49 | FieldRight | 17 | 17 | no code | ESC [ 36 _ | ESC [ 37 _ | no code |  |
  | D48 | ANGRE | 15 | 15 | no code | ESC [ 30 _ | ESC [ 31 _ | no code |  |
  | E48 | JUST | 12 | 12 | no code | ESC [ 24 _ | ESC [ 25 _ | no code |  |
  | B49 | Right | 18 | 18 | 18 | 18 | 18 | 18 |  |
  | G50 | --- | 0E | 0E | no code | ESC [ 01 _ | ESC [ 01 _ | no code |  |
  | E50 | --- | 01 | 01 | no code | ESC [ 05 _ | ESC [ 05 _ | no code |  |
  | C50 | --- | nothing | nothing | no code | ESC [ 09 _ | ESC [ 09 _ | no code |  |
  | C54 | - (np) | 2D | 2D | no code | 2D | 2D | no code |  |
  | B53 | 3 (np) | 33 | 33 | no code | 33 | 33 | no code |  |
  | C53 | 6 (np) | 36 | 36 | no code | 36 | 36 | no code |  |
  | B52 | 2 (np) | 32 | 32 | no code | 32 | 32 | no code |  |
  | B51 | 1 (np) | 31 | 31 | no code | 31 | 31 | no code |  |
  | B50 | --- | 15 | 15 | no code | ESC [ 39 _ | ESC [ 39 _ | no code |  |
  | C51 | 4 (np) | 34 | 34 | no code | 34 | 34 | no code |  |
  | D54 | SP (np) | 20 | 20 | no code | 20 | 20 | no code |  |
  | D51 | 7 (np) | 37 | 37 | no code | 37 | 37 | no code |  |
  | E52 | F6 | 30 30 | 30 30 | no code | ESC [ 62 _ | ESC [ 63 _ | no code |  |
  | C52 | 5 (np) | 35 | 35 | no code | 35 | 35 | no code |  |
  | E53 | F7 | 3D | 3D | no code | ESC [ 64 _ | ESC [ 65 _ | no code |  |
  | E54 | F8 | 2B | 2B | no code | ESC [ 66 _ | ESC [ 67 _ | no code |  |
  | D52 | 8 (np) | 38 | 38 | no code | 38 | 38 | no code |  |
  | E51 | F5 | 30 30 30 | 30 30 30 | no code | ESC [ 60 _ | ESC [ 61 _ | no code |  |
  | D53 | 9 (np) | 39 | 39 | no code | 39 | 39 | no code |  |
  | F50 | --- | 1E | 1E | no code | ESC [ 50 _ | ESC [ 51 _ | no code |  |
  | F49 | /aaa aaa | 14 | 14 | no code | ESC [ 20 _ | ESC [ 21 _ | no code |  |
  | F53 | F3 [SO] | 1B | 1B | nothing | ESC [ 55 _ | ESC [ 56 _ | ESC [ 57 _ |  |
  | F52 | F2 [SI] | 1F | 1F | nothing | ESC [ 52 _ | ESC [ 53 _ | ESC [ 54 _ |  |
  | F51 | F1 | 1E | 1E | no code | ESC [ 50 _ | ESC [ 51 _ | no code |  |
  | F54 | F4 [CLEAR] | nothing | nothing | nothing | ESC [ 58 _ | ESC [ 59 _ | nothing |  |
  | D49 | RollDown RollRight | 05 | 05 | no code | ESC [ 32 _ | ESC [ 33 _ | no code |  |
  | F48 | (... ...) | 11 | 11 | no code | ESC [ 18 _ | ESC [ 19 _ | no code |  |
  | G52 | SKRIV [START PRINT] | nothing | nothing | nothing | ESC [ 44 _ | ESC [ 45 _ | nothing | mode Off: KOPI (G48) sends 10, late; SKRIV sends nothing (measured one key at a time) |
  | G48 | KOPI | 10 (late) | not measured alone | no code | ESC [ 12 _ | ESC [ 13 _ | no code | mode Off: KOPI (G48) sends 10, late; SKRIV sends nothing (measured one key at a time) |
  | F47 | TAB+ TAB- | 09 | 09 | no code | ESC [ 16 _ | ESC [ 17 _ | no code | mode Off: 09 (the 10 10 seen at this key arrived late from KOPI, G48) |
  | E49 | <> >< | 13 | 13 | no code | ESC [ 26 _ | ESC [ 27 _ | no code |  |
  | G49 | FLYTT | 19 | 19 | no code | ESC [ 14 _ | ESC [ 15 _ | no code |  |
  | G51 | FUNK [STOP PRINT] | 16 | 16 | nothing | ESC [ 42 _ | ESC [ 43 _ | nothing |  |
  | A51 | 0 (np) | 30 | 30 | no code | 30 | 30 | no code |  |
  | B48 | Home | 1D | 1D | 1D | 1D | 1D | 1D |  |
  | B47 | Left | 08 | 08 | 08 | 08 | 08 | 08 |  |
  | B54 | ENTER (np) | 0D | 0D | no code | 0D | 0D | no code |  |
  | C48 | Up | 1C | 1C | 1C | 1C | 1C | 1C |  |
  | C47 | FieldLeft | 0C | 0C | no code | ESC [ 34 _ | ESC [ 35 _ | no code |  |
  | C99 | Squiggle | 05 | 05 | no code | ESC [ 84 _ | ESC [ 85 _ | no code |  |
  | D50 | --- | 03 | 03 | no code | ESC [ 07 _ | ESC [ 07 _ | no code |  |
  | D47 | RollUp RollLeft | 06 | 06 | no code | ESC [ 28 _ | ESC [ 29 _ | no code |  |
  | D99 | EKSP INNS | 07 | 07 | no code | ESC [ 82 _ | ESC [ 83 _ | no code |  |
  | A53 | . (np) | 2E | 2E | no code | 2E | 2E | no code |  |
  | E47 | << >> | 1A | 1A | no code | ESC [ 22 _ | ESC [ 23 _ | no code |  |
  | E14 | Del | 7F | 7F | 7F | 7F | 7F | 7F |  |
  | E13 | NewParagraph | 08 | 08 | no code | ESC [ 86 _ | ESC [ 87 _ | no code |  |
  | G0 | ESC | 1B | 1B | no code | 1B | 1B | no code |  |
  | G1 | P1 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G2 | P2 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G3 | P3 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G4 | P4 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G5 | P5 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G6 | P6 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G7 | P7 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G8 | P8 | nothing | nothing | no code | nothing | nothing | no code | programmable, empty after power-on |
  | G9 | MERK | 0E | 0E | no code | ESC [ 00 _ | ESC [ 01 _ | no code |  |
  | G10 | FELT | 02 | 02 | no code | ESC [ 02 _ | ESC [ 03 _ | no code |  |
  | G47 | STRYK | 04 | 04 | no code | ESC [ 10 _ | ESC [ 11 _ | no code |  |
  | G13 | ORD | nothing | nothing | no code | ESC [ 08 _ | ESC [ 09 _ | no code |  |
  | G12 | SETN | 03 | 03 | no code | ESC [ 06 _ | ESC [ 07 _ | no code |  |
  | G11 | AVSN | 01 | 01 | no code | ESC [ 04 _ | ESC [ 05 _ | no code |  |

### More keys, Extended Control Off, one key per boot (MEASURED 2026-12-06)

- Ctrl+Shift is the same as Ctrl on every key: the keyboard ROM tests Ctrl first (ProccessKey,
  `jb0 ProcessKeyWithCTRL` before the Shift test) and sends the same code for both.
- G0 ESC: 1B alone and with Shift; nothing with Ctrl.
- G13 ORD, G52 SKRIV, G54 SLUTT, F54 F4 [CLEAR]: no host bytes alone, with Shift or with Ctrl.
  SLUTT is BREAK: a line break condition would not show as a byte (not checked). F4 erased
  nothing visible.
- G48 KOPI: 10, arriving late.
- G53 HJELP: nothing to the host and no visible change alone or with Shift; Ctrl+HJELP is MODE
  (twice opens the Configuration Menu).

### Keyboard line rate and key repeat (READ in the ROMs 2026-12-07)

- Terminal side: U93 0936 `3E 92 D3 10` writes 92h to the keyboard MC6850 (port 10h): divide by
  64, 8 data bits, 2 stop bits. The 2215 does the same (U31 0834). On the 153.6 kHz clock of the
  1980 drawings: 2400 bit/s from the keyboard; the other direction uses a 38.4 kHz clock: 600 bit/s.
- Keyboard side (965313 asm): the timer interrupt (reload FB) sends one bit per tick and receives
  one bit per four ticks; Main scans one column per tick; a scan is 16 columns plus the special-key
  column = 17 ticks. Ten bits per byte (r5 = 0Ah, line 520).
- Repeat: r5 = 71h (113) when a key is sent, counted down once a scan; at zero the key is sent
  again and r5 = 07h. So 113 x 17 = 1921 bit times (0.80 s at 2400 bit/s) to the first repeat, then
  7 x 17 = 119 bit times (50 ms). No repeat for Ctrl keys, for a Shift-only key sent with Shift, or
  for keys whose flag byte has bit 5. Terminal command 28h = repeat on, 29h = repeat off; repeat is
  on at power-on (RAM cleared).
- Implied keyboard crystal: 2400 crystal periods per tick x 2400 ticks/s = 5.76 MHz (the 1980
  keyboard drawing shows 5.76 MHz; the 4580's own crystal not seen).

### Control codes from the host (MEASURED 2026-12-06, factory set-up)

Sent on the host line to the 9 S firmware with the factory set-up (Extended Control Mode Off,
Graphic Rendition Mode Attr.), then the character and attribute RAM read back. A marker
character after each code shows where the cursor went.

| Bytes | What the terminal did |
|---|---|
| 0C FF | Picture rolls UP one line, cursor stays where it was. |
| 17 ETB | Picture rolls DOWN one line, cursor stays. |
| 0B VT on the bottom row | Nothing: no roll, cursor stays on row 24. |
| 1C FS on the top row | Nothing: cursor stays on row 0. |
| 04 EOT | Erases the line and moves the cursor to column 0. |
| 19 EM | Erases the page and moves the cursor home. |
| 10 DLE row col, out of range (row 1F or column 60) | The whole command is ignored; the cursor stays. |
| Character in column 79, then another | The second one overwrites column 79 (End of Line Wrap = Stop). |
| 09 HT, factory set-up | Cursor does not move. Reason (read 2026-12-09, U93 2551): HT does nothing while 5F22 = 0 (Extended Control off). ~~no tab stops set at power-on~~ (wrong reason) |
| 7F DEL | Ignored. |
| 02 STX, 03 ETX | Nothing written to the screen (their video effect not checked here). |
| ESC then a character, mode Off | ESC is not acted on. `ESC [` is stored as ONE cell, character 02 with attribute 40, and the rest is printed (so `ESC [ 2 J` shows 02, "2", "J"). `ESC ^` stores 36/40, `ESC \` 03/40, `ESC #` 00/40; ESC before A-L, 1-9, c, H, O is dropped and the letter printed. |
| ESC Q, mode Off | Turns Extended Control on: a following `ESC [ A` moves the cursor up and `ESC [ C` moves it right (MEASURED 2026-12-07 by the spec generator). ~~Does NOT turn Extended Control on: a following `ESC [ A` is still printed.~~ (earlier hand measurement, wrong) |
| 0E SO, a character, 0F SI | The character is not printed; one cell holds 11 with attribute F and the text after it takes attribute 1 (GUESS: the Attr. mode `SO Y SI` attribute command; not decoded yet). |
| C1 (bit 7 set) | Same as SO: a cell 11/F, then attribute 1 (GUESS: 8-bit attribute; not decoded yet). |

### Sequences with Graphic Rendition SGR and Extended Control On (MEASURED 2026-12-06)

Same method, after setting those two switches in the set-up menu. The single-byte codes above
behave the same here, except where noted. Attribute values are the display's 4-bit attribute
(1 inverse, 2 low intensity, 4 underline, 8 blink, E double width, F invisible) plus the upper
bits 40/80/C0.

| Bytes | What the terminal did |
|---|---|
| 0E SO / 0F SI | Ignored: `41 0E 42 0F 43` shows A B C. |
| C1 (bit 7 set) | Shown as 41 "A": bit 7 is dropped. |
| 09 HT | `0D 09 41 09 42`: A lands in column 1, B in column 3 (raw result; the tab rack under this set-up still to be explained). |
| CSI 2 m / 8 m | Attribute 2 (low intensity) / F (invisible). |
| CSI 4 m / 5 m / 7 m | Attribute 4 (underline) / 8 (blink) / 1 (inverse). |
| CSI 1 m, CSI 50 m | No attribute. |
| CSI 2 @ | Inserts 2 blanks at the cursor, the rest moves right. |
| CSI P | Deletes the character at the cursor, the rest moves left. |
| CSI L / CSI M | Inserts / deletes a line at the cursor row. |
| CSI 3 X | Erases 3 characters from the cursor. |
| CSI Z | From column 20 the cursor goes to column 19 (raw result, see HT). |
| ESC # 6 | The whole row gets attribute E (double width); characters land in every second column. |
| ESC A .. ESC L, then "a" | Character set by upper attribute bits: A..D give 41/81/C1/01 with 40, E..H with 80, I..L with C0. |
| ESC 1 .. ESC 9 | Ignored; the following character is printed normally. |
| ESC O then a character | `ESC O a b`: the a is stored as character 11 with attribute 00; the b is normal (MEASURED 2026-12-07 by the spec generator). ~~The one character is stored as 80 (single shift); the next is normal.~~ (earlier hand measurement, wrong) |
| ESC ^ H I ESC \ | Privacy message: "HI" appears on row 24 and the terminal takes no more host text until it is cleared by the operator. |
| ESC H at column 20, then CR HT A | ESC H stores a visible tab-stop mark in the cell (AD with attribute 80); A then lands in column 22 (raw). |
| CSI 3 g, then CR HT A | All tab stops gone: HT goes to column 79. |
| CSI 6 n at row 3 column 7 | Replies `ESC [ 0 4 ; 0 8 R`: counted from 1, always two digits. |
| CSI x, CSI c, CSI 5 n | No reply at all. |
| 02 STX, 03 ETX, ESC c | Nothing on screen; ESC c does not reset. |
| CSI 66 l | Extended Control Mode OFF: a following ESC [ is shown as the 02 glyph again. |
| ESC Q (with Graphic Rendition SGR) | Extended Control Mode back ON: a following ESC [ C moves the cursor. ESC Q does the same with the factory Attr. setting (see above). ~~With the factory Attr. setting ESC Q did not do this (see above).~~ (earlier hand measurement, wrong) |

### Measured by the spec generator (2026-12-07)

The shared terminal spec is generated by `Tdv2200SpecTests.GenerateTheTdv2200Spec`
(src/Machines/NorskData/RetroCore.Machines.TDV2200/tests), which boots a fresh 9 S for every case. Its output is in
the RetroTermWeb repository, `spec/tdv2200/` (`host-sequences.json`, `keys.json`, `SPEC.md`).
Case ids below are from `host-sequences.json`. All 419 cells of "Every key's host bytes, both
modes" above agree with `keys.json`. What the generator showed beyond the tables above:

- DLE takes the row and the column as plain numbers, with no offset: `DLE 05 0A Z` puts the Z on
  row 5, column 10 (cases A-dle-050A, B-dle-050A). `DLE 25 2A` is out of range and ignored
  (A-dle-252A).
- State A (factory set-up): `A SO B SI C` gives A, a cell 11/F, then C with attribute 01, and the
  ~~rest of that line (columns 3-79) takes attribute 01 too~~ (wrong reading, corrected
  2026-12-07): every cell from column 3 to the end of the screen (row 24, column 79) takes
  attribute 01 - the case records 2000 cells (A-so-si). The same for `A C1 B` (A-high-C1).
- ESC Q in state A turns Extended Control on (A-esc-q-then-csi-c; and `ESC Q, ESC [ A` moves the
  cursor up, rechecked with the same generator code).
- `ESC O a b` stores the a as 11/00 and the b normally (B-esc-O-two, B-esc-4F).


## Graphics board

### Display chip: a Motorola 6845 (or compatible), READ from its use

Register select port E0, data port E1. At start-up 0E31-0E4B writes registers 0-13 from the table
at 0E55, then register 2 again from one of three values (see the next section):

| Reg | Value | 6845 meaning |
|---|---|---|
| 0 | 1E | 31 characters per line, total |
| 1 | 18 | 24 characters shown |
| 2 | 18 (then 19, 17 or 18) | horizontal sync position |
| 3 | 01 | sync widths |
| 4 | 63 | 100 rows per frame, total |
| 5 | 02 | 2 extra lines |
| 6 | 55 | 85 rows shown |
| 7 | 57 | vertical sync at row 87 |
| 8 | 00 | not interlaced |
| 9 | 03 | 4 scan lines per row |
| 10-13 | 00 | cursor off, start address 0 |

Registers 16 and 17 are read at 0DB8-0DC5: on a 6845 that is the light-pen address. Why this is
a 6845 and not a guess any more: four scan lines per row are exactly the four picture banks that
port 00 bits 0-1 choose (bank = row AND 3, PEER, checked there by hand), 24 characters x 4 bytes =
96 bytes per line (the picture memory's line length), 85 rows x 4 = 340 lines of which 336 are
drawn. Frame = 100 x 4 + 2 = 402 lines, the TDV 2215's frame. ~~OPEN: the chip's maker and the
markings (a photo answers it).~~ PHOTO (2026-12-21): Hitachi HD46505RP-2, also marked HD6845P; see
"Photo check" below.

### NMI: a time tick, READ

NMI handler 0D3E counts two 16-bit counters (F048, F04A) down to 0 and returns with `RETN`.
Routine 1BB2 waits until F048 reaches 0: a delay in NMI ticks. OPEN: what drives the NMI.

### Start-up measurement, READ (0DF3-0E2D)

1. `1BB2` with HL = 1: wait for one NMI.
2. Set F048 = 2, then count turns of the loop at 0E02-0E0A until F048 is 0 (two NMI periods).
   One turn is 16 + 4 + 4 + 7 + 6 + 12 = 49 Z80 clock cycles.
3. Count below 2104 (0838h): F2BB = 0021h, register 2 = 19h. Count 2104-2164: F2BB = 000Bh,
   register 2 = 17h. Count 2165 or more: F2BB = 0013h, register 2 = 18h.

So the board finds its place against the NMI rate and moves its picture sideways to match. This
ties the Z80 clock to the NMI rate: at a 50 Hz NMI the three cases are a Z80 below 2.577 MHz,
2.577-2.651 MHz, and 2.652 MHz or faster. OPEN: the NMI source and the Z80 crystal; one of them
fixes the other.

### Ports, READ (every IN/OUT in U61 + U53)

| Port | Dir | Use |
|---|---|---|
| 00 | out | control latch, copy in F004 (0E63). Bits 0-1 picture bank (PEER), bits 3-4 set by 0E69 (see "Graphics latch bits 3-4"), bits 5, 6, 7 set and cleared at 0D5E-0D8E |
| 20 | in | status: bit 6 a byte from the main board is waiting (0C35), bit 5 the main board can take a byte (0C54); bits 4, 2, 3 tested at 0D9C, 0DA6, 0DB3 for the second input device |
| 40 | in/out | link data (0C3D, 0C59) |
| 60 | in | second input device data (0DCA) |
| C0 | out | second input device, written at 0DAD |
| E0 / E1 | out, in/out | 6845 register select / data |

### Graphics latch bits 3-4, READ (U61, 2026-12-10)

- `0E69` takes L, shifts it left three times, keeps bits 3-4 (`AND 18h`), and puts them into
  the latch copy F004 (other bits kept, `AND E7h`), then writes port 00 (`0E63`). So bits 3-4 =
  L bits 0-1, a number 0-3.
- Three callers. Start-up `12C8-12EC`: a loop with L = 0, 1, 2, each time calling `0E69`, then
  `1329` and `1389` (what those two do is not read yet). `1304-1326`: when the byte at F0A3 is
  7, 8 or 9 it calls `0E69` with F0A3 - 7 (0, 1, 2), any other value gives 0; then jumps to 22F1.
- `1329` fills 220 entries of 16 bytes from E240 (byte 15 of entry n = n + 1, pointer in F345)
  and sets EFF0 = 1; `1389` clears 96 entries of 6 bytes from E000. Both write the SAME
  addresses on each of the three passes, after bits 3-4 were set to 0, 1 and 2. INFERRED from
  that, not proved: bits 3-4 switch which RAM answers at some or all of E000-EFFF (three tables,
  one per value). The emulator has one RAM there and ignores bits 3-4 (BUGS.md). At start-up the
  three passes write the same contents, so the difference can only show once F0A3 is 7-9.
- F0A3 is also the index into a jump table at `0F63` (`0F81`, `22D0`), so it is a mode number of
  some kind. It is set by **`ESC " 1 ; n h`** (READ 2026-12-10): `0365` compares the final
  byte with `h` and jumps to `0421`; `0421` takes the first parameter (F07F, 1-12h, else
  ignored) and jumps through the table at `0430` with entry n at 0430 + 2n (`1BA6`: index
  doubled, added to the return address of the call at `042D`), so parameter 1 goes to `046B`.
  `046B` stores the second parameter (F081) into F0A3 through the range-checked store `1BC6`
  (inline data: lowest, highest, address), once for 0-4 and once for 7-9; any other value is not
  stored. So `ESC " 1 ; 7 h`, `ESC " 1 ; 8 h` and `ESC " 1 ; 9 h` give bits 3-4 = 0, 1, 2 once
  `1304` runs (when it runs: not traced). The same table gives `ESC " 7 ; n h` = entry 7 = `045B`
  (the latch bit 5 handler above) and `ESC " 17 h` = entry 17 = `04F3`.
- What the modes select, READ (2026-12-10): `0F81` switches on F0A3 through `22D0` (table
  `0F63`: a count, the keys, then a default address and one address per key, last key first).
  Modes 0-4 go to `0F8B`, modes 7-9 to `10F3`, any other value to `1000`. `0F8B` reads three
  bytes from a ROM table at 3000 + 8 x mode into F0B7, F0B8 and F2E1. `10F3` works from a table
  in RAM at E000. INFERRED, not proved: modes 0-4 are built-in sets described in ROM, and modes
  7-9 are three sets kept in work RAM, one per bank of latch bits 3-4 - which fits the start-up
  initialising the E000 tables once per bank. The ROM table, READ (U53 offset 1000h):
  each of the five 8-byte entries is `07 06 09 0A 06 FE` and a pointer: 296E, 3028, 326E, 34B4,
  36FA, exactly 582 bytes apart = 97 entries of 6 bytes. Compared entry by entry, sets 1-4
  differ from set 0 only at `[ \ ] ^ { | } ~`, plus `$` (set 2), `@` (set 3) and `#` (set 4) -
  the ISO 646 national positions, with entry n = character 20h + n. So modes 0-4 are **five
  built-in character sets for the board's graphics text: a base set and four national
  variants** (which country each is: not decided, a guess from the changed positions would be
  a guess). The 6-byte character format is not decoded (it does not draw as a 6 x 8 bitmap; a
  stroke format is possible, not checked), nor the six leading bytes. Modes 7-9, by the same
  structure, read as three character sets kept in work RAM (INFERRED, see above). What the F0A3 values mean, and what bits 3-4 switch in
  hardware: NOT KNOWN. The old GUESS (RAM pages for fonts) is still a guess: the start-up loop over 0-2 fits
  it, but nothing read so far proves it.

### Link to the main board, READ on both sides

- Board: `0C38` waits for port 20 bit 6 and reads port 40. Before it waits, when F012 is 0, it
  sends `87h` (0C47) and sets F012: "I am ready for a byte". `0C52` waits for port 20 bit 5 and
  writes port 40. `0C5C` sends `86h` then the byte AND 7Fh. `0C77` sends `83h` then a byte.
- Main board: every routine first checks that 5953 holds `G` (47h) and does nothing otherwise.
  `96D0` returns carry clear and the byte when port 90 bit 0 is set (reads port 80), carry set
  when not. `96E2` waits for port 90 bit 1, writes port 80, then `9700` waits - with no time
  limit - for the board: bytes below 80h go to the host line (00C4, retried while it is busy),
  a byte 80h or above is dispatched through the table at 9729 (3ECA does the jump).
- So each byte sent to the board is followed by a wait for the board's answer; the board's `87h`
  ("ready") ends the wait. One byte in flight each way: two latches with a "full" flag each.
- OPEN: what port 90 reads with no board fitted, and with `G` set and no board the wait at 9700
  never ends (READ: no time limit) - the set-up byte must not be `G` without the board.

### What the main board sends to the board, READ (U93 26FA, U32 9794-97F7)

- `1Fh` when the host starts graphics mode (26FA, after the `G` check); from then on the host
  byte handler is 97A9.
- Each host byte as two bytes: `82h`, then the byte AND 7Fh (97A9). A CAN (18h) also ends
  graphics mode on the main board's side (97BF).
- `81h` + byte (9794), `86h` (97E1) and `87h` (97F2) from other routines, not yet traced.
- 5953 is set-up store byte 0Bh read raw at start-up (21CB-21D1 through 0121 to 1018). So the
  graphics link is on only when that byte is `G`.

### The board run alone, RUN (2026-12-05, `Td720GraphicsBoardTests`)

The real U61 + U53 on the emulated Z80, the test playing the main board's end of the link and
pulsing NMI every 20000 Z80 cycles (a test signal, not the hardware's):

- Start-up loads the display chip as the table says, sends `82h`, then its banner as `86h` + 
  character pairs, then `87h`. Nothing is addressed in 4000-BFFF and no port beyond the ones in
  the table above.
- `1F`, then `82 1B`, `82 22`, `82 31`, `82 37`, `82 68` (`ESC " 1 7 h`): the board answers with
  the raw bytes `TD720 FW067 V1.4 (C) Copyright Digital Engineering, Inc. 1984` and CR. Raw bytes
  (below 80h) go to the host line on the main board (9700), so this is the identify reply the
  host receives.
- A Tektronix vector from (0, 400) to (1000, 400) sets 704 dots on dot line 163, which is what the
  scales give by hand: 1024 units to 720 dots across, 780 units to 336 lines up, line counted from
  the top (09E1, 14Fh minus Y).

### Graphics latch bit 5 and STX / ETX, READ (U61, U93)

- Main-board codes 80h-8Bh are dispatched at 0CB5 through 1BA4, which keeps only the low three
  bits (AND 7): 81h and 89h set F010 = 81h, 82h and 8Ah set F010 = 82h, 86h clears port 00 bit 5
  (0CDD), 87h sets it (0CE2), the rest only answer `87h` (0CFA).
- `ESC " 7 ; n h` (0463): n = 0 sets bit 5, n = 1 clears it.
- Bit 5 is set while the board starts (0EAE) and cleared when it is ready (008E); the picture
  erase (0A5E) sets it for the time of the clear and puts it back after.
- Main board: host control code n is entry n + 1 of the table at 2473 (US lands on 26FA). STX
  (02h) goes to 24B4: send `87h` to the board, then 5E19 = 1. ETX (03h) goes to 24BA: send `86h`,
  then 5E19 = 0. The frame task (0576-0587) writes port 60 with bit 3 = (5E19 not 0).
- The main board never sends 84h/85h (the bytes at 3DA6 are a data table).
- GUESS, NOT VALIDATED: bit 5 = 1 blanks the graphics picture (it is set exactly while the
  picture would show rubbish). Port 60 bit 3 is VOF on the 2215 board drawing; whether the 9 S
  wires it the same is not known, and with it STX would switch both pictures off.

### The boards joined, RUN (2026-12-05, `Tdv2200GraphicsLinkTests`)

Two ASSUMPTIONS, chosen 2026-12-05 until the board is photographed (BUGS.md row "TDV 2200/9 S
graphics board"): the board's NMI is the main board's frame tick (the TMS9927 VSYNC edge that
also raises RST 7.5), and the Z80 runs at 4 MHz. With those:

- Option `graphics=fitted` programs set-up byte 0Bh to `G`; after reset the main board has `G`
  in 5953, and the board has loaded its display chip.
- Through the host line only: the host sends `1F 1B 22 31 37 68` and receives `TD720 FW067 V1.4
  (C) Copyright Digital Engineering, Inc. 1984`, carried board to main board to host by the two
  firmwares.
- `graphics=none` clears the byte; the board's Z80 is not run.

### Where the graphics dots sit sideways, READ and RUN (U61)

- The start-up (0DF3) picks one of three 3-byte sets at 0E4C: the first two bytes go to F2BB,
  the third to display chip register 2 (horizontal sync position). Sets: F2BB 21h with R2 19h,
  0Bh with 17h, 13h with 18h.
- The plot routine adds F2BB to every X (09EE) and F2BD to the line (09E8), so dot X is
  picture-memory column X + F2BB. RUN: in the first set a line from dot 0 to 719 fills columns
  33-752 (`Td720GraphicsBoardTests`); in the joined machine (third set) dot 0 is column 19
  (`TextAndAVector_AreBothOnTheCombinedPicture`).
- So moving the sync and moving the memory start go together: the firmware keeps the dots in
  the same place on the screen whichever set it picks. Where that place is relative to the
  text is not known (BUGS.md).
- The graphics cursor is 9 dots wide and drawn inverted into the picture memory at the current
  point (RUN).

### Light pen, READ (U61) and RUN

- `ESC " n q` sets F0A9 (0394); with it 1, ESC SUB runs the pen cross-hair at 1EB1 instead of
  the keyboard one at 1BF7 (02E4). `ESC " 5 g` also jumps there (03B8).
- Port 20 bit 4 must be low to start (0D99). While port 20 bit 2 is low (pen tip pressed) the
  firmware blinks control latch bit 6 (1F31-1F7D). When port 20 bit 3 is set it reads display
  chip registers 16/17 and port 60 (0DB0), turns them into a dot (1F93), reads twice, and
  reports when both agree: character 40h, X high/low, Y high/low, CR (1EF9-1F0F, 0741).
- Port 60, from 1F93's arithmetic only: bits 1-4 index the table at 0DD3 (a position inside
  the 32-dot character, 2-dot steps); bit 0 must equal the address's bit 0 when bit 4 is set,
  and differ when it is clear; bits 5-6 the scan line in the row; bit 7 which side of a row
  boundary. X = (address mod 24) times 32 + position - F2BB - 24; Y counts rows of 4 lines.
- RUN: clicks at (200, 100), (37, 300), (650, 12) are reported as (199, 235), (37, 35),
  (649, 323), with Y counted from the bottom.

### Host line state machine and the re-plug question (READ in the code 2026-12-07)

From the Ghidra annotation of /TDV2200-terminal (names now in the program). Read, not run.
- 5948 is the RAM byte holding the line state, not code. The machine is the table at 8477 (27 rows
  of 6 bytes, FF at 8519), stepped by 9826 and applied by 9889. Inputs: set-up Modem (5F26, set-up
  byte 7 bits 6-5: 0 Leased, 1 Dialed, 2 Inhibit; names from the firmware's own menu text at 90A9),
  CTS and DCD (5DF7 bits 5 and 3), set-up Online switch (5F12, byte 3 bit 1), the online key (key
  code FA via 83D4 to 9805), and a timer (3CA2 -> 594C -> 9813).
- States: 0 start; 1 Dialed, waiting for CTS and DCD low; 2 Dialed, timer, DTR off; 3 local;
  4 DTR+RTS on, waiting for CTS and DCD (keyboard lamp command 07); 5 online (DTR+RTS on, lamp 05);
  6 Dialed, line lost, keys dropped (DTR off, lamp 17).
- Cable pulled while online: Modem = Leased goes to state 4 and back to 5 by itself when CTS and DCD
  return - no key needed. Modem = Inhibit never leaves state 5 (Communication Mode V11 forces
  Inhibit, 872E-8737). Modem = Dialed goes to state 6, which only the online key, a change of Modem
  or Online in set-up (8724/872B -> 97F8) or a restart (216C) leaves. The Online switch does not
  decide this.
- So the measured "stuck in state 6 after re-plug" is Modem = Dialed. RetroCore's factory set-up
  byte 7 is 20h (Dialed), carried over from the 2215 and NOT read from a real 9 S.
- The 9 S unpacks set-up bytes through the table at 9200 (start-up switches to it at 2140), not
  0999 as TDV2200Machine.cs says; bytes 6-10 differ (9200: DE DB C4 D6 E8).
- Keyboard: bytes below 80h go through the Nationality table at 2BA5 (code x 16 + 5F36); with
  XON/XOFF handshake, Ctrl-S/Ctrl-Q stay in the terminal. FF C0 / FF C1 clear/set the CAPS flag
  581F. Codes 80h and up go to U32 8000 with Extended Control (5F22) On, to U93 3CC2 with it Off.
  Lamp bits 5855: bits 0-3 send keyboard commands 01-04, bits 4-7 send 11-14 (9605).
- Keyboard lamp commands (4580 ROM 965313, listing 0287-02C8): 01-08 lamp n-1 on steady, 09-10
  lamp n-9 off, 11-18 lamp n-11 blinking, 19-20 nothing; 25 all lamps out, 26 lamps 0-3 out. The
  keyboard keeps them in its RAM 0F (lit) and 0E (blink); the blink loop at 0210-022F is 2Fh ticks
  off, 5Eh on (tick rate NOT MEASURED). TdvKeyboardBase.cs now keeps them this way (2026-12-09).
- Who lights which lamp (READ in the 9 S code 2026-12-09, not run unless marked):
  - L1-L4 (lamps 0-3) belong to the host: the escape dispatch at U93 28AC -> 34A5 (table 34B0,
    index = final letter AND 1F) runs 352E for S (on, commands 01-04), 3565 for R (off) and 359C for
    T (blink); the lamp number is a parameter collected at 2884 and taken at 39F7, 9 and up refused.
    5855 keeps which are on/blinking so 9636 can send them again after a keyboard reset. The firmware
    itself also lights L1 (24E4), L2 (24F5) and L3 (2680).
  - LINE (lamp 4) and WAIT (lamp 6): the line state machine (05 online, 07 waiting, 17 Dialed line
    lost) - MEASURED in the emulator (test Lamps_ShowLineOnlineAndWaiting).
  - ERROR (lamp 7): the timer routine at U32 8B56 sends 08 when flag 5817 is set (8B2E, latched in
    581A). 5817 is set by 3CAB / 3CB2, which start-up (217E-2190) puts in the SIO handler slots
    5C26 / 5C2A / 5C2C; 0x039D calls 5C26 after reading the SIO's RR1 error bits (70h: parity,
    overrun, framing) from port 01. So ERROR = a receive error on the line. It goes out at 83DF /
    947E (command 10, and L1-L4 off at 947E).
  - CAR (lamp 5): no send of 06 / 0E / 16 found as MVI A + CALL 004C/004F/0052; NOT FOUND yet.
  - Send routines: 004C lamp on, 004F lamp off, 0052 lamp blink (A = lamp number 1-8).

### Read in the graphics ROM while annotating Ghidra (2026-12-07, code read, not run)

From the annotation of /TDV2200-graphics (names now in the Ghidra program). Each is READ in the
code; none has been run in RetroCore yet.
- ESC " 5 g runs the keyboard cross-hair (1BF7), not the light pen (1EB1): the jump at 02E8 that
  would pick 1EB1 is never taken, 02ED sets 1BF7; p1 = 4 and p1 = 5 do the same. This contradicts
  the light-pen text above. MEASURED 2026-12-09 (test Esc5g_RunsTheKeyboardCrossHair_NotThePen):
  the Z80 reaches 1BF7 and never 1EB1. The keyboard cross-hair is right; the light-pen text is wrong.
- Main-board command codes 88h-8Ch can never run: the table at 0CB8 has 13 entries but 1BA4 keeps
  3 bits of the code, so 0CE7 (move cross-hair), 0CF1 (end cross-hair) and 0CF6 (store F013) are
  unreachable and have no other reference.
- The power-on checksum of 0000-3FFF is computed and ignored (both branches go to 007C); the text
  "crc error" at 0EDB is never referenced.
- No maskable interrupts: neither ROM has EI or IM; only the NMI is used. Reset sets SP = 0000,
  every later mode switch SP = FFFF (0280).
- Scaling is x 719/1023 across and x 335/779 up (0B4A-0B9B).
- Light pen: port 00 bit 6 is pulsed once per pen press (on 10 NMI ticks, off 10 later).
- GUESS, NOT VALIDATED: port 00 bits 3-4 select one of three RAM pages - start-up writes the same
  RAM (E000 headers, E240 glyph blocks) once for each value 0, 1, 2, as if for downloaded
  character sets. RetroCore's Td720Memory has one RAM and does not model these bits; if the guess
  holds, downloaded fonts overwrite each other in the emulator.
- 1EBB writes LD (0000),A inside U61's range; whether the board decodes that write is not known.

### The set-up the emulator starts with (2026-12-07, READ and MEASURED)

Owner's decision: Graphic Rendition SGR, Extended Control Mode On, and the line must come back
online by itself after a re-plug. Done in the set-up bytes the emulator starts with
(`TDV2200Machine.FactoryParameters`), not in the firmware.

- How the bytes are unpacked (READ, U93 10D3-1121, run by hand on the table): start-up puts 9200
  into 5DFA at 2140. For each byte 0..10 the mask byte's bits from bit 6 down are walked; a set
  bit ends a field, and each field is stored right-aligned at the next address from 5F00. With
  9200 = `E8 E8 E8 FF F8 AF DE DB C4 D6 E8` the fields come out as below (only those used here).
- Byte 3 bit 1 -> 5F12 (Online switch). Byte 6 bit 3 -> 5F22 (Extended Control Mode). Byte 6
  bits 1-0 -> 5F24 (Graphic Rendition, 2 = SGR, MEASURED: the menu showed SGR with byte 6 = 0A).
  Byte 7 bits 6-5 -> 5F26 (Modem). Byte 10 bits 3-0 -> 5F36 (Nationality). These agree with the
  addresses the line state machine and the keyboard path read (sections above).
- No checksum over the parameter bytes in what was read: the unpack loop 10E0-1121 reads and
  stores them with no sum (10D3 then jumps to 20D4, not read). GUESS, NOT VALIDATED: that nothing
  else at start-up checks them (the measured boots from the new bytes show no error); only the power-on test table (50h-5Fh) is known to be checked (065F-0702).
- MEASURED (`Tdv2200DefaultSetupTests`): starting from the older set-up with Online on
  (`00 8B 10 21 80 00 00 20 10 00 00`), the firmware's own menu wrote
  `00 8B 10 21 80 00 0A 20 10 00 00` after Function Switches, Graphic Rendition SGR, Extended
  Control On, Make Switches Permanent (this is the spec generator's state B). Then Communication
  Switches, Modem stepped from Dialed to Leased (Right stops at Inhibit, Left goes to Leased) gave
  byte 7 = 00. The emulator's new default is those bytes with byte 3 left at 23h:
  `00 8B 10 23 80 00 0A 00 10 00 00 00`.
- The menu's Modem row is on page 2 (Communication Switches), screen row 7. Online is row 4.
- MEASURED: a fresh terminal (byte 3 = 21h for Online) has 5F22 = 1, 5F24 = 2, 5F26 = 0; ESC [ A
  moves the cursor up; key A49 (TABRight) sends `ESC [ 4 0 _`. Host cable closed while online:
  5948 goes to 4; opened again: back to 5 with no key, and a key reaches the host.
- The older set-up stays as option `setup=tdv2115` (`Tdv2115CompatibleParameters`). The spec
  generator's state A is now set from that explicitly, so the spec does not follow the default.
- The note above that says the 9 S unpacks through 0999: 0999 holds
  `E8 E8 E8 FF F8 AF 80 80 80 80 80` (READ); start-up uses 9200. The code comment is corrected.

## Photo check (2026-12-21)

Source: four photos of an ND320 (TDV 2200/9 S) by Frodevan, from the Terminals Wiki page
"Tandberg TDV 2200": ND320_MB_F (main board, parts side), ND320_MB_B (solder side), ND320_GFX_F,
ND320_GFX_B. Read from the parts-side photos at full size. One board each: another board may have
other makers or dates. UNREADABLE = the marking is in the photo but cannot be read. The U-numbers
are printed faintly beside each chip; U13, U17, U43, U49, U59, U63 (main board) and U23 (graphics
board) were read but are small in the photo: a second look on a real board is worth it.

### Main board

Printed on the board: "TANDBERG DATA A/S TDV2200 S MAINBOARD", order no. 965070. Hand-written:
LEV 3, week/year 5085. Etched date 48/84. Mains label: 230 V +10 % -15 %, 50 Hz, 50 W, 0.4 A.

| Position | Marking | Job (source) |
|---|---|---|
| grid B3, U-number UNREADABLE | SAB 8085A2P (Siemens) | processor (firmware) |
| grid B4, U-number UNREADABLE | EPROM labelled "965090-24 -1-" | main firmware, 0000: the firmware's U93 (label matches the facts above) |
| grid B7 | EPROM labelled "965094-24 -3-" | second firmware, 8000 (label matches; its U-number UNREADABLE) |
| grid B5-B6, B9-B12 | three empty 28-pin sockets | not known |
| crystal by the 8085 | UNREADABLE | processor clock |
| U17 | MC68A50P (Motorola) | MC6850 serial chip (firmware: keyboard 10/11, printer 18/19) |
| bottom left, grid B19 | MC68A50P | the second MC6850 |
| U13 (grid H6) | M5L8253P-5 (Mitsubishi) | 8253 timer, ports 20-23 (firmware) |
| U43 (grid H5) | GI ER3400 | EAROM, the set-up store |
| U27 | small PROM with a paper label, UNREADABLE | memory map PROM 965190 (firmware) |
| U59 (grid P4) | TMS9937NL (Texas Instruments, DB 8441, England) | video timer. MISMATCH: the firmware section above says TMS9927; the photo says TMS9937 |
| U52 and the chip below it | NEC D4016C-3, two | 2 K x 8 static RAM each |
| U63 (grid P10) | 28-pin EPROM, paper label UNREADABLE | character generator 965115 (firmware) |
| grid P8 | 20-pin PROM, paper label UNREADABLE | not known |
| U67 (grid O2) | 20-pin PROM, label UNREADABLE | a PROM (firmware lists U67) |
| X2 (grid P14) | crystal, UNREADABLE | not known. The 9 S character clock stays OPEN |
| bottom left, grid B17 | 40-pin, marking UNREADABLE | The board's I/O map by Frode van der Meeren (who owns and photographed this board), "TDV-2200/Terminal Mem IO-map.txt" in github.com/Supermagnum/Tandberg, lists a Z80-SIO at ports 00-0F; that this 40-pin chip is it is not read off the photo |
| above it, grid B16 | 24-pin, UNREADABLE | not known |
| U22, U20 | AM26LS32PC | V.11 line receivers |
| U49 | AM26LS31 (partly read) | V.11 line driver |
| MC1488P x2, MC1489P x2 | | V.24 drivers and receivers |
| SW1 | 4-way DIP switch | not known |
| logic | 74LS373, 74LS374, 74LS377 x2, 74LS273 x2, 74LS298 x3, 74LS243 x6, 74LS240 x2, 74LS175, 74LS158, 74LS157 x3, 74LS138 x2, 74LS74 x3, 74LS32 x2, 74LS393, 74LS20, 74LS10, 74LS08, 74LS02, 74LS00 x2, 74HC00, 74F374 x3, 74F08, 74F02 | glue |

Back panel: three 25-pin, three 9-pin and one 15-pin connectors.

### Graphics board

Printed: "(c) 1984 DIGITAL ENGINEERING, INC.", "RETRO-GRAPHICS", "MADE IN USA". Serial 0974.
This is version A of the board (the local sintran mirror, part 965660: version A by Digital
Engineering, version B by Tandberg).

| Position | Marking | Job (source) |
|---|---|---|
| U61 | EPROM, label "RETRO-GRAPHICS SOFTWARE 067141 92AF" | firmware, 0000. The label's 92AF is the byte sum in the facts above: CONFIRMED |
| U53 | EPROM, label "067142 229C" | firmware, 2000. 229C CONFIRMED |
| bottom left, by U53 | Z8400B1, Z80B CPU (SGS, Italy) | the Z80. A Z80B is rated for 6 MHz; the clock it runs at stays OPEN |
| U23 (top middle) | HD46505RP-2, HD6845P (Hitachi, Japan) | the 6845 display chip: answers the OPEN above |
| U16, U25, U45, U49 and two more | TMS4416-15NL (Texas Instruments) | 16 K x 4 dynamic RAM, picture memory. Six seen = 48 KB; whether there are more is NOT CHECKED |
| U33, and one by U34 | 74HCT373 | latches |
| logic | 74S153 x4, 74LS244 x2, 74LS157 x2, 74LS374 x3, 74S374, 74LS04 x3, 74LS32 x2, 74LS08, 74LS00 x2, 74LS30, 74LS74 x2, 74LS10, 74LS123 (partly read), 74166 | glue |
| crystal | not found on the parts side | OPEN |

The same I/O map lists ports 30-3F as "TMS9937/CRT5027 Display Controller", agreeing with the
photo. It names no crystals.

### Mismatches between photo and firmware facts

- Video timer: the firmware section says TMS9927; the chip is a TMS9937NL. SETTLED, no effect on
  the emulation: the TI data manual "TMS9927 and TMS9937 Single-Chip Video Timers/Controllers"
  (June 1982) gives both chips the same nine registers and the same command table (page 5, tables
  1 and 2); the TMS9937 only adds interlaced operation with an odd number of scan lines per row
  (page 1). The 9 S sets the chip up once, at U93 01F5-020F: R0 71, R1 7F, R2 6D, R3 18, R4 51,
  R5 28, R6 18 (READ). R1 7Fh has the interlace bit (TI's bit 0, the top bit; Tms9927.cs
  `Interlaced` reads bit 7) clear, so the 9937's extra mode is never used.

## Still open (each one is a work item)

1. Z80 crystal and NMI source (see the start-up measurement); ASSUMED for now (frame tick, 4 MHz).
2. How the two pictures are combined and lined up (the board's picture is 768 x 340 shown,
   720 x 336 drawn; the text is 80 x 25 cells of 14 lines).
3. The 9 S character clock (47.2 Hz at the 2215's). The main board crystals are unreadable in
   the photos (see "Photo check").
4. What selects 1, 3, 4, 5 enable on the main board (the firmware never uses 1, 3 and 5; it only
   looks for a start signature at C000 on 4).
5. U63's address wiring, and what the upper four attribute bits drive.
8. The real factory set-up contents (parameter bytes and test table).
6. The second input device (light pen through the 6845, PEER) - to be driven by mouse clicks.
7. Port 50 / 60 bits that differ from the 2215.

## Open facts answered from the firmware (2026-12-13)

Read again in Ghidra (`/TDV2200-terminal` = U93/U32, `/TDV2200-graphics` = U61/U53) on 2026-12-13.
Each answer is READ (address), RUN (test) or NOT KNOWN. What the firmware does with a bit is read;
what the bit drives on the board is only known when a drawing or a measurement says so.

| Question | Answer | Status |
|---|---|---|
| Z80 clock | The start-up loop at 0DF3-0E0C waits one NMI tick (1BB2 with HL=1), sets F048 = 2 and counts DE until the NMI handler has counted F048 to 0: two NMI periods. The loop is 49 Z80 cycles a turn (LD HL,(nn) 16, LD A,L 4, OR H 4, JR Z 7, INC DE 6, JR 12). Counts below 838h (2104) pick set 0E4C, below 2104+3Dh (2165) set 0E4F, else set 0E52. So the firmware expects about 103,000 to 106,000 cycles per two NMI periods: at a 50 Hz NMI that is 2.58 to 2.65 MHz. The firmware knows only the ratio of clock to NMI rate, so the crystal itself cannot be read from it. | READ (0DF3-0E2D); crystal NOT KNOWN |
| NMI source | The NMI vector 0066 jumps to 0D3E, which counts the words F048 and F04A down to 0 and does nothing else. Every wait (blink, pen steps, start-up) counts these ticks. What drives the NMI pin is not visible in the firmware. | READ (0066, 0D3E); source NOT KNOWN |
| How text and graphics line up | Sideways: see "Where the graphics dots sit sideways" (the firmware moves 6845 R2 and the memory start F2BB together, so the dots keep one place on the screen). Where that place is against the text cells is decided by the board wiring and the monitor mixing, not by any code. | READ (0E29-0E2D, 09EE); the offset to the text NOT KNOWN |
| Latch bit 5 (port 00) | Board code 87h -> 0CE2 -> 0D81 SET 5; 86h -> 0CDD -> 0D79 RES 5; both write F004 and OUT 00 through 0E63. `ESC " 7 ; 0 h` sets, `; 1 h` clears. What the bit does on the board (blanking is the leading guess) is not in the code. | READ; effect NOT KNOWN |
| STX / ETX | STX: 24B4 -> 97E7, only when 5953 = `G` (board fitted): 5950 := 1 and send 87h (96E2), then 0043 -> 134D sets 5E19 = 1. ETX: 24BA -> 97D7: 5950 := 0 and send 86h, then 0040 -> 1348 sets 5E19 = 0. The frame task (0576-0587) puts 5E19 into port 60 bit 3. | READ |
| Port 00 bits 3-4 | 0E69 puts L bits 0-1 into latch bits 3-4 (RLCA x 3, AND 18h). At start-up 12C0-12EC runs L = 0, 1, 2 and after each calls 1329, which writes the same RAM addresses from E240 (DCh entries, 0Fh apart) each time. Modes 7-9 (F0A3) select L = mode - 7 at 1301-131B, other modes L = 0. Writing the same addresses three times only makes sense if bits 3-4 change which RAM answers there, so a RAM bank switch fits; the size and place of the window are not settled. | READ (0E69, 12C0-12EC, 1301-1326); bank switch is the reading, not proved |
| Status port 20 bits 2-4 | Bit 4 (0D9C): 1 = return at once (no pen, 1EB1 falls back to the cross-hair). Bit 2 (0DA3): 0 = pen switch pressed; the pen loop 1F31-1F7D waits 10 ticks after the press, sets latch bit 6 (0D89), waits 10 more, clears it (0D91), and clears it at once when the switch is let go. Bit 3 (0DB0): 1 = read 6845 R16 and R17 (light pen address) into F00E/F00D and port 60 into F00F. Bit 6 = byte from the main board waiting (0C33, 0C93), bit 5 = may send (0C52). | READ |
| Port 60 (graphics board) | Read once, at 0DCA, right after 6845 R16/R17, into F00F, then 1F93. A finer pen position within the character is the leading reading. | READ (0DCA); meaning NOT KNOWN |
| Port C0 (graphics board) | Written only at 0DAD, called only from 1F8F with A = 40h (also kept in F324), before a pen reading. Never read. | READ (1F8A-1F8F); effect NOT KNOWN |
| Latch bits 3-7 | 3-4 above; 5 above; 6 = pen sequence (0D89 / 0D91); 7: no new reading this pass (the 2026-12-09 note says set once at 0EA8). | READ for 3-6; 7 not re-read |
| Main-board selects 1, 3, 4, 5 | No change from "Research notes 2026-12-09": the start-up check at 025C/0271 jumps to 2102 before the C000 check, and no code uses 4000-57FF or A000-FFFF. What the selects are wired to needs the 9 S board drawing. | NOT KNOWN |
| 9 S character clock | No code times anything against the character clock; the TMS9927 values give the frame shape only. | NOT KNOWN |
| U63 pages above 4 KB, upper attribute bits | No new reading this pass; the 2026-12-09 note (bit 6 -> A12, bit 7 -> A13) is still a GUESS from what the codes draw. | NOT KNOWN |
| ESC " 5 g: cross-hair or light pen | Keyboard cross-hair. 03B6 CP 5, JP Z 02E8; at 02E8 LD HL,1EB1 does not change the flags, so JR NZ (02EB) is not taken and HL = 1BF7, the keyboard cross-hair (GIN, F072 = 4), the same routine as ESC " 4 g (03B3 -> 02ED). The light-pen routine 1EB1 is never reached this way. Not measured on a run. | READ (03AA-03B8, 02E8-02F0, 1BF7); RUN not done |
| Main-board SIO channel B (ports 02/03) | A full serial line: 09DF-0A12 resets channel B and programs WR4, WR5, WR3 and WR1 from set-up bytes 5F00-5F02, which are not on the set-up menu; it has a receive path (0327: IN 02 AND 5E1C into a queue) and a send queue (0385, 0CB2: OUT 02, idle flag 5D99). Which connector it reaches is not in the firmware. | READ (09DF-0A12, 0327, 0385, 0CB2); connector NOT KNOWN |

## Research notes 2026-12-09 (firmware read by research agents; not yet checked byte by byte)

Each line is a reading with its ROM address. None is measured on a board. The owner's direction
(2026-12-09): make the emulation work well enough and keep notes; do not chase the crystals.

Main board:
- Start-up signature: 025C calls 0271 with HL=2100, which holds `80 80` (sum 100h, carry); 0271
  then jumps to 2102 with PCHL, so the C000 check at 0262 is not reached with this firmware.
- No operand in 4000-57FF or A000-FFFF is used as an address (linear walk, 4425 code bytes; jump
  tables not followed). Only the power-on test table (set-up 51-5E) could test those ranges.
- 1980 board (961041 rev 10, TDV-392894 sheet 1): U27 IM5623 feeds U28 74LS138: CES0 U31, CES1
  U32, CES2 U33, CES3 U34 (also W10 pin 31), CES4 U35, CES5 U38, CNVD display RAM and set-up
  store. The 9 S is wired differently (select 2 is the 8 KB U32, select 7 is RAM).
- Crystal: TDV-392894 sheet 3 says 20.2752 MHz; the KiCad redraw says 20.2608 MHz. 50 Hz at the
  9 S's 114 x 418 needs a 2.3826 MHz character clock (21.443 MHz at 9 dots). Not settled.
- CPU clock 3.6864 MHz (READ in the firmware's delay loops, 2026-12-27): U93 1F0C is the 2215's loop
  (U31 06C0), 28 states a turn, and the counts are 1.5 times the 2215's: set-up memory erase 1983
  (10AB) against 1322, write 198 (10B7) against 132, a pause of 34944 (0883) against 23296. So the 9 S
  runs 1.5 times faster than the 2215's 2.4576 MHz; the 8253's 1.8432 MHz (table U93 0B2B) is half
  of it, as in the 2215. The crystal itself has not been read.
- U63 pages: attribute bit 6 -> A12, bit 7 -> A13 (GUESS from the ROM: ESC [ and ESC \ with
  Extended Control Off store 02/03 with attribute 40, and page 1 holds Æ and Ø there; ESC H
  stores AD with attribute 80, and page 2 holds the tab-stop mark there; the reverse order gives
  an accent). RetroCore TdvDisplay draws it this way since 2026-12-09.
- Factory set-up: no default table in the ROMs. "Reset to Initial" (menu text U32 9368, routine
  8D3A) swaps set-up bytes 00-0A with 3A-44 and 10-19 with 45-4E, so the initial copy lives in
  the set-up store itself. "Error in EAROM" (U32 88B3) is shown by 87D7 and stops at 87F2.

Graphics board:
- NMI handler 0D3E: counts F048 and F04A down to 0, about 197 Z80 cycles.
- Start-up timing sets (0E0D-0E26, table 0E4C): loop count below 2104 -> set 1 (F2BB 21h, R2 19h),
  2104-2164 -> set 2 (0Bh, 17h), 2165 or more -> set 3 (13h, 18h). At a 50 Hz NMI the edges are
  about 2.59 and 2.66 MHz; the emulator's 4 MHz always gives set 3. The three sets do not keep
  dot 0 at the same distance from horizontal sync (767 / 725 / 749 dots).
- 6845 table 0E55: 402 lines per frame (the 2215's frame, not the 9 S's 418).
- All other waits count NMI ticks: reply delay F0AA (03E0, 0C6E), cursor blink 20 ticks, pen
  steps 10 ticks, start-up 15 ticks after 82h (0EBB).
- Port 00: bits 0-1 picture bank; bit 2 always written 0; bits 3-4 RAM page for loadable
  character sets 7/8/9 (1301, 12C0-12EC; window inside E000-EFFF, size not settled); bit 5 see
  above; bit 6 pen sequence (1F31-1F7D); bit 7 set once at 0EA8, never cleared.
- Port 20: bit 6 byte waiting, bit 5 may send, bit 4 high = no pen (pen command falls back to the
  cross-hair at 1EB6), bit 2 low = pen switch pressed, bit 3 high = pen address ready (reads 6845
  R16/R17 and port 60).
- Port C0: written 40h once before each pen reading (0DAD); purpose not settled.
- ESC " 5 g runs the keyboard cross-hair (03AA compares F07F directly; 02E8 falls through to
  02ED). The light pen is reached only through ESC SUB when ESC " 1 q has set F0A9.
- ESC " n h uses table slot n (1BA6 doubles n onto 0430); n = 0 and n above 18 are refused.
- Checked a second time by the RetroTerm session against U61 (2026-12-09): ESC " p ; 7 h goes to
  slot 7 = 045B; p = 0 goes to 0D81 (SET 5 in F004), p = 1 to 0D79 (RES 5), both then 0E63
  (LD (F004),A; OUT (00),A). The command number comes first: ESC " 7 ; 0 h sets latch bit 5 and
  ESC " 7 ; 1 h clears it (NOTIS-BG sends 1B 22 37 3B 31 68 = ESC "7;1h before each chart, RetroTerm
  docs/spec/TDV2200/TDV2200-GRAPHIC-OPTION-TD720.md "Into the chart"). Bit 5 = 1 meaning "graphics
  picture blanked" fits reset, erase and that use, but stays a GUESS. The
  graphics cursor blink count is loaded at 0124 as 0014h (20 ticks).
- CSI handling (U93, read 2026-12-09): cursor at 5E16 column / 5E17 row, both from 1. 2442 moves
  only to row 01-19h and column 01-50h, otherwise no move and no clamping. Parser 284B-28BF stores
  parameters from 5859, 5858 = index of the last; a value over 255 drops the sequence (28A6).
  Finals 40-5F through the table at 34B0 ((final AND 1F) x 2); unknown finals go to 28B5 (nothing).
  CUP 3623 takes the LAST parameter as the column and the one before as the row, so CSI 5 H =
  row 1, column 5; a last parameter 0 homes. CUU/CUD refuse counts of 19h or more, CUF/CUB 50h or
  more (35D9, 35EE, 3601, 3611). HT (2551): nothing while 5F22 = 0; else 9E99 goes to the next
  '+' in the tab table at 5954, or column 80. 9E6F at power-on builds that table from set-up
  store bytes 10h-19h, one bit per column; CSI 3 g clears it (3A48 -> 9F08).

### National character set selection (checked byte by byte in U93, 2026-12-09)

- The national column in use is held at **5821**. The lookup reads it at 2B6F (`3A 21 58`, LDA 5821).
- At start-up, 21AF-21B4 copies the set-up Nationality byte at **5F36** into 5821 (`3A 36 5F 32 21 58`).
- **CSI n U** (handler 34F0) chooses the column from the host:
  - The parameter comes from 39EF, which turns 0 or a missing value into 1.
  - n = 20 (`FE 14`) copies 5F36 back into 5821: the set-up choice again.
  - n = 17-19 and n of 21 or more (`FE 11`, `D2 B5 28`) do nothing.
  - n = 1-16 stores n-1 in 5821 (`3D 32 21 58`).
- Column order, from retroterm-ibm and not checked here: Norwegian, Danish, Swedish, SDS, USASCII, French, German, English, FAO, Swiss, Finnish, Icelandic. Column 4 maps `[ \ ]` to page-1 2D/2E/2F, which draw the same as page-0 5B/5C/5D. Columns 12-15 are all 00.
- U63 page-1 codes 3C-3F are the Icelandic Ð Þ ð þ (from retroterm-ibm, not checked here).

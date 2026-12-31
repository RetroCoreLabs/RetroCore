# Changelog — RetroCore.Machines.TDV2200

## Unreleased

- The registers of the TD720 link and the graphics board, with its display chip, are shown with their names and bits by the Chip Inspector and the chip commands. The board has a bus of its own; its chips are in
  the terminal's list while it is fitted (2026-12-31).

### Fixed

- The graphics board's Z80 is no longer behind after a breakpoint of the 8085: it runs the time of the instruction the
  terminal stopped in when the terminal goes on.
- A break point on the graphics board's Z80 no longer hangs the program.

### Changed

- PC keys, the same in every TDV emulator (2026-12-11): Tab is tab right (A49, as Alt+T),
  Ctrl+Tab is the TAB key (F47), Backspace is DEL (E14, sends 7F), Left is the left arrow (B47, 08).
- LINE goes out when the host connection closes; CAR and WAIT light instead (test, 2026-12-12).
- Host text sent before the line has carrier is lost, as with a real modem; before, it showed as
  text with its ESC gone (Æ2;22H).
- The host line acts as a modem: when the terminal releases DTR after raising it, carrier drops,
  then CTS a step later, and both come back when DTR does. With Modem = Dialed, LOKAL (Pause)
  now brings a lost line back online; before, the terminal waited for ever.
- The 4580 keyboard's lamps are shown on the operator panel (L1-L4, LINE, CAR, WAIT, ERROR),
  driven by the terminal's own lamp commands, with a LOKAL key. LINE is lit while online, and
  WAIT while the terminal waits for the line (blinking when a Dialed line is lost).

- The keypad ENTER (B54), which the set-up menu waits for, can be pressed: the key list names its
  PC keys (keypad Enter and Alt + Enter), and both hosts now pass keypad Enter on. Before, both
  hosts turned keypad Enter into the big Enter (Carriage Return), so ENTER in set-up only beeped.

- A new terminal starts with Graphic Rendition SGR, Extended Control Mode On and Modem Leased
  (set-up bytes 6 = 0Ah and 7 = 00h, the bytes the firmware's own set-up menu writes), so it
  comes back online by itself after the host cable is plugged in again. Option `setup=tdv2115`
  gives the older set-up (Attr., Off, Dialed). A saved set-up still wins.

### Fixed

- The 8085 runs at 3.6864 MHz, the 9 S's own clock (was 2.4576 MHz, the TDV 2215's). Every delay
  loop in the 9 S firmware is 1.5 times the 2215's, as its baud table is: at 3.6864 MHz the set-up
  memory erase and write last 15.1 and 1.5 ms as in the 2215, at 2.4576 MHz they were longer than
  the ER3400 allows. The terminal could not keep up with a 19200 baud menu redraw (its input buffer
  ran full and ERROR lit).

- Text typed through `kb.queue` and the paste queue: "-" reached the host as "+", ":" as "{" and
  20 more punctuation characters were wrong. The 4580's ROM holds codes by key position, not
  characters, and the firmware turns them into characters by the Nationality switch; text input
  now presses the key whose printed legend carries the character. The on-screen keyboard shows
  those legends too, instead of the ROM codes read as characters.

### Added

- Key repeat as the 4580 does it (ROM 965313): a held key repeats after 113 scans of 17 bit times
  (about 0.8 s), then every 7 scans (about 50 ms); Ctrl keys and keys flagged "no repeat" do not
  repeat; the terminal's repeat on/off commands work. The PC's own auto-repeat is ignored.
- The keyboard line runs at 2400 bit/s, as the firmware programs it (was 9600).
- LOCK and CAPS lamps on the on-screen keyboard, lit from the keyboard's own latches.
- 4580 LOCK and CAPS, as its ROM (965313) does them. PC Caps Lock is CAPS: each press flips it
  and sends FF C1 (on) or FF C0 (off); the terminal firmware then sends capitals. PC Scroll Lock
  is LOCK: it latches Shift for the typewriter keys and disables the Shift-only function keys
  (user guide 4.5); pressing Shift releases it. PC Tab is the TAB key (F47).
- Option `cpu-speed` (1, 2, 4, 8): runs the 8085 and the graphics board's Z80 that many times
  faster while the host line, printer, keyboard and frame keep their real speeds. With
  Communication Handshake set to XON/XOFF, factor 4 draws a NOTIS-BG chart at 19200 baud with
  every byte. README section "Graphics from a fast host line".
- The host-line queue obeys the terminal's flow control (XOFF, DTR, RTS) while a host is
  attached: a NOTIS-BG chart at 19200 baud with XON/XOFF now draws exactly at every CPU speed, also
  with a host that ignores XOFF (explicit test, four cases).
- `TDV2200Machine` (id `tdv2200`): the Tandberg TDV 2200/9 S (ND-320) main board on the shared
  TDV 2200 family board. Runs the real 9 S firmware (U93 965090-24, U32 965094-24) unpatched:
  power-on ROM sum, screen test with the 9 S's 8-bit attribute memory, set-up menu.
- Chip-select table for the 9 S mapper PROM U27 965190: U93 on select 0, U32 on select 2, work
  RAM on select 7 (5800-5FFF).
- Factory set-up memory: the 9 S's two-byte power-on test records naming U93 and U32.
- `Tdv4580Keyboard`: the 4580 keyboard (layout 965313), every code read from its ROM's four key
  tables, the FF prefix for control codes, the layout ID "531300" from the ROM.
- `Tdv4580KeyboardLayout`: the on-screen 4580 built from the same tables.
- `Td720GraphicsBoard`: the TD720 graphics board with its own Z80 and bus running the real
  firmware (U61 + U53): `Td720Memory` (ROM, four 8 KB picture banks behind C000, work RAM),
  `Td720Ports` (latch 00, status 20, link 40, ports 60/C0, display chip at E0/E1), the 6845-type
  display chip. The Z80 clock and the NMI come from the owner; the board makes no NMI itself.
- `Td720Link`: the byte channel between the boards, one latch each way, the four status bits
  both firmwares poll (main board ports 80/90, board ports 40/20).
- The boards joined: the graphics board runs in step after each 8085 instruction, the link is on
  main board ports 80/90 (`Td720MainPorts`), both processors are in the debugger
  (`IMultiCpuDebugMachine`: 8085, z80). Option `graphics` (fitted / none, .ini line and help in
  its description) keeps set-up byte 0Bh at `G` when fitted. ASSUMED until the board is
  photographed: NMI from the main board's frame tick, Z80 at 4 MHz.
- One picture: `Tdv2200CombinedDisplay` (720 x 350) shows the text screen with the graphics
  dots overlaid; the hosts show it. Which picture-memory column is dot 0 follows the display
  chip's sync position as the firmware pairs them. ESC FF in graphics mode erases the text
  screen too (the firmware's own 84h). Frame saved to `screenshots/tdv2200-text-and-vector.png`.
- Light pen from the host mouse (`IAbsolutePointerMachine`, `IPointerInputMachine`): button 1
  is the pen touching the screen. The pen address goes into the display chip's light pen
  registers (new `MC6845CRTC.StrobeLightPen`, the LPSTB pin), and port 60 is reconstructed
  from the firmware's sums; the firmware reports the clicked dot.
- `TdvTerminalMachine.ConfigureModelArg`: a model's own machine switches.
- Built-in ROM dumps and `[MachineRom]` slots with MD5s for U93, U32, U27, U55, U63 and the
  keyboard ROM, U61 and U53 (graphics board).

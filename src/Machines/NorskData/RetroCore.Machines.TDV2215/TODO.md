# TODO — RetroCore.Machines.TDV2215

```status
package: RetroCore.Machines.TDV2215
phase: ported (5 of 5) — talks to a real ND host over COM11 at 7E1 (2026-09-03): line mode, EC switch, attributes from the U55 PROM as the schematic wires it, double width, CEN/VOF/BKCUR, SIO thread safety and pacing, clocks from the firmware, RomManager slots, on-screen keyboard
boots: yes — real TDV-2215 firmware passes its power-on ROM checksum (A = 0xAA at 0x0B58), leaves the frame-wait loop on RST 7.5, blinks the cursor; MODE twice shows the setup screen "T D V 2 2 1 5 / Rev. Lev. 11 / 1"; live in retrocore-cli: `machine.start tdv2215`, `kb.queue 0123456789` echoed by the firmware on screen, 50 Hz frame counter
tests: 124 pass, measured 2026-09-13 (0 failed, 0 skipped, whole package; the diagnostics are marked Explicit and are not in that count, Tdv2215SetupStallDiagTests among them) + Chips.TexasInstruments Tms9927 9 + Chips.GeneralInstruments Er3400 7
blocker: —
```

**Status:** Ported; boots on the firmware files in the machine's ROMs folder (U27, U31, U32, U33, U55 and the character generator U63 are required ROM slots with no bytes in the code), verified live in retrocore-cli 2026-09-02; setup menu draws fully after the keyboard line got paced (2026-09-02). Done 2026-09-13: the six ROM chips are `[MachineRom]` slots through RomManager (MD5-verified files used, a different dump by override; no built-in dump); the display is the U55 attribute PROM wired as the KiCad schematic shows (BLKFRQ, attribute, UNLIEN scan 11, /CURSEN from CEN, VON from VOF, BKCUR), so CEN and VOF are honoured and the blink is the board's 74LS390 divider; the on-screen keyboard (`TdvKeyboardLayout`, `IVirtualKeyboardMachine`, key codes through the new `IKeyCodeMachine`). Open: ACSUCS, the LOCAL key's code (the Online=Toggle position relies on it; Online=Online works), XON/XOFF handshake end to end with a real host, whether strap SW27 is fitted (underline on scan 11 alone, or 9 and 11), the blink rate the service notes give (3.12 Hz) against the schematic's divider (2.5 Hz), the keyboard's LEDs as indicators on the on-screen keyboard. Nordic letters: the on-screen keyboard sends their 129903 codes (0x7B..0x7D, 0x5B..0x5D); a PC keyboard's æ ø å send the same codes since 2026-12-09 (test NordicLetters_FromThePcKeyboard_ReachTheHost). Settled 2026-09-06 against the manufacturer's own layout table (layout code 129903, "Keyboard Layout-Definitions 961299 -3-.txt" in the TDV-2200 hardware archive): Page Up and Page Down press C47 ROLL UP and C49 ROLL DOWN; Insert and End have no key on this keyboard and the other keyboard's INSCHAR / INSLINE / DELLINE / DELCHAR codes were measured to do nothing in this firmware; Backspace sends DEL (0x7F, like Delete) and the left arrow 0x08 (Ronny, 2026-12-11, the same in every TDV emulator; test PcBackspace_SendsDel7F).
**Wave:** 2 (CPU on master)
**CPU dependency:** Intel 8085 — `RetroCore.CPU.Intel8080` in 8085 mode ✅ (the legacy machine uses `Cpu8080` with `CpuType.CPU8085`)
**Owner:** in progress
**Last update:** 2026-09-02

## Next

Nothing queued. The open items above are questions for a real terminal (SW27, the blink rate, the
LOCAL key's code) or work nobody has asked for yet (ACSUCS, XON/XOFF end to end, keyboard LEDs).

## What the legacy machine is (surveyed from `Emulated.Machines/ND/TDV2215/`)

Tandberg TDV-2215 terminal (TDV-2200 family), emulated with the TDV-2215 ROM set
(`ROMChips/TDV2215.cs`; a TDV2200/9S set is also present behind `#else`).

| Part | Legacy class | NuGet home |
|------|--------------|------------|
| CPU Intel 8085, 4.9152 MHz stated (see clock note) | `Emulated.HW.Intel.CPU.i8080.Cpu8080` (CPU8085 mode) | `CPU.Intel8080` ✅ |
| TMS9927 video timer (I/O ports 0x30-0x3F) | `Emulated.HW.TI.Video.TMS9927.TI9927` | new: `Chips.TexasInstruments.Tms9927` |
| Character generator ROM U63 (4 KB) + 2 KB char RAM + 2 KB attribute RAM (4-bit), CNVD window 0x6000-0x7FFF | `DisplayMemory.cs`, `TDV2215Memory.cs` | `TdvDisplay : DisplayChipBase`, now in the shared `RetroCore.Machines.TdvFamily` |
| U27 82S129 memory-mapper PROM (C0/C1/INTDIS → CES0..5, CNVD) | `TDV2215Memory.CalculateChipSelect` | `TdvMemoryMap : IMemoryDevice` (whole 64 KB, verbatim decode), now in the shared `RetroCore.Machines.TdvFamily` |
| U43 ER3400 EAROM, 1024 x 4, write A10=1 = erase | `TDV2215Memory.cs` NVRAM region | new: `Chips.GeneralInstruments.Er3400`; A10 decode stays in the machine |
| 2 x MC6850 (keyboard RS-422 at 0x10-0x17, printer at 0x18-0x1F) | `MC6850` | `Chips.Motorola.MC6850ACIA` ✅ |
| Z80 SIO/2 host line A/B (0x00-0x0F) | `Z80SIO2` | `Chips.Zilog.Z80SIO2` ✅ + `Adapters.Console.Zilog.Z80Sio2ChannelConsole` for the host line |
| 8253 timer (0x20-0x2F): OUT0 = SIO A clock, OUT1 = SIO B clock, OUT2 = printer clock | `I8253` | `Chips.Intel.I8253` ✅ |
| Control port 1 (0x50, 74LS377 U29: C0 C1 NVSEL V24EN ECSA /SSE /SETSEL DISBRD), control port 2 (0x60, U81: ATRW CHRW BKCUR VOF CEN /SELDOM /BAC /DISSEL), status port (0x60 read: RXPR1 MOBAC /CAR /CI), attribute register (0x70, 74LS173) | `TDV2215Memory.cs` | `TdvControlPorts : IIODevice`, now in the shared `RetroCore.Machines.TdvFamily` |
| Keyboard (serial, ND-320 layout 129903, codes in `TDVKeyboard.cs`) | `TDVKeyboard.cs` | machine-local `TdvKeyboard` on `HostKey`, `IInputMachine` + `TextInput` |
| Interrupts: RST 7.5 = VSYNC, RST 5.5 = keyboard ACIA, INTR vector 0xEF = SIO, 0xF7 = printer ACIA, TRAP = power fail | `TDV2215Machine.cs` | machine |

Read first: `DOCS\TDV2215_ER3400_EAROM_ANALYSIS_2026-09-02.md` (the EAROM protocol, the power-on
test table format, the ROM checksum rule, the datasheet facts) and
`DOCS\TDV2215_ROM_U31_U32_disassembly.lst` (full 8085 listing of the firmware).

## Facts that must carry over into the port

- EAROM bus decode: memory write with A10 set = word erase, with A10 clear = write, read = read.
  Erased word = all ones, a write only clears bits. Byte n = word n (low nibble) + word n + 0x200 (high).
- EAROM bytes 0x50..0x5F are the power-on test table. Factory value `80 A4 A4 92 00 x11 80` names the
  three fitted ROMs, whose bytes sum to 0xAA. No memory hook on 0x0B58.
- The saved-file format is 512 packed bytes (`NVRAM.BIN`); a file with every low nibble clear was written
  by the old broken reader and must be refused.
- The CPU clock is 2.4576 MHz (crystal 4.9152 / 2), not 4.9152 MHz: the firmware's EAROM delay loops
  only meet the datasheet at 2.4576 MHz, and the mainboard service notes beside the KiCad schematic
  say "a crystal clock with a frequency of 4.9152 MHz" at the 8085, which halves it.
- The SID input (/ACSUCS, character-RAM access collision) is polled by the firmware and is not modelled.
- Keys: MODE = 0xF8 (setup menu = MODE twice, ROM 0x249E); the setup menu selects with keypad ENTER 0xED
  only (ROM 0x1A9D), the main RETURN code is 0xCD. Legacy mapping: Enter -> 0xED, Shift+Enter -> 0xCD,
  Alt+M -> MODE. Ctrl codes with the 0xFF prefix per the layout flags.
- Firmware waits for VSYNC (RST 7.5) at 0x06CA once per frame; without VSYNC it hangs there.
- Display: 80 x 25 text (TMS9927 registers decide), 8 x 12 cells from U63 (row select = scan line,
  char code = A4..A11), attribute nibble through the U55 PROM into ELONG/INVERT/INVIS/LOWINT (legacy
  render ignored attributes and blink; the port draws them from the PROM as the schematic wires it,
  cursor and underline on scan 11).

## Port plan

Phase 1 — chips (each with its own tests, `[Chip]` decoration per `retrocore-chip-cli-decoration`):
- `Chips.TexasInstruments/src/Tms9927.cs`: the 9 control registers, the command strobes (self-load, reset,
  up-scroll, start timing chain, cursor load/read), derived geometry (chars per row, rows, scans per row,
  scan lines per frame), cursor position, a `Tick()` that is one frame (VSync(true/false), HasNewFrame)
  at the frame rate the registers imply (fall back 50 Hz). It is a timing chip: it does not own the
  framebuffer; the machine-local display renders from it. Tests: register decode tables from the
  datasheet (the same tables the legacy `TI9927.cs` carries), TDV firmware register values -> 80 x 25.
- `Chips.GeneralInstruments/src/Er3400.cs`: 1024 x 4 words, initialised 0xF, `ReadWord`, `WriteWord`
  (AND), `EraseWord`, `EraseBlock`, packed-byte helpers (byte n = word n low, word n + 0x200 high),
  `LoadPacked` / `SavePacked` (512 bytes, refuse the all-low-nibbles-clear file), dirty flag. Tests from
  `Emulated.Tests\TDV2215\TDV2215EaromTests.cs`.

Phase 2 — machine package skeleton from `src/eng/_template` + `Machines.Generic8080` shape:
- `TDV2215Machine : MachineBase, IGraphicsMachine, IInputMachine, IConsoleHost, IConfigurableMachine`
- `MachineBuilder`: `TdvMemoryMap` (IMemoryDevice over 0x0000-0xFFFF: U27 decode, ROMs U31/U32/U33 (U33
  RAM-backed), RAM U38, CNVD window -> EAROM or char RAM/attribute RAM with the attribute register side
  effect, exactly as legacy) ; `IO()` handlers for the eight chip-select ranges; `SetIOPortMask(8)`.
- Scheduler: `RegisterDeviceByFrequency` for the display (frame rate), the 8253 (its 1.8432 MHz? — legacy
  clocked it per CPU T-state; port that rate first, refine later), the SIO clocks come from the 8253 OUT
  pins, the ACIAs at cpuHz. NEVER hand-tick.
- `[MachineRom]` slots for U27, U31, U32, U33, U63 with the embedded arrays as fallback (embedded-ROM
  pattern, `Required = false`, size check).
- `[MediaDirectory(SaveStates)]` for `NVRAM.BIN`; load in ctor, save when dirty (per-frame check).
- `[MachineOption]` `host` / `port` -> `TcpConnectTransport`, `com` / `baud` -> `SerialPortTransport`
  (a real COM port, default 115200) on the SIO channel A console (`Z80Sio2ChannelConsole`), so
  `console.attach` and the generic config window work with no host code. `com` wins over `host`.
- `Reset()` as the last line of the ctor.

Phase 3 — tests (`tests/`):
- EAROM: bus protocol through the machine (erase -> 0xF, write ANDs, byte round trip, factory table).
- Boot: from reset to 0x0B58 with A = 0xAA, no hook; then to the frame-wait loop; framebuffer non-black
  and the char RAM row 0 has no "ERROR NO." text.
- Input: the five tests from `retrocore-keyboard-input` (IInputMachine, KeyDown/KeyUp, TextInput,
  PasteQueue) observing the keyboard ACIA receive queue; MODE twice enters setup (char RAM shows the menu).
- Console: SIO channel A bytes reach `PrimaryConsole` and back.

Phase 4 — hosts: add the package to `RetroCore.Cli` and `RetroCore.Desktop`
(`/cli-attach-machine`), verify `machine.start tdv2215`, `display.status`, `kb.queue`, screenshot.

Phase 5 — PORT-STATUS: fence update + `pwsh src\eng\scripts\sync-port-status.ps1`; README.md, CHANGELOG.md.

Not in scope now: TDV2200/9S ROM set, the 8088 expansion, printer output beyond the ACIA, attribute
rendering fidelity beyond the legacy behaviour, ACSUCS collision modelling, block erase.

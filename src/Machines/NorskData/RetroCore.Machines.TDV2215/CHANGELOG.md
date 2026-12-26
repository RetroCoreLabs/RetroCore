# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [Unreleased]

### Changed
- PC keys, the same in every TDV emulator (2026-12-11): Tab is tab right (09, shifted 99),
  Ctrl+Tab sends 09, Backspace sends DEL (7F) like Delete, Left sends 08.
- The control latches (`TdvControlPorts`), the display (`TdvDisplay`), the memory map
  (`TdvMemoryMap`) and the printer line (`TdvPrinterLine`) moved unchanged to the new TDV family
  package `RetroCore.Machines.TdvFamily`, namespace `RetroCore.Machines.TdvFamily`, so the TDV
  2200/9 S can run on the same parts. This package references it; behaviour, options, ROM slots and
  saved files are unchanged, and every test runs as before.
- `TDV2215Machine` is now a thin model on the family's `TdvTerminalMachine`: the 8085 machine
  (run loop, interrupts, host line cable, serial ports, printer, sounder) moved there, and the
  2215 hands in its ROMs, chip-select table, 4076 keyboard, factory set-up memory and 4-bit
  attribute width. `TdvKeyboard` derives from the family's `TdvKeyboardBase` (line, commands,
  modifiers); `TdvBeeper` moved to the family package. Public members and behaviour are the same.

### Added
- The six ROM chips (U27, U31, U32, U33, U55, U63) are `[MachineRom]` slots resolved through
  `RomManager`: the built-in dump is the fallback, a file in the ROMs folder is used when it verifies
  (size and MD5), a different dump comes in as an override. `Tdv2215RomSlotTests`.
- The U55 attribute PROM is fitted and read as the board wires it (from the KiCad redraw of the
  mainboard schematic): BLKFRQ, the attribute, UNLIEN, /CURSEN, VON and BKCUR in; ELONG, INVERT,
  INVIS and LOWINT out. Control port 2's CEN and VOF are honoured through it: CEN clear leaves no
  cursor, VOF blanks the picture. `Tdv2215AttributePromTests`.
- The on-screen keyboard: `TdvKeyboardLayout` describes the 129903 keyboard (function row, typing
  rows with Å Ø Æ, editing cluster, keypad) and the machine implements `IVirtualKeyboardMachine`
  and `IKeyCodeMachine`, so keys a PC keyboard has no name for (ROLL, DEL CHAR, ER LINE, ER PAGE,
  SI SO, TAB LEFT, CSI, MODE, BREAK) can be pressed. `Tdv2215VirtualKeyboardTests`.

### Changed
- The underline and the line cursor are on scan line 11 of the cell, not the last scan line, and
  the line cursor is that scan inverted and blinking; the block cursor is steady and always at full
  intensity. A blinking underline (0xC) keeps its character; blink with inverse (0x9) alternates
  normal and inverse video.
- Blink follows the board's own divider (a 74LS390 on VSYNC: 20 frames a period, high for 8)
  instead of the TMS9927 chip model's 2 Hz phase.
- `TdvDisplay` takes the U55 image in its constructor.

### Fixed
- **A talking host no longer fails the line self test.** Switching the terminal on with the serial
  port connected stopped it with "ERROR NO.:13". The power-on self test at ROM 0x0C38 clears /BAC
  (control port 2 bit 6) to loop the line interface back on itself, transmits 0x55 and then 0x2A on
  channel A and reads each one back; a byte that comes back different is error 0x13 at ROM 0x0CAE.
  Our /BAC fed the transmitter into the receiver but left the outside line connected to both, so a
  host that was already talking had a character of its own sitting in the receiver when the
  firmware read back what it had just sent. A looped-back line interface is disconnected from the
  line in both directions, and that is now what it does: `Z80Sio2ChannelConsole.LineLoopback` holds
  the host's bytes in the port's ring, hands them over when the test is done, and keeps the test
  bytes off the line. Regression: `Tdv2215LineSelfTestTests`, plus two tests on the adapter itself.
- **Page Up and Page Down reach the host.** Neither key was in the layout table and neither sent
  anything. Layout 129903 has no Page keys; what it has is C47 ROLL UP (key code 0x0C) and C49
  ROLL DOWN (0x17), and the firmware passes both straight through, so those are what the two PC
  keys now press. Insert and End stay silent: that keyboard has no key for either, and the codes
  the other TDV-2215 keyboard uses for INSCHAR, INSLINE, DELLINE and DELCHAR were measured to do
  nothing at all in this terminal's firmware, on the line or on the screen. Regression:
  `Tdv2215SpecialKeyDiagTests`.
- **A control code goes out on its own.** Bit 4 of a key's flags was read as "prefix this control
  code with 0xFF", so Ctrl and a P-key sent two bytes where the keyboard sends one. On the 961299
  keyboard that carries layout 129903 bit 4 is the CAPS bit, and its ROM's `ProcessKeyWithCTRL`
  reads the control table and transmits the single byte; the 0xFF-prefixed codes belong to the
  later ND-320 layout 531300 on a keyboard this terminal does not have. Affected Ctrl with P1-P8,
  BREAK and PRINT. Regression: `CtrlWithAFunctionKey_SendsOneByte_WithNoPrefix`.
- **U67 is the U67 dump again.** The array held 4096 bytes copied from the character generator
  U63, where the real 74S471 holds 256. Nothing read it, so nothing failed. Every ROM image in the
  package is now checked against the dump it came from by size and checksum:
  `Tdv2215RomImageTests`.

### Added
- `TdvKeyboard.SendKeyCode`, which presses a key by its code. The 129903 keyboard has keys a PC
  keyboard has no equivalent for (ROLL UP, DEL CHAR, ER LINE, ER PAGE and the rest), and both the
  diagnostics and a virtual keyboard need to press those.

### Documented
- Backspace and the left arrow both reach the host as 0x08, and that is the terminal firmware's
  doing, not the keyboard's: the keyboard sends 0x08 for E13 Backspace and 0xB4 for B47 Left, and
  the other three arrows keep codes of their own (0x18, 0x1C, 0x0B). A host cannot tell those two
  keys apart on a real TDV-2215 either. Held by
  `BackspaceAndLeftArrow_BothReachTheHostAs08_AndTheOtherArrowsDoNot`.

## [0.1.0] - 2026-09-02

### Added
- **Sound.** The bell the host asks for with BEL and the click under each key, both of which belong
  to the ND-320 keyboard rather than the terminal: the terminal asks for them over the keyboard
  line, operation 5 for the bell and operations 2 and 3 to switch clicking. `TdvBeeper` is the
  sounder, scheduled at the audio sample rate so it counts its tones out in emulated time, and the
  machine is now an `IAudioMachine` with a mixer a host can find. The pitch and the lengths are
  chosen rather than measured, and say so in the source. Regression:
  `Tdv2215SounderAndCursorTests`.
- **The block cursor.** The board's BKCUR latch (control port 2 bit 2) was decoded but the display
  never read it, so a terminal set to a block cursor still drew the line under the character. The
  display now takes the control latches and paints the whole cell, the character showing through
  it, on every scan line when BKCUR is set.
- **A buffer on the host line, and DTR back-pressure.** serial0 holds 4000 bytes, about two seconds
  of the terminal's own 19200 line, so a host at 115200 fills a buffer instead of overrunning the
  firmware. Set the terminal's setup to use DTR control and it releases DTR when its receive buffer
  fills: the port then holds what it has, and `SerialPortTransport` puts that same DTR on the real
  port's pin so a host wired for it stops sending. A machine that never drives DTR is not held back.
- The host line's cable. While a transport on serial0 is open, the machine raises CTS and then DCD
  on SIO channel A (about 80 ms apart, through the port's `ISerialPort.SetSignal`), and drops both
  when the transport closes or the machine resets. The firmware goes online only at that DCD
  transition with CTS already active, so a setup memory saved with the Online switch set now boots
  straight to online instead of the receive-only mode 0 that dropped every key. Regression:
  `Tdv2215KeyboardToHostLineTests` (keys reach the line as the host sees them, no local echo;
  Toggle stays local with or without a host; no host means keys dropped but host text still shown;
  plugging a host in after boot brings the line up; losing carrier takes the terminal offline and
  a reset with the host there puts it back).
- The cable waits for the power-on self test before it raises carrier, and it no longer asks the
  terminal for DTR first. A saved setup with the DTR switch off never raises it, so gating on it
  left the line down for ever: the terminal sat offline and dropped every key. A host or modem
  asserts carrier whether or not the terminal has raised DTR. Regression:
  `AttachingTheHostAfterBoot_TakesTheTerminalOnline`.
- The cable drives the status buffer's /CAR input (`TdvControlPorts.SetCarrier`) as well as the
  SIO's DCD. The SIO's DCD only reaches the firmware as an external/status interrupt, which is
  missed when it lands while the firmware is busy, and the terminal then stayed offline at
  random; the firmware also polls /CAR in its periodic task at 0x0530, and a poll cannot be
  missed. Regression: `TheCable_DrivesTheStatusPortCarrier_NotOnlyTheSioDcd`.

### Changed
- Tests build the machine through `TestMachine.New()`, which sets `Cpu.ClockSpeed = 0` so `Run` does
  not sleep to hold real-time pace; the suite went from 17 min 39 s to 3 min 33 s with the same
  assertions. The live terminal keeps its 2.4576 MHz pace.

### Fixed
- Text from a real host line arrived with stray "?" characters and lost text. Two causes. The SIO
  chip's pending receive queue was a plain Queue shared between the transport's reader thread and
  the emulation thread, and the chip handed the CPU a queued byte on every receive-clock edge,
  sixteen times faster than the programmed baud rate (now one byte per character time). The
  thread hand-off now lives where it belongs: the serial0 port (`Z80Sio2ChannelConsole`) queues
  what the transport's thread writes and `Run` delivers it to the SIO on the machine thread through
  `DrainConsoleInput`; the chip is single-threaded again. The host line is attached through the
  character device manager, so `console.transports` lists it. Regression:
  `Tdv2215HostLineThreadTests`.
- The CPU ran at the crystal frequency, 4.9152 MHz, with the 8253 timer at the same clock, so the
  firmware could not keep up with its own 19200 baud line and dropped two thirds of a stream into
  its full 255-byte receive ring. The firmware's baud divisor table (0x0A78: 4 for 19200 in x16 mode)
  puts the timer at 1.2288 MHz, and its EAROM delay loops put the CPU at 2.4576 MHz; both are now
  used. `Tdv2215LineThroughputDiagTests` (Explicit) shows the difference.
- Double-width lines (attribute 0xE, the setup headers and DWL lines) are drawn sixteen dots wide;
  they vanished when 0xE was read as blink + underline + low intensity.
- Attributes are drawn: inverse video, low intensity, underline, blink and invisible, from the bit
  field the firmware stores (probed through the host line). Attribute writes were also being
  dropped: the memory map gated them on CHRW, but the board's ATRW enable is independent and the
  firmware paints attributes onto existing text with ATRW alone.
- The cursor was drawn at the RAM row in its register instead of at that row relative to the first
  displayed row, so it sat in the wrong screen row after a scroll.
- Text input sent the wrong code for shifted characters on a non-US host keyboard: it went through a
  US key map into the 129903 table. It now sends the ASCII code, which is what the keyboard sends.
- The display ignored the TMS9927's first displayed row, so once a host had scrolled the screen every
  row drew in the wrong place. Screen row y now shows RAM row (y + first) mod 25.
- Keyboard went dead after a while of typing, and earlier the setup screen stalled after its header
  waiting for the keyboard's six-character layout ID. Same cause: the keyboard MC6850 holds its IRQ
  line high while bytes remain, the 8085 core clears RST 5.5 pending when it services the interrupt,
  and the machine only re-raised it on an edge. A second byte already in the chip when the handler
  read the first was never read, and every later key was stranded. RST 5.5 is a level input on the
  8085: the machine now re-asserts it from the ACIA's IRQ level every instruction.
- The keyboard has a transmit queue paced by the scheduler at one byte per character time (9600 baud
  line, 960 byte/s), like a real keyboard UART, so a multi-byte reply arrives as a real one would.

### Added
- `format` machine option and the `serial:<port>:<baud>:<format>` console.attach spec: data bits,
  parity and stop bits of the real serial port (`7E1` for Norsk Data lines). Default `8N1`.
- `com` / `baud` machine options (`--com=COM11 --baud=115200`, config.json, config window): open a
  real serial port of the host computer as the SIO channel A host line. `com` wins over `host`.
  Default rate 115200. A port that cannot be opened leaves the transport Failed, the machine runs on.
- First port of the legacy `Emulated.Machines.ND.TDV2215` machine: 8085, TMS9927, ER3400, two MC6850,
  Z80 SIO/2 host line as console ports, 8253, 82S129 memory mapper, character generator display,
  ND-320 keyboard.
- Power-on test passes on the factory EAROM image without any memory hook.

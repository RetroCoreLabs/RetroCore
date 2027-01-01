# Changelog — RetroCore.CPU.PIC16C5x

All notable changes to this package are documented here.

## [Unreleased]

### Changed
- The CPU is written new from the makers' documents (Microchip DS30453D and DS33013A, General Instrument 1980 and 1983). Port A of
  the PIC1654S has four pins; its high bits read as 0. Bits 3 to 7 of STATUS read as 1 on the NMOS parts also after a reset.

### Added
- The debugger's register list has `PORTC`, `PORTD` and `TRISC`, each only on the devices that have it (port C: PIC16C55, C57,
  PIC1650A, PIC1655A; port D: PIC1650A; TRISC: PIC16C55, C57).
- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU counts its clocks from a table (`Normal`) and
  has no JIT.
- First version of the PIC16C5x family.
- Model-parameterized core (`Pic16C5xVariant`) covering GI PIC1650 / **PIC1654S** /
  PIC1655 and CMOS PIC16C54 / 55 / 56 / 57 / 58. PIC1654S is the primary, fully tested
  variant (the Apple 342S0440-B ADB transceiver); PIC16C54 is enabled so the CMOS-only
  `OPTION` / `SLEEP` / `CLRWDT` / `TRIS` instructions can be tested.
- All ~33 instructions: byte-oriented file ops (ADDWF, ANDWF, CLRF, CLRW, COMF, DECF,
  DECFSZ, INCF, INCFSZ, IORWF, MOVF, MOVWF, NOP, RLF, RRF, SUBWF, SWAPF, XORWF),
  bit-oriented file ops (BCF, BSF, BTFSC, BTFSS), and literal/control ops (ANDLW, CALL,
  CLRWDT, GOTO, IORLW, MOVLW, OPTION, RETLW, SLEEP, TRIS, XORLW).
- `CpuStatePic16C5x` mutable hot-path struct; dual register surface via
  `Pic16C5xRegisters` (`[Register]` property wrappers + STATUS flag decode).
- Internal word-addressed program store + internal data register file with
  side-effecting SFR dispatch (INDF/TMR0/PCL/STATUS/FSR/PORTA/PORTB), 2-level hardware
  return stack, TMR0 timer + shared prescaler, watchdog timer, T0CKI edge counter.
- ADB-agnostic I/O-port hooks (`OnPortRead` / `OnPortWrite` / `OnTrisChange`) modelling
  the GI wired-AND and CMOS tri-state port behaviour.
- `Pic16C5xDisassembler`.
- Full NUnit suite (per-instruction result + STATUS + PC + cycle assertions, skips,
  stack, CMOS-only ops, timer/WDT, reset, ports, disassembler, inheritance), the
  1M-instruction perf gate, and an optional `342s0440-b.bin` firmware smoke test.

### Cycle / clock model
- `ExecuteOne()` returns instruction cycles. `ClockDivider` is
  8 for the PIC1654S and 4 for every other variant.

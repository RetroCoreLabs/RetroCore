# Changelog — RetroCore.CPU.PIC16C5x

All notable changes to this package are documented here.

## [Unreleased]

### Added
- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU counts its clocks from a table (`Normal`) and
  has no JIT.
- Initial PIC16C5x-family CPU core, modelled cycle-for-cycle on the reference
  PIC16C5x core.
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
- `Pic16C5xDisassembler` mirroring the reference PIC16C5x disassembler mnemonics/operands.
- Full NUnit suite (per-instruction result + STATUS + PC + cycle assertions, skips,
  stack, CMOS-only ops, timer/WDT, reset, ports, disassembler, inheritance), the
  1M-instruction perf gate, and an optional `342s0440-b.bin` firmware smoke test.

### Cycle / clock model
- `ExecuteOne()` returns instruction cycles. `ClockDivider` is
  8 for the PIC1654S and 4 for every other variant.

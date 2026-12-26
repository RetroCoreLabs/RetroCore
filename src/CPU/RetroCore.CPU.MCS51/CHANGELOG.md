# Changelog — RetroCore.CPU.MCS51

## Unreleased

- First version: an Intel MCS-51 core (8051, 8052, 80C51, 80C52) written from the MCS-51
  User's Manual 272383-002. All 256 opcodes with Table 10 cycle counts, PSW flags, register
  banks, bit area, SFRs and 8052 upper RAM, program and external data memory as two bus
  spaces, timers 0 and 1 in modes 0 to 3, the two-level interrupt system, port latches and
  pins, the serial port, Idle and Power Down.
- Timer 2 of the 8052 and the cases the manual leaves undefined throw
  `Mcs51NotModeledException`; see `Nuget/BUGS.md`.
- Registers for the debugger, a disassembler, call-stack reporting for DAP, and the perf gate.

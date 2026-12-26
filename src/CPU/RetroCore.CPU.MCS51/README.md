# RetroCore.CPU.MCS51

An Intel MCS-51 microcontroller core: the 8051, 8052, 80C51 and 80C52. It is written from
Intel's *MCS-51 Microcontroller Family User's Manual* (order number 272383-002, February 1994);
the comments give the manual's page for each rule. Its first user is the Sound Blaster DSP,
which runs its own 8051 firmware.

## What it models

- All 256 opcodes (255 instructions and the reserved A5h), with the byte length and
  machine-cycle count of Table 10. One machine cycle is 12 oscillator periods.
- PSW: CY, AC, F0, the register bank bits, OV, F1, and P (worked out from A on every read).
- Internal data memory: 128 bytes (8051, 80C51) or 256 bytes (8052, 80C52), the four register
  banks, the bit area at 20h-2Fh, and the SFRs. Above 7Fh, direct addresses reach the SFRs and
  indirect addresses reach the upper RAM.
- Program memory and external data memory (MOVX) as two memory spaces on the machine's
  `SystemBus`: space 0 is program memory, space 1 is external data memory.
- Timers 0 and 1 in modes 0 to 3, with GATE and counter inputs (a falling edge on T0 or T1
  counts one machine cycle later).
- Interrupts: IE and IP, two priority levels, the fixed vectors 0003h to 0023h, the polling
  order, the hardware LCALL as its own 2-cycle step, what blocks it (an interrupt of equal or
  higher level in progress, RETI, a write to IE or IP), RETI, and edge or level external
  interrupts on INT0 and INT1.
- Ports: latches and pins. A plain read gets the pins (latch AND what the board drives), a
  read-modify-write instruction gets the latch, and any external memory access writes FFh to
  the P0 latch.
- Serial port: all four modes. Transmit is at frame level (TI at the right cycle, and the
  `SerialTransmitted` event); receive samples the RXD pin with the 2-of-3 vote, false start
  bit rejection and the SM2 rules.
- Idle and Power Down on the CHMOS parts.

What it does not model is in `Nuget/BUGS.md`. Those cases throw `Mcs51NotModeledException`
("not modeled yet") instead of returning a value; timer 2 of the 8052 is the main one.

## Using it

```csharp
SystemBus bus = new MachineBuilder()
    .Memory()
    .Space(Mcs51Cpu.CodeSpace, "CODE").Rom(0x0000, 0x0FFF, firmware, "internal ROM")
    .Space(Mcs51Cpu.ExternalDataSpace, "XDATA").Ram(0x0000, 0xFFFF, "external RAM")
    .Build();

Mcs51Cpu cpu = new Mcs51Cpu(bus, Mcs51Variant.I8051);
cpu.Reset();
cpu.PortLatchChanged += OnPortLatch;     // the program wrote a port
cpu.SetPortInput(1, 0xFF);                // what the board drives on P1
int machineCycles = cpu.ExecuteOne();
```

`ExecuteOne` returns machine cycles. It runs one instruction, or one interrupt call, or one
machine cycle of Idle.

A board whose pin level the emulation does not know (an analog comparator, say) marks the pin
with `SetPortPinsNotModeled(port, mask, why)`. A program read of that pin, as a bit or as part
of a whole-port read, then throws `Mcs51NotModeledException` with the reason; reads of the
port latch (the read-modify-write instructions) and of the other pins work as before.

## Debugger

- Registers in five groups (Core, Main, Pointers, Control, Ports) with `[Register]`, and
  PSW, A, B, R0-R7, DPTR and SP in the trace line.
- `Mcs51Disassembler` in the manual's syntax (`MOV A,#12h`, `SETB TR0`, `CJNE R7,#60h,0013h`),
  with SFR and bit names.
- Calls, returns and interrupt calls go to the call-stack tracker, and breakpoints are checked
  at the top of `ExecuteOne`, so the DAP server works as it does for the other cores.

## Tests

`tests/` has per-opcode tests from the manual's worked examples (flags and cycle counts), a
sweep of all 256 opcodes against Table 10, timers, interrupts, ports, serial port, the 8052
upper RAM, Idle and Power Down, the disassembler, the cases that must throw, DAP tests in a
small test machine, and the 1M-instruction perf gate (history in `perf/perf-history.jsonl`).
No public single-step test suite for the 8051 was found, so the tests are written against the
manual.

## Speed

About 12 to 13 million instructions per second in a Debug build on an i7-12700 (a small loop
with timer 0 running).

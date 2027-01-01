# RetroCore.CPU.MC68K

Motorola 68000-family CPU emulator (68000 / 68010 / 68020 / 68030 / 68040 / 68060)
for the RetroCoreLabs emulation ecosystem.

## Based on Musashi

This package is based on a port to C# of [Musashi](https://github.com/kstenerud/Musashi), the
portable Motorola 680x0 emulator written in C by **Karl Stenerud**
(Copyright © 1998-2001 Karl Stenerud, MIT licence). The flag handling, the shift tables, the
instruction handlers and the idea of generating handlers from templates come from Musashi. The
code has been changed and extended since; faults in it are ours.

[C# templates compared with Musashi's](src/docs/CSharp-Templates.md) explains how the C# version is
built and where it differs.

## What is added to Musashi

Musashi already has the 68000 to 68040 instruction sets, seven interrupt levels with autovectors and
device vectors, trace, a bus error exception, a basic 68030 page table walk and a basic FPU. This
package adds:

| Area | Added here |
|---|---|
| CPU models | The **68060**: its new instructions, and traps for the integer and FPU instructions it dropped. |
| Floating point left to the system | The 68040 and 68060 do not run FSIN, FETOX, FMOVECR and the other instructions of table 9-10 (68040) and table 6-11 (68060) of Motorola's manuals. They take the line F exception with a frame of format $2 (next instruction and operand address), and FSAVE on the 68040 then writes the frame of 26 words with both operands. The unit of the 68060 can be switched off through its configuration register; an instruction then takes a frame of format $4. |
| Interrupts | Checked before every instruction. Musashi checks when it starts to run a batch of cycles and when the status register changes. |
| Bus errors | The frame belongs to the CPU type and holds the fault address and access details: 14 bytes on the 68000, format $8 on the 68010, format $B on the 68020 and 68030, format $7 on the 68040 and format $4 with the fault status long word on the 68060. Musashi writes the 68010 frame on every type, with these fields zero. RTE also takes formats $A and $B, and on the 68040 and 68060 only the formats of that chip. |
| 68040 and 68060 MMU | The three table levels with pages of 4 or 8 KB, the used, modified, write protect, supervisor and global bits, indirect descriptors, the four transparent translation registers, PFLUSH in its four forms, PTEST and the MMU status register (68040), PLPA (68060), and a translation cache. From Motorola's manuals. |
| 68030 MMU | Four table levels, transparent translation (TT0, TT1), PLOAD, PFLUSH and PTEST, a translation cache, and a bus error for an invalid page. |
| Other MMUs | A machine can plug in its own MMU. It gets the function code of each access. |
| FPU | The logarithm, exponential, hyperbolic and remaining trigonometric functions, FDBcc, FTRAPcc, and traps for operand error, overflow, underflow and divide by zero. A 68881 or 68882 can be attached to a 68020 or 68030. |
| Instruction cache | The 256-byte cache of the 68020 and 68030, off until the program turns it on. |
| 68040 and 68060 caches | Counted for time only: with an access clock, a read that the real chip would find in its cache costs no bus cycle, and a line that it would read or push costs four. The data itself always comes from the bus and goes to it. |
| Clocks | Optional clock tables for the 68020, 68030, 68040 and 68060 from Motorola's manuals. The 68040 also has its pipeline: how instructions overlap, and the floating point unit that works beside the integer unit. The 68060 has its rules for two instructions at the same time, its waits for registers and its branch cache. A machine can be told the clock of each memory access on every type. |
| Debugging | Breakpoints, data breakpoints on logical addresses, step over, call stack, and hooks for exceptions and interrupts. See [DAP.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/CPU/RetroCore.CPU.MC68K/DAP.md). |
| Instructions | Corrected results for DIVS and DIVS.L overflow and for MOVE16 with unaligned addresses. |
| Several CPUs | Each CPU is an object with its own state; Musashi has one global CPU. |

Not complete:

- The FPU calculates in 64-bit `double`, not in the 80 bits of the real chip. Musashi's basic FPU
  arithmetic is more exact.
- After an access error the 68040 here runs the whole instruction again, as the 68060 does. The real
  68040 leaves a write that failed in the frame for the handler to finish. The frame here tells of no
  write that waits, and its program counter is the instruction that failed.
- The size of the access in the frame of a 68040 or 68060 is right only while the MMU is in use.
- Packed decimal numbers and numbers that are not normalized run in the unit of the 68040 and 68060 here. The
  real chips hand them to the system (vector 55).
- The 68060's exception for an addressing form it does not have (vector 60: FMOVEM with its list in a data
  register, an extended or packed constant in the instruction) is not there; these run in the chip.
- FRESTORE takes a frame with an exception that waits, and does not raise that exception again.
- In the 68040's frame of 26 words a single or double number that is not normalized has the tag of a normal
  number, and is there in its normalized form.
- With the unit of the 68060 off, FSAVE -(An) gives the address 12 below the register for the frame; the
  value of the real chip was not found.
- A translation that gave an access error is not kept, so the tables are read again each time. The real
  68040 keeps it until PFLUSH.
- Multiply and divide take a fixed number of clocks on the 68000. Musashi counts MULU and MULS by
  their operands.
- Musashi's 68EC030, 68EC040, 68LC040 and SCC68070 are not separate models here.

[Changes from Musashi](src/docs/Changes-From-Musashi.md) has the details, and
[KNOWN-ISSUES.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/CPU/RetroCore.CPU.MC68K/KNOWN-ISSUES.md) describes the BCD instructions with invalid digits.

## Installation

```bash
dotnet add package RetroCore.CPU.MC68K
```

## Usage

```csharp
using RetroCore.Abstractions.Bus;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;

ISystemBus bus = /* canonical SystemBus from MachineBuilder */;
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
cpu.Reset();
int cycles = cpu.ExecuteOne();

// A machine whose chips have to see each access in its own clock (68000 to 68030).
MC68KCpu exact = new MC68KCpu(bus, CpuLevel.M68000, options: new CpuOptions { Timing = CpuTiming.Accurate });
exact.AttachAccessClock(clock);      // without it the first run is an error
```

## Features

- 68000 / 68010 / 68020 / 68030 / 68040 / 68060 instruction sets, with
  CPU-level filtering on every dispatch entry.
- FPU emulation (68881 / 68882 / integrated 68040) in 64-bit `double`, and
  68030 MMU translation.
- 65,536-entry flat dispatch table built once from `[Opcode]` metadata.
- Musashi-style individual flag fields for branch-free CCR / SR
  reconstruction.
- `ExecuteOne` returns the clocks of the instruction: those of the 68000, or those of the 68030 with
  `CountsMc68030Clocks`.

## Building

```bash
dotnet build RetroCore.CPU.MC68K.sln
dotnet test  RetroCore.CPU.MC68K.sln
```

## License

MIT License — see [LICENSE](LICENSE).

The licences of the code this package is based on, Musashi (MIT) and parts of MAME's 68030 memory
management (BSD-3-Clause), are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Keep that file
with every copy.

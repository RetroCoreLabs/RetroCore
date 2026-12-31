# Changes from Musashi

`RetroCore.CPU.MC68K` is based on a port to C# of [Musashi](https://github.com/kstenerud/Musashi),
the Motorola 680x0 emulator written in C by **Karl Stenerud** (Copyright © 1998-2001 Karl Stenerud,
MIT licence). This page lists what the CPU does differently from Musashi's current source, and where
Musashi does more. [C# templates compared with Musashi's](CSharp-Templates.md) covers how the code is
built.

## CPU models

| | Musashi | Here |
|---|---|---|
| 68000, 68010, 68020, 68030, 68040 | Yes | Yes |
| 68EC020 | Own type | A 68020 made with `addressMask: 0x00FFFFFF` |
| 68EC030, 68EC040, 68LC040, SCC68070 | Own types | No |
| 68060 | No | Yes |

On the 68060, MOVEP, CAS2, CHK2 and CMP2 trap to vector 61, and the FPU operations it dropped trap to
vector 55. HALT, PULSE and LPSTOP are there. PLPAR and PLPAW leave the address as it is, and the
timing of its two pipelines is not modelled.

## Interrupts

Both have seven levels, the level 7 interrupt that cannot be masked, autovectors, and vectors from
the device. The difference is when they look: Musashi when `m68k_execute` starts and when the status
register changes, this package before every instruction.

`OnInterruptAcknowledged`, `ExceptionEntered` and `OnException` let a program follow interrupts and
exceptions.

## Bus errors and address errors

| | Musashi | Here |
|---|---|---|
| Bus error frame | The 68010's format $8 on every type; status word and fault address are zero | 14 bytes on the 68000, format $8 on the 68010, format $B on later types; status word and fault address are filled in |
| Address error | A compile-time option, off as delivered; always the 68000 frame | Always on; the frame of the CPU type |
| RTE | Format $8 on the 68010; formats $0, $1 and $2 on later types | Formats $0, $1, $2, $8, $A and $B |

Both put the registers back as they were before the failed instruction, and both halt the CPU when a
second fault comes while the frame is written.

Not complete:

- The short format $A is never written, and the 68040 and 68060 get the 68020 frame.
- The data buffers and most internal words in the frame are zero.
- RTE throws the frame away. A handler cannot finish the failed bus cycle itself; from the 68010 up
  the instruction runs again from its start.

## 68030 memory management

| | Musashi | Here |
|---|---|---|
| Table levels | A, B, C | A, B, C, D |
| Invalid page | Stops the program with an error text | Bus error in the emulated machine |
| TT0 and TT1 | No | Yes |
| PLOAD, PFLUSH, PTEST | Print "unhandled" | Work |
| Translation cache | No | 4,096 entries |

A machine with an MMU of its own can plug it in. The MMU gets the function code of each access, and a
long that takes two bus cycles is translated once for each.

Not complete:

- Write protection, table limits, the used and modified bits and lookup by function code are missing.
- A root pointer that is not valid gives untranslated addresses.
- PFLUSH empties the whole translation cache, and PTEST fills in only a few status bits.
- The 68040 and 68060 registers can be read and written, but their page tables are not used.

The translation follows MAME's 68030 code; see `THIRD-PARTY-NOTICES.txt`.

## FPU

Musashi has the basic arithmetic, square root, remainder, sine and cosine, calculated in 80 bits.
Added here:

- FTAN, FASIN, FACOS, FATAN, FSINH, FCOSH, FTANH, FATANH, FETOX, FETOXM1, FTWOTOX, FTENTOX, FLOGN,
  FLOGNP1, FLOG10, FLOG2, FGETMAN and FSCALE;
- FDBcc, FTRAPcc, and FScc to every destination the chip allows;
- FMOVEM with the register list in a data register;
- traps for operand error, overflow, underflow and divide by zero;
- `MC68881.AttachTo`, which gives a 68020 or 68030 a 68881 or 68882.

Not complete:

- Registers are 64-bit `double`, so the last bits of an 80-bit result, and values outside the range
  of a `double`, are lost. Musashi is more exact.
- The rounding mode is used only by FINT, and an inexact result is not reported.
- Packed decimal ignores the k-factor. The form that takes it from a data register writes nothing.
- The 68040 calculates all functions itself. The real chip traps for most of them.

## Instruction cache

The 68020 and 68030 have their 256-byte instruction cache. It is off until the program turns it on
through CACR, so code that changes itself behaves as with a cache. Musashi only stores CACR. The data
cache of the 68030, freezing the cache and clearing one entry are not modelled.

## Clocks

Musashi has a cycle table for the 68000, 68010 and 68020, and counts MULU and MULS on the 68000 and
68010 by their operands. Here multiply and divide take a fixed number of clocks, and 68000 clocks are
used for every type unless one of these is on:

- `CountsMc68030Clocks` counts the 68030 from the tables in Motorola's manual, with the overlap
  between instructions.
- `AttachAccessClock` reports the clocks before each memory access on a 68000, 68010 or 68020. The
  68020 then counts from its own tables.

## Instructions

| Instruction | Musashi | Here |
|---|---|---|
| DIVS, $80000000 divided by -1 | Writes 0, clears V | Sets V, leaves the register |
| DIVS.L, $80000000 divided by -1 | Writes $80000000, clears V | Sets V, leaves the registers |
| DIVU and DIVS, overflow | C stays as it was | C is cleared |
| MOVE16, unaligned address | Uses the address as it is | Rounds it down to 16 bytes |
| ABCD | Own method | The same steps; V is always 0 from the 68020 up |
| SBCD, NBCD | Own method | Written from the Programmer's Reference Manual, digit by digit; V is always 0 from the 68020 up |

See [KNOWN-ISSUES.md](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/CPU/RetroCore.CPU.MC68K/KNOWN-ISSUES.md) for the BCD instructions with invalid digits. CALLM and
RTM are not emulated in either.

## Tests

The package has unit tests for the instructions, the FPU, the MMU, the exception frames, the clocks
and the debugger. One test checks all 65,536 opcodes against an opcode map. Two larger sets are
started by hand:

- the 68000 set of [SingleStepTests](https://github.com/SingleStepTests/680x0). The runner compares
  registers, memory and condition codes, not cycle counts, and leaves out tests that end in an
  exception and tests known to be faulty;
- the 68000 test program of
  [MicroCoreLabs](https://github.com/MicroCoreLabs/Projects/tree/master/MCL68/MC68000_Test_Code).

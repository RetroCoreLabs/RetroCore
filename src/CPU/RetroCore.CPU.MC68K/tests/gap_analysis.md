# MC68020/030/040 Implementation Status

Updated: 2026-03-23

## Status: 68020 COMPLETE, 68030 COMPLETE (with MMU), 68040 COMPLETE

828 unit tests, 0 failures. Full RetroCore solution builds clean.

---

## Integer Instructions — All Implemented

All 68000 base instructions validated by SingleStep tests.
All 68020 additions implemented and tested:
- Bitfield: BFTST, BFCHG, BFCLR, BFSET, BFEXTS, BFEXTU, BFFFO, BFINS
- Compare-and-swap: CAS (byte/word/long), CAS2 (word/long)
- Long multiply: MULS.L, MULU.L (32→32 and 32→64)
- Long divide: DIVS.L, DIVU.L, DIVSL.L, DIVUL.L (32÷32 and 64÷32)
- EXTB.L, CHK.L, CHK2/CMP2 (byte/word/long with signed/unsigned)
- TRAPcc (3 operand forms × 16 conditions)
- PACK, UNPK (register and memory modes)
- CALLM, RTM (stubbed — never used in real software, removed in 68040)
- BRA.L, BSR.L, Bcc.L (32-bit displacement)

68020 EA mode expansions:
- TST: All modes on 68020+ (including An for word/long, PC-relative, immediate)
- CMPI: PC-relative modes added on 68020+
- CHK.L: Added for 68020+

68040 additions:
- MOVE16 (16-byte block transfer)
- CINVL/CINVP/CINVA (cache invalidate)
- CPUSHL/CPUSHP/CPUSHA (cache push)
- CALLM/RTM properly rejected as illegal on 68040

## FPU — Implemented (68881/68882/68040)

All arithmetic operations: FADD, FSUB, FMUL, FDIV, FMOD, FREM, FSCALE
Transcendental: FSIN, FCOS, FTAN, FSINCOS, FASIN, FACOS, FATAN, FSINH, FCOSH, FTANH, FATANH
Exponential/log: FETOX, FETOXM1, FTENTOX, FTWOTOX, FLOGN, FLOGNP1, FLOG10, FLOG2
Utility: FSQRT, FABS, FNEG, FINT (rounding-mode aware), FINTRZ, FGETEXP, FGETMAN
68040 precision variants: FSMOVE, FDMOVE, FSSQRT, FDSQRT, FSABS, FDABS, etc.
Control: FCMP, FTST, FMOVECR (ROM constants), FMOVE to/from FPCR/FPSR/FPIAR
Data movement: FMOVEM (predecrement/postincrement with correct mask order and register update)
Conditional: FBcc (16/32-bit displacement, all 32 conditions), FScc, FDBcc, FTRAPcc
State save: FSAVE, FRESTORE (proper idle frame format per CPU)
80-bit extended precision: Proper ExtendedToDouble/DoubleToExtended conversion
FPIAR updated on every FPU instruction
FINT respects FPCR rounding mode (nearest/zero/-inf/+inf)

## MMU — Implemented (68030 page table walker + 68040 stubs)

Full 68030 page table walker (`MmuTranslator.cs`):
- TC register parsing (E, SRE, PS, IS, TIA, TIB, TIC)
- CRP/SRP root pointer selection (supervisor vs user)
- 3-level page table walk with variable bit widths
- Descriptor type checking (DT=00 invalid, 01 page, 10 valid-4byte, 11 valid-8byte)
- Physical address extraction from page descriptor
- Bus error on invalid descriptor
- Transparent Translation Register (TTR) matching
- PTEST with full MMUSR population (R, B, T bits)
- Hooked into ALL MemoryAccess read/write methods

PMOVE: TC, SRP (64-bit), CRP (64-bit), TT0, TT1, MMUSR
PFLUSH: Accepted (no ATC cache to flush in emulation)
PTEST: Real translation test with MMUSR result

68040: PFLUSH/PFLUSHA/PFLUSHN short forms, PTESTR/PTESTW short forms
68040 MOVEC: TC, ITT0/ITT1, DTT0/DTT1, URP, SRP, MMUSR

## Control Registers (MOVEC) — Complete

| Register | 68010 | 68020 | 68030 | 68040 |
|---|---|---|---|---|
| SFC/DFC | ✓ | ✓ | ✓ | ✓ |
| VBR | ✓ | ✓ | ✓ | ✓ |
| USP | ✓ | ✓ | ✓ | ✓ |
| CACR | — | ✓ (mask 0x0F) | ✓ (mask 0x3F13) | ✓ (full 32-bit) |
| CAAR | — | ✓ | ✓ | ILLEGAL |
| MSP/ISP | — | ✓ | ✓ | ✓ |
| TC | — | — | — | ✓ |
| ITT0/ITT1 | — | — | — | ✓ |
| DTT0/DTT1 | — | — | — | ✓ |
| MMUSR | — | — | — | ✓ |
| URP/SRP | — | — | — | ✓ |

## Exception Handling — Complete

- Format $0: Normal 4-word frame (group 1/2 exceptions)
- Format $1: Throwaway frame on MSP when M=1 (interrupts + exceptions)
- Format $2: 6-word instruction exception frame (CHK, TRAPV, DivByZero, Trace)
- Format $8: 29-word 68010 bus error frame (validated on Sun-2)
- Format $B: 46-word 68020 long bus fault frame
- MSP/ISP stack selection on exception entry
- M-bit clearing on exception/interrupt entry
- VBR-relative vector lookup

## Status Register — Complete

- T1 trace: Full implementation (trace after every instruction)
- T0 trace-on-flow-change: Implemented (detects non-sequential PC after instruction)
- M bit: MSP/ISP switching in RegisterAccess, SetSR, ExceptionHandling
- All flag fields: Musashi-style individual fields

## Division — Per Motorola PRM

- DIVS 0x80000000/-1 (word): Overflow, register unchanged, V=1
- DIVSL INT_MIN/-1 (long): Overflow, register unchanged, V=1
- DIVU/DIVS overflow N flag: CPU-level specific (68000 undefined, 68020 from dividend, 68040 unchanged)

## CPU Level Isolation — Tested

- 68020 instructions illegal on 68000/010
- 68040 instructions (MOVE16, CINV, CPUSH) trigger Line-F on pre-040
- CALLM/RTM accepted on 68020/030, illegal on 68040
- CAAR accepted on 68020/030, illegal on 68040
- TC/ITT/DTT/URP/SRP accepted on 68040 only
- CACR write mask varies by CPU level
- FPU instructions require FpuEnabled (Line-F if disabled)
- MMU instructions require 68030+ (Line-F on 68020)

## Test Summary

828 unit tests across 12 test files, 0 failures.

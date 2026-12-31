# RetroCore.CPU.SPARC

SPARC CPU emulator supporting v7, v8, and v9 architectures for the RetroCoreLabs emulation ecosystem.

## CPU Variants

| Level | Chip | Architecture | Register Windows | Speed | Machine |
|-------|------|-------------|-----------------|-------|---------|
| MB86900 | Fujitsu MB86900 | SPARC v7 | 7 | 20 MHz | SPARCstation 1 (Sun-4/60) |
| CY7C601 | Cypress CY7C601 | SPARC v8 | 8 | 40 MHz | SPARCstation 2 (Sun-4/75) |
| STP1030 | Sun UltraSPARC I | SPARC v9 (64-bit) | 8 | - | No machine yet |
| STP1031 | Sun UltraSPARC II | SPARC v9 (64-bit) | 8 | - | No machine yet |

### v7 (MB86900)
Base SPARC instruction set. No hardware multiply/divide (uses MULScc multiply step). 7 register windows. Used by SPARCstation 1.

### v8 (CY7C601)
Adds hardware multiply/divide (UMUL, SMUL, UDIV, SDIV with cc-setting variants), SWAP atomic instruction, 8 register windows. Used by SPARCstation 2.

### v9 (STP1030/STP1031)
64-bit architecture. Adds MULX/UDIVX/SDIVX (64-bit), BPcc/BPr (predicted branches), MOVcc/MOVr (conditional moves), POPC (population count), CASA/CASXA (compare-and-swap), SLLX/SRLX/SRAX (64-bit shifts), CCR with separate ICC/XCC, PSTATE replaces PSR, trap levels (TL), privileged registers (RDPR/WRPR). No machine uses these yet.

## Instruction Set

| Category | Instructions | Count |
|----------|-------------|-------|
| Arithmetic | ADD, ADDcc, ADDX/ADDC, ADDXcc/ADDCcc, SUB, SUBcc, SUBX/SUBC, SUBXcc/SUBCcc, TADDcc, TADDccTV, TSUBcc, TSUBccTV, MULScc | 13 |
| Logical | AND, ANDcc, ANDN, ANDNcc, OR, ORcc, ORN, ORNcc, XOR, XORcc, XNOR, XNORcc | 12 |
| Shift | SLL, SRL, SRA (+ SLLX, SRLX, SRAX for v9) | 3-6 |
| Multiply/Divide (v8+) | UMUL, UMULcc, SMUL, SMULcc, UDIV, UDIVcc, SDIV, SDIVcc | 8 |
| Multiply/Divide (v9) | MULX, UDIVX, SDIVX | 3 |
| Load/Store | LD, LDUB, LDUH, LDD, LDSB, LDSH, ST, STB, STH, STD, LDSTUB, SWAP | 12 |
| Load/Store Alt Space | LDA, LDUBA, LDUHA, LDDA, STA, STBA, STHA, STDA, LDSBA, LDSHA, LDSTUBA, SWAPA | 12 |
| Load/Store (v9) | LDX, STX, CASA, PREFETCH | 4 |
| Branch | Bicc (16 conditions), FBfcc (16 conditions), CALL, JMPL, RETT | 5 |
| Branch (v9) | BPcc, BPr, FBPfcc | 3 |
| Floating Point | FADDs/d, FSUBs/d, FMULs/d, FDIVs/d, FSQRTs/d, FMOVs, FNEGs, FABSs, FSMULd, FiTOs/d, FsTOi/d, FsTOd, FdTOs, FCMPs/d, FCMPEs/d, LDF, LDDF, STF, STDF, LDFSR, STFSR | 20+ |
| System | RDASR/RDY, WRASR/WRY, RDPSR, WRPSR, RDWIM, WRWIM, RDTBR, WRTBR | 8 |
| System (v9) | RDPR, WRPR | 2 |
| Control | SAVE, RESTORE, Ticc (16 conditions), FLUSH, NOP, SETHI, UNIMP | 7 |
| Control (v9) | MOVcc, MOVr, POPC | 3 |
| Coprocessor | CPop1, CPop2, LDC, STC, etc. (all trap as cp_disabled) | 10 |

The FPU is chosen per machine with `SPARCCpu.Fpu`. `SparcFpuModel.MicroSparc` is the TMS390S10
microSPARC FPU: IEEE 754 arithmetic in integers with all four rounding directions and the five
exceptions (`Ieee754`), the microSPARC NaN results, FsMULd and quad precision trapping as
unimplemented, and the 1-entry deferred trap queue with STDFQ (`SparcFpu`). `MicroSparc2` is the FPU of the
microSPARC-II, and `Cy7C602` the Cypress FPU of the SPARCstation 2: it leaves denormalized numbers
and NaNs to software and never raises underflow. `SuperSparc` is the FPU of the SuperSPARC
(SPARCstation 10 and 20): it does everything itself, finds underflow after rounding, runs FsMULd, and
takes a sequence error at the instruction that causes it. The default,
`SparcFpuModel.HostFloat`, uses host floats and keeps no IEEE exceptions.

The cycle costs `ExecuteOne` returns are chosen with `SPARCCpu.Timing`: `SparcTimingModel.L64801`
(SPARCstation 1), `CY7C601` (SPARCstation 2), `MicroSparc` (the TMS390S10 integer unit, guide
Table 2.0) and `MicroSparc2` (User's Manual Table 5, with folded branches and the waits on the
floating-point queue; `SPARCCpu.BranchFolding` reads the BF bit of the MMU), each from its data sheet; the default charges one clock per instruction. Memory and
bus wait states are added by the machine.

## Architecture

### Inherits the canonical `CpuBase`

`SPARCCpu` derives from `RetroCore.CPU.Base.CpuBase`, so any
`MachineBase`-derived machine can hold it directly. The CPU sets
`Endian.BigEndian` and a 32-bit `AddressMask`, calls `base.Reset()` from its
override, and routes external interrupts through its existing
`RaiseInterrupt(int level)` / `ClearInterrupt()` overloads — SPARC's trap
model is internal (PSR.PIL / WIM / `SpcFlags`), so the inherited IRQ-bitfield
defaults are unused.

### Dual register surface

`SPARCRegisters : RegistersBase` carries the hot-path `CpuState` as a public
mutable struct field (the Musashi-style packed-state layout proven on the
8080 port). Instruction handlers continue accessing state through their
`ref CpuState` parameter; the `[Register]`-decorated property wrappers on
`SPARCRegisters` exist purely so the debugger UI and reflection-based
register-info pickers see every architectural register through one consistent
API (PC, nPC, PSR, WIM, TBR, Y, CWP, FSR, %g0–%g7, %o0–%o7, %l0–%l7, %i0–%i7,
%f0–%f31, plus the v9 special registers — 80+ total).

### Tracing

Two parallel paths, both fully gated when off:

- **`IsTracing` / `OnTraceLine`** — SPARC-shaped per-instruction trace line
  with PSR/PSTATE flags + g1–g7 + outs. Cheap to wire from tests.
- **`Tracer` / `TracingEnabled` (`ICpuTracer`)** — canonical CpuBase hook
  fired Before / After every retired instruction so generic
  `DisassemblyTracer` subclasses, ring-buffer recording, and CpuBase's trace
  file all work without per-CPU plumbing.

### Generated code

`CpuOptions.Jit` lets the CPU run its instructions as x86-64 code it makes itself, on x86-64 Windows and
Linux. Automatic means on for Linux and off for Windows, where it has not been tried yet. A machine that
uses it calls `RunAhead(most)` before each `ExecuteOne()`; it runs as many
instructions as there is code for and gives their number, or 0 when the next one is for
`ExecuteOne()`. The program cannot see the difference: registers, windows, traps, memory and clocks
are the same after every instruction.

- **What it needs.** A Version 7 or 8 CPU with eight register windows that charges one clock per
  instruction, and a machine that gives it windows on its caches (`CpuState.FetchWindow`,
  `CpuState.DataWindow`), as the SuperSPARC machines do. Anywhere else, and on a computer that gives
  no memory for code, the CPU runs without it, and `RunsAs.Why` says so. The machine calls `Use` after it
  has given the windows.
- **What is translated.** 32-byte blocks of eight instructions, after they have run a few times:
  arithmetic but SUBXcc, tagged and MULScc; logic; shifts; UMUL and SMUL; SETHI; RDY and WRY; SAVE and
  RESTORE; the integer branches, CALL and JMPL with their delay slots; and the integer loads and
  stores that hit the data window.
- **What is not.** Everything else runs in the CPU's own routine: a load or store the window does not
  hold, a misaligned address, window overflow and underflow, privileged instructions, floating
  point, alternate spaces, atomics and FLUSH. Generated code stops in front of such an instruction,
  so a trap sees PC, nPC and the registers as they should be.
- **Changed code.** Generated code goes to a block only while the fetch window holds it, and the
  eight words are compared each time the window opens on it. A new page table, a store to an
  instruction, or another process at the same addresses all close the window.
- **Debugging.** With a breakpoint, a register or memory watch, or a trace, every instruction goes
  through `ExecuteOne()` from the next one on. A client that only looks on leaves generated code
  running: the code then notes the instructions it runs, so the list of the last 256 is the same as
  without it. When a client connects or leaves, all generated code is made again, so nothing is paid
  while there is none. A client that connects while the program runs finds the list starting up to
  4096 instructions later. Calls and returns are reported to the debugger's call stack in both ways.
- **At the end of a block.** When the window does not hold the next block, the machine's memory path is
  asked once whether its instruction cache holds it (`ISparcMemoryPath.TryOpenFetchWindow`), and
  generated code goes on. What the cache cannot answer by itself is fetched by `ExecuteOne()`, over the
  bus. One call runs at most 4096 instructions.

`SparcBlockTranslator` makes the code, `SparcJit` keeps it; the assembler and the code memory are
those of `RetroCore.NativeCode`, which the RISC-V CPU uses too.

### Pattern B NuGet Package
Standalone library that builds on the lean RetroCore `CpuBase`. Uses
`ref CpuState` mutable struct for zero-allocation hot paths.

### Performance baseline

A 1-million-instruction tight NOP-loop perf gate
(`SPARCPerfTests.Perf_TightNopLoop_MeetsFloorAndRecordsHistory`) appends each
run to `perf/perf-history.jsonl`. The only hard assertion is the
machine-agnostic floor of `> 1,000,000 instr/sec`; processor-local median
drift is reported but never fails the build. Typical Release throughput on
commodity x64 is **~30–35 M instr/sec** for the SPARC v7 dispatcher.

### Key Components

| File | Purpose |
|------|---------|
| `src/SPARCCpu.cs` | Main CPU class — `ExecuteOne()`, `Reset()`, interrupt handling |
| `src/CpuState.cs` | Mutable struct — PC, NPC, PSR, registers, flags, Y, TBR, WIM |
| `src/DispatchTable.cs` | Two-level dispatch: op[31:30] → op3/op2 → handler delegate |
| `src/InstructionFormatter.cs` | Disassembler — CPU-level aware (v8 names for v7/v8, v9 names for v9) |
| `src/FieldExtract.cs` | Instruction bit field extraction (op, op2, op3, rd, rs1, rs2, simm13) |
| `src/RegisterAccess.cs` | Windowed register file access (g0-g7, o0-o7, l0-l7, i0-i7) |
| `src/ConditionCodes.cs` | ICC/XCC/FCC evaluation for all 16 branch conditions |
| `src/ExceptionHandling.cs` | Trap dispatch — v7/v8 (TBR) and v9 (TBA/TL) |
| `src/SPARCCpu.Jit.cs`, `src/SparcJit.cs`, `src/SparcBlockTranslator.cs` | Generated x86-64 code |
| `src/MemoryAccess.cs` | Bus read/write with ActiveASI side-channel |
| `src/Instructions/*.cs` | Instruction handlers (12 files) with `[Opcode]` attributes |
| `src/SPARCCpu.Trace.cs` | Execution tracing with register snapshots |

### Instruction Dispatch
- Primary dispatch by `op` field (bits 31:30): 4 entries
- Secondary dispatch by `op3` (bits 24:19) for ALU (op=10) and Memory (op=11): 64 entries each
- Secondary dispatch by `op2` (bits 24:22) for Format 2 (op=00): 8 entries
- Two-pass registration: base-level handlers first, then v8/v9 overrides
- `[Opcode]` attribute-driven with `CpuLevel` gating

### Register Windows
SPARC uses overlapping register windows. Each window has 24 registers:
- **Ins** (i0-i7): parameters from caller (= caller's outs)
- **Locals** (l0-l7): local variables
- **Outs** (o0-o7): parameters to callee (= callee's ins)

`SAVE` decrements CWP (new window), `RESTORE` increments CWP. Window overflow/underflow traps when WIM bit is hit.

### Disassembler
CPU-level aware naming per the SPARC v8/v9 architecture manuals:

| v8 Name | v9 Name | Same encoding? |
|---------|---------|:-:|
| addx | addc | Yes |
| addxcc | addccc | Yes |
| subx | subc | Yes |
| subxcc | subccc | Yes |
| ld | lduw | Yes |
| st | stw | Yes |
| rett | return | Yes |

FPop instructions show proper mnemonics (fadds, fsubs, fmuls, fcmps, etc.) instead of generic opf codes. Synthetic instructions detected: mov, clr, not, neg, inc, dec, cmp, tst, btst, ret, retl.

## Sun-4c MMU

The Sun-4 machine (`MachineSun4Memory.cs`) includes a full Sun-4c SPARC Reference MMU:

| Feature | Details |
|---------|---------|
| Translation | Two-level: segment map -> PMEG -> PTE -> physical address |
| Page size | 4 KB (12-bit offset) |
| Segment size | 256 KB (64 pages per segment) |
| PMEGs | 128 entries |
| Contexts | 8 (SS1) or 16 (SS2) |
| PTE fields | Valid, Writable, System, Non-cacheable, Page Type, Referenced, Modified, Page Frame |
| Page types | OBMEM (on-board memory), OBIO (on-board I/O at 0xF0000000+) |
| Boot mode | NOTBOOT bit in System Enable Register -- instruction fetches redirect to PROM when clear |
| ASI dispatch | 0x02=Control, 0x03=Segment map, 0x04=Page map, 0x08-0x0B=Normal, 0x0D=Flush, 0x20=MMU bypass |

### Sun MMU Compatibility Matrix

| Architecture | Machine | CPU | MMU Type | Compatibility | Notes |
|-------------|---------|-----|----------|:------------:|-------|
| Sun-4c | SPARCstation 1 | Fujitsu MB86900 | Sun-4c (PMEG-based) | Fully Supported | 8 contexts, simplest target, ideal first system |
| Sun-4c | SPARCstation 2 | Cypress CY7C601 | Sun-4c (PMEG-based) | Fully Supported | 16 contexts, same MMU model |
| Sun-4c | SPARCstation IPC | SPARC v7 | Sun-4c (PMEG-based) | Fully Supported | Minor peripheral differences |
| Sun-4c | SPARCstation IPX | SPARC v7 | Sun-4c (PMEG-based) | Fully Supported | Same MMU, faster system |
| Sun-4c | SPARCstation SLC | SPARC v7 | Sun-4c (PMEG-based) | Fully Supported | Compact "lunchbox" form factor |
| Sun-4c | SPARCstation ELC | SPARC v7 | Sun-4c (PMEG-based) | Fully Supported | Same architecture |

### QEMU Cross-Reference

The MMU implementation can be validated against QEMU's Sun-4c code:

| QEMU File | Purpose | Our Equivalent |
|-----------|---------|---------------|
| `target/sparc/mmu_helper.c` | `get_physical_address_sun4c()` — segment/page map translation | `MmuTranslate()` in `MachineSun4Memory.cs` |
| `hw/sparc/sun4c.c` | Memory map (PROM, I/O, RAM addresses) | Physical address constants in `MachineSun4Memory.cs` |
| `target/sparc/cpu.h` | `CPUSPARCState.mmuregs[]` — Context/Control registers | `_contextReg`, `_systemEnableReg` fields |

Note: QEMU's Sun-4c support is flagged as "experimental" compared to Sun-4m, but the MMU logic in `mmu_helper.c` is functionally complete for the Sun-4c register set.

### Practical Emulator Target Summary

| Category | Status |
|----------|--------|
| Sun-4c MMU correctness | Complete |
| Suitable first machine | SPARCstation 1 |
| Fully supported machine class | All Sun-4c systems (SS1, SS2, IPC, IPX, SLC, ELC) |
| Next architectural step | Sun-4m (SRMMU) — used by SS-5, SS-10, SS-20. |
| UltraSPARC support | Requires completely new MMU (TSB/TLB, not PMEG-based) |

## Usage

```csharp
using RetroCore.CPU.SPARC;

// Create a v8 CPU (SPARCstation 2)
ISystemBus bus = /* your memory implementation */;
var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
cpu.Reset();

// Generated code: automatic unless the options say otherwise (RetroCore.CPU.Base)
cpu.Use(new CpuOptions { Jit = CpuJit.Off });
CpuRunsAs now = cpu.RunsAs;      // the timing, the state of the JIT, and why it is off if it was asked for

// Execute instructions
cpu.ExecuteOne();

// Access state
uint pc = cpu.State.PC;
uint psr = cpu.State.PSR;

// Disassemble
string asm = InstructionFormatter.Disassemble(pc, instruction, cpu.Level);
```

## Test Suite

926 tests across 22 test files covering all instruction categories:

| File | Tests | Category |
|------|-------|----------|
| ArithmeticTests + ArithmeticFullTests | 72 | ADD/cc, ADDX/cc, SUB/cc, SUBX/cc, TADDcc/TV, TSUBcc/TV, MULScc |
| ArithmeticExhaustiveTests | 21 | Overflow/underflow edge cases |
| LogicalFullTests | 45 | AND/cc, ANDN/cc, OR/cc, ORN/cc, XOR/cc, XNOR/cc |
| ShiftFullTests | 31 | SLL, SRL, SRA |
| MultiplyDivideTests + MultiplyDivideFullTests | 51 | UMUL/cc, SMUL/cc, UDIV/cc, SDIV/cc, MULX, UDIVX, SDIVX |
| LoadStoreTests + LoadStoreFullTests | 51 | LD, LDUB, LDUH, LDD, LDSB, LDSH, ST, STB, STH, STD, LDSTUB, SWAP |
| LoadStoreAltFullTests | 52 | Alt space instructions, ASI propagation, alignment traps, privilege traps |
| BranchTests + BranchFullTests | 124 | All 16 Bicc, all 16 FBfcc, CALL, JMPL, RETT, Ticc, SAVE/RESTORE, delay slots |
| FloatingPointTests + FloatingPointFullTests | 71 | Single + double precision, FCMPs->FBfcc integration, FP load/store |
| MicroSparcFpuTests | 34 | microSPARC FPU: deferred trap and queue, sequence errors, rounding directions, overflow, underflow, NaN results, round to nearest against IEEE 754 for 200,000 random operand pairs |
| Cy7C602FpuTests | 20 | CY7C602 FPU: unfinished operations, non-standard mode, FSR version and fields, trapped exceptions |
| MicroSparc2TimingTests | 59 | microSPARC-II clocks: Table 5, folded and unfolded branches, interlocks, and the floating-point examples of pages 29 and 30 |
| MicroSparcTimingTests | 45 | microSPARC integer unit cycle costs: Table 2.0 rows, multiply 19, divide 39 or 6 on overflow, load and special register interlocks |
| SystemTests + SystemFullTests | 48 | RDY, RDPSR, RDWIM, RDTBR, WRY, WRPSR, WRWIM, WRTBR, v9 RDPR/WRPR |
| V9Tests + V9InstructionFullTests | 69 | BPcc, BPr, MOVcc, MOVr, POPC, CASA, MULX, UDIVX, SDIVX, LDX, STX, SLLX/SRLX/SRAX |
| RegisterTests + RegisterWindowExhaustiveTests | 21 | Window overlap, WIM traps, SAVE/RESTORE boundaries |
| ConditionCodeExhaustiveTests | 6 | All 256 combinations (16 conditions x 16 NZVC flag states) |
| TrapTests + TrapExhaustiveTests | 20 | All 128 software traps, 15 interrupt levels, PIL masking |
| DelaySlotTests | 6 | Branch + delay slot interaction, annul bit |
| DisassemblerTests + DisassemblerExhaustiveTests | 45 | v8/v9 mnemonics, FPop names, all op3 values |
| BugRegressionTests | 13 | Previously found bugs (SUBXcc, FBfcc annul, POPC) |
| GhidraComparisonTests | 19 | Validation against Ghidra disassembler output |

## Building

```bash
dotnet build RetroCore.CPU.SPARC.sln
dotnet test RetroCore.CPU.SPARC.sln
```

## Reference Documentation

| Document | Location |
|----------|----------|
| SPARC v8 Architecture Manual | *The SPARC Architecture Manual, Version 8*, SPARC International, Inc., revision SAV080SI9308. Kept outside the repository. |
| SPARC v9 Architecture Manual | *The SPARC Architecture Manual, Version 9*, SPARC International, Inc. (editors David L. Weaver and Tom Germond), PTR Prentice Hall 1994, SAV09R1459912, ISBN 0-13-825001-4. Kept outside the repository. |
| UltraSPARC User Manual | *UltraSPARC IIi User's Manual*, Sun Microelectronics (Sun Microsystems), 1999, part number 805-0087-02. Kept outside the repository. |
| SPARC Assembly Reference | *SPARC Assembly Language Reference Manual*, SunSoft (Sun Microsystems), 1995. Kept outside the repository. |
| The Sun-4c memory management unit | `docs/sun4c_mmu_port_plan.md` |
| Ghidra SPARC Processor | `$GHIDRA_HOME\...\Processors\Sparc\data\languages\SparcV9.sinc` |

## License

MIT License - see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.SPARC
```

<!-- END nuget-template-sections -->

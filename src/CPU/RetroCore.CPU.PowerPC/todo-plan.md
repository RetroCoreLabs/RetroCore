# PowerPC CPU Emulator - Implementation Plan

**Package:** `RetroCore.CPU.PowerPC`
**Location:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.PowerPC\`
**Architecture:** NuGet Pattern B (ref CpuState struct, two-level dispatch, [Opcode] attributes)
**Reference:** `E:\Dev\Emulators\68k\macemu_new\docs\powerpc_cpu_emulation_reference.md`
**Design Skill:** `retrocore-cpu-design` (see `C:\Users\ronny\.claude\skills\retrocore-cpu-design\skill.md`)

## Current Stats (2026-03-23)
- **182 unique instruction mnemonics** implemented
- **218 unit tests**, all passing
- **29 source files** (4424 lines)
- **24 test files** (3111 lines)
- Disassembler with simplified mnemonics
- CPU tracing with configurable output
- Register dump for debugging

## Status Key
- [ ] Not started
- [x] Completed
- [~] In progress

---

## Phase 0: Project Scaffolding ✅
**Goal:** Create project structure, build infrastructure, verify it compiles.

- [x] Create solution file `RetroCore.CPU.PowerPC.sln`
- [x] Create `src/RetroCore.CPU.PowerPC.csproj`
- [x] Create `tests/RetroCore.CPU.PowerPC.Tests.csproj`
- [x] Create `docs/README.md` for NuGet package
- [x] Create `Directory.Build.props` importing from `_shared`
- [x] Create `global.json`, `nuget.config`
- [x] Verify solution builds clean with `dotnet build`

---

## Phase 1: Core State and Infrastructure ✅
**Goal:** CpuState struct, register access, memory access, basic CPU wrapper.

### 1.1 CPU Level Enum
- [x] Create `CpuLevel.cs`
  ```
  PPC601, PPC603, PPC604, G3_750, G4_7400, G4_7450, G5_970
  ```
- [x] Feature flags per level (HasAltiVec, Has64Bit, etc.)

### 1.2 CpuState Struct
- [x] Create `CpuState.cs` - mutable struct with public fields
  - [ ] GPR0-GPR31 (32 x uint, contiguous for Unsafe.Add)
  - [ ] FPR0-FPR31 (32 x double or ulong union)
  - [ ] VR0-VR31 (32 x 128-bit vector, aligned - use 4x uint per register)
  - [ ] PC (uint)
  - [ ] LR, CTR (uint)
  - [ ] CR (uint - 8 x 4-bit fields)
  - [ ] XER (uint - SO, OV, CA, ByteCount)
  - [ ] FPSCR (uint)
  - [ ] MSR (uint)
  - [ ] VSCR (uint), VRSAVE (uint)
  - [ ] SRR0, SRR1 (uint)
  - [ ] SPRG0-3 (uint)
  - [ ] SDR1 (uint)
  - [ ] TBL, TBU (uint) - time base
  - [ ] PVR (uint, read-only)
  - [ ] ISystemBus Bus reference
  - [ ] int Cycles (for CYCLE_ACCURATE)
  - [ ] long TotalCycles
  - [ ] uint IR (current instruction word)
  - [ ] CpuLevel Level
  - [ ] int SpcFlags (interrupt pending, halt, etc.)

### 1.3 Register Access
- [ ] Create `RegisterAccess.cs`
  - [ ] `ReadGPR(ref CpuState, int reg)` using Unsafe.Add
  - [ ] `WriteGPR(ref CpuState, int reg, uint value)`
  - [ ] `ReadGPR_or_0(ref CpuState, int reg)` - returns 0 for R0
  - [ ] `ReadFPR(ref CpuState, int reg)` (double)
  - [ ] `WriteFPR(ref CpuState, int reg, double value)`
  - [ ] `ReadVR(ref CpuState, int reg)` (128-bit)
  - [ ] `WriteVR(ref CpuState, int reg, ...)`
  - [ ] `ReadCRField(ref CpuState, int field)` (4-bit)
  - [ ] `WriteCRField(ref CpuState, int field, int value)`
  - [ ] `ReadSPR(ref CpuState, int spr)` / `WriteSPR`
  - [ ] All with `[MethodImpl(AggressiveInlining)]`

### 1.4 Memory Access
- [ ] Create `MemoryAccess.cs`
  - [ ] Big-endian byte ordering
  - [ ] `FetchInstruction(ref CpuState)` - read 32-bit word at PC, advance PC
  - [ ] `ReadByte/Half/Word(ref CpuState, uint addr)`
  - [ ] `WriteByte/Half/Word(ref CpuState, uint addr, value)`
  - [ ] Byte-reversed variants (LHBRX, LWBRX, etc.)
  - [ ] Alignment checking (optional based on CPU level)

### 1.5 CPU Wrapper
- [ ] Create `PowerPCCpu.cs` - public class
  - [ ] `CpuState _state` field
  - [ ] `ref CpuState State` property
  - [ ] `OpHandler[] _dispatchTable` (65536 entries for primary+XO dispatch)
  - [ ] `ExecuteOne()` / `ExecuteOneSafe()` / `ExecuteMany(int cycles)`
  - [ ] `Reset()` - load PC from reset vector
  - [ ] Interrupt handling (external interrupt, decrementer, system call)
  - [ ] NOTE: PPC has 6-bit primary opcode (64 entries), but extended opcodes vary.
    Consider two-level dispatch: primary[64] → secondary[1024] for X/XO forms

### 1.6 Dispatch Table
- [ ] Create `OpcodeAttribute.cs` for PowerPC
  ```csharp
  [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 266, Mnemonic = "ADD",
          Cpu = CpuLevel.PPC601, Form = InstructionForm.XO)]
  ```
- [ ] Create `OpHandler.cs`: `delegate void OpHandler(ref CpuState cpu, uint opcode)`
  - NOTE: PowerPC uses 32-bit instructions (not 16-bit like 68K)
- [ ] Create `DispatchTableBuilder.cs`
  - Primary dispatch by bits 0-5 (64 entries)
  - Secondary dispatch by extended opcode (varies per form)
  - Two-level: `_primaryTable[64]` → handler or sub-table lookup

### 1.7 Tests
- [x] `RegisterTests.cs` - GPR, FPR, CR field read/write (12 tests)
- [x] `MemoryAccessTests.cs` - big-endian byte ordering (via LoadStoreTests)
- [x] Verify Phase 1 compiles and all tests pass
- [x] `PPCEncoder.cs` - Helper for correct instruction encoding in tests

---

## Phase 2: Integer ALU Instructions ✅
**Goal:** All integer arithmetic, logical, shift/rotate instructions.

### 2.1 Condition Code Helpers
- [ ] Create `ConditionCodes.cs`
  - [ ] `RecordCR0(ref CpuState, uint result)` - set LT/GT/EQ/SO
  - [ ] `EvaluateBO(ref CpuState, int bo, int bi)` - branch condition evaluation
  - [ ] XER SO/OV/CA helpers

### 2.2 Integer Arithmetic (22 instructions)
- [ ] ADD, ADDC, ADDE, ADDME, ADDZE (with OE and Rc variants)
- [ ] ADDI, ADDIC, ADDIC., ADDIS
- [ ] SUBF, SUBFC, SUBFE, SUBFME, SUBFZE (with OE and Rc)
- [ ] SUBFIC
- [ ] NEG (with OE and Rc)
- [ ] MULLI, MULLW, MULHW, MULHWU
- [ ] DIVW, DIVWU

### 2.3 Integer Compare (4 instructions)
- [ ] CMP, CMPI, CMPL, CMPLI

### 2.4 Integer Logical (17 instructions)
- [ ] AND, ANDC, ANDI., ANDIS.
- [ ] OR, ORC, ORI, ORIS
- [ ] XOR, XORI, XORIS
- [ ] NAND, NOR, EQV
- [ ] CNTLZW, EXTSB, EXTSH

### 2.5 Shift/Rotate (8 instructions)
- [ ] SLW, SRW, SRAW, SRAWI
- [ ] RLWIMI, RLWINM, RLWNM
- [ ] Mask computation from MB/ME fields

### 2.6 Tests
- [x] Arithmetic tests with overflow, carry, flag verification (14 tests)
- [x] Logical tests with Rc=1 (CR0 update) (17 tests)
- [x] Shift/rotate tests with mask boundary cases (11 tests)
- [x] Overflow/carry tests (14 tests) including OE=1 SO sticky behavior

---

## Phase 3: Load/Store Instructions ✅
**Goal:** All memory access instructions.

### 3.1 Integer Load (22 instructions)
- [ ] LBZ/LBZU/LBZUX/LBZX (byte, zero-extend)
- [ ] LHZ/LHZU/LHZUX/LHZX (half, zero-extend)
- [ ] LHA/LHAU/LHAUX/LHAX (half, sign-extend)
- [ ] LWZ/LWZU/LWZUX/LWZX (word)
- [ ] LHBRX, LWBRX (byte-reversed)
- [ ] LWARX (load and reserve for atomic)

### 3.2 Integer Store (18 instructions)
- [ ] STB/STBU/STBUX/STBX
- [ ] STH/STHU/STHUX/STHX
- [ ] STW/STWU/STWUX/STWX
- [ ] STHBRX, STWBRX (byte-reversed)
- [ ] STWCX. (store conditional)

### 3.3 Multiple/String (6 instructions)
- [ ] LMW, STMW
- [ ] LSWI, LSWX, STSWI, STSWX

### 3.4 Tests
- [x] All addressing modes: displacement, indexed, update (14 tests in LoadStoreTests)
- [x] Byte-reversed operations (LoadStoreExtraTests)
- [x] Atomic LWARX/STWCX. reservation (3 tests)
- [x] String load/store LSWI (1 test)
- [x] Multiple load/store LMW/STMW (2 tests)

---

## Phase 4: Branch and CR Instructions ✅
**Goal:** All control flow and condition register operations.

### 4.1 Branch (4 instructions)
- [ ] B/BL/BA/BLA (unconditional)
- [ ] BC/BCL/BCA/BCLA (conditional)
- [ ] BCLR/BCLRL (branch to LR)
- [ ] BCCTR/BCCTRL (branch to CTR)
- [ ] BO field decoding (CTR decrement, condition test, prediction)

### 4.2 CR Operations (12 instructions)
- [ ] MCRF, MCRXR, MFCR, MTCRF
- [ ] CRAND, CRANDC, CREQV, CRNAND, CRNOR, CROR, CRORC, CRXOR

### 4.3 System Instructions
- [ ] SC (system call)
- [ ] MFSPR, MTSPR (all SPR registers)
- [ ] MFMSR (if supervisor mode needed)
- [ ] MFTB (time base)

### 4.4 Cache/Sync (nop for emulation)
- [ ] SYNC, ISYNC, EIEIO (treat as NOP)
- [ ] DCBA, DCBF, DCBI, DCBST, DCBT, DCBTST, DCBZ
- [ ] ICBI

### 4.5 Tests
- [x] Branch with all BO field combinations (8 tests in BranchTests)
- [x] LR save on BL variants
- [x] CTR decrement logic (BDNZ taken/not-taken)
- [x] CR field operations (CROR, CRXOR in SystemTests)
- [x] SPR read/write (LR, CTR, XER, MSR, TBL, TBU in SystemTests)

---

## Phase 5: Floating-Point Unit ✅
**Goal:** All FPU instructions.

### 5.1 FP Load/Store (17 instructions)
- [ ] LFS/LFSU/LFSUX/LFSX (single → double conversion)
- [ ] LFD/LFDU/LFDUX/LFDX
- [ ] STFS/STFSU/STFSUX/STFSX (double → single conversion)
- [ ] STFD/STFDU/STFDUX/STFDX
- [ ] STFIWX

### 5.2 FP Arithmetic (19 instructions)
- [ ] FADD/FADDS, FSUB/FSUBS, FMUL/FMULS, FDIV/FDIVS
- [ ] FMADD/FMADDS, FMSUB/FMSUBS (fused multiply-add)
- [ ] FNMADD/FNMADDS, FNMSUB/FNMSUBS
- [ ] FRES, FRSQRTE, FSEL

### 5.3 FP Move/Convert (7 instructions)
- [ ] FMR, FABS, FNABS, FNEG
- [ ] FRSP, FCTIW, FCTIWZ

### 5.4 FP Compare/Status (8 instructions)
- [ ] FCMPU, FCMPO
- [ ] MFFS, MTFSF, MTFSFI, MTFSB0, MTFSB1, MCRFS

### 5.5 FPSCR Management
- [ ] Rounding mode application (RN field)
- [ ] Exception flag tracking
- [ ] NaN/Infinity/Denormal handling

### 5.6 Tests
- [x] Basic arithmetic: FADD, FSUB, FMUL, FDIV (4 tests)
- [x] FP move: FNEG, FABS, FMR (3 tests)
- [x] FP compare: FCMPU lt/eq/NaN (3 tests)
- [x] FP convert: FCTIWZ positive/negative (2 tests)
- [x] FP fused: FMADD (1 test)
- [x] FP single: FADDS rounding (1 test)
- [x] FP load/store: LFD, STFD, LFS, STFS (4 tests)
- [ ] Rounding modes (all 4 via MTFSF)
- [ ] FPSCR exception flags (DZ, VXSNAN, etc.)
- [ ] FRES, FRSQRTE precision
- [ ] Special values (±0, ±Inf, denormals) edge cases

---

## Phase 6: AltiVec/VMX (Optional - G4+)
**Goal:** All 120+ vector instructions. Only needed for G4/G5 emulation.

### 6.1 Vector Infrastructure
- [ ] VR register access (128-bit, 16-byte aligned)
- [ ] Element access helpers (byte, half, word, float views)
- [ ] VSCR management (NJ, SAT bits)
- [ ] MFVSCR, MTVSCR

### 6.2 Vector Load/Store (12 instructions)
- [ ] LVSL, LVSR (alignment helpers)
- [ ] LVEBX, LVEHX, LVEWX, LVX, LVXL
- [ ] STVEBX, STVEHX, STVEWX, STVX, STVXL

### 6.3 Vector Integer Arithmetic (22 instructions)
- [ ] VADDUBM/VADDUHM/VADDUWM (modulo)
- [ ] VADDUBS/VADDUHS/VADDUWS (unsigned saturate)
- [ ] VADDSBS/VADDSHS/VADDSWS (signed saturate)
- [ ] VADDCUW (carry)
- [ ] All VSUB variants (same pattern)

### 6.4 Vector Multiply (8+11 instructions)
- [ ] VMULEUB/VMULEUH/VMULESB/VMULESH
- [ ] VMULOUB/VMULOUH/VMULOSB/VMULOSH
- [ ] VMADDFP, VNMSUBFP, VMLADDUHM, VMHADDSHS, etc.

### 6.5 Vector Logical/Compare/MinMax/Average
- [ ] VAND, VANDC, VOR, VNOR, VXOR
- [ ] All VCMP variants (13 instructions)
- [ ] All VMAX/VMIN variants (14 instructions)
- [ ] All VAVG variants (6 instructions)

### 6.6 Vector Shift/Rotate/Pack/Permute
- [ ] All VSL/VSR/VSRA/VRL variants (16 instructions)
- [ ] All VPKUHUM/VPKSHSS/etc. pack variants (9 instructions)
- [ ] All VUPKHSB/etc. unpack variants (6 instructions)
- [ ] VPERM, VSEL, VSLDOI, VSPLTx, VSPLTISx (13 instructions)
- [ ] VSUM variants (5 instructions)

### 6.7 Vector Float/Convert
- [ ] VADDFP, VSUBFP, VMAXFP, VMINFP
- [ ] VREFP, VRSQRTEFP, VEXPTEFP, VLOGEFP
- [ ] VRFIM/VRFIN/VRFIP/VRFIZ
- [ ] VCFUX, VCFSX, VCTUXS, VCTSXS

### 6.8 Tests
- [ ] Per-element arithmetic with saturation boundary cases
- [ ] Float vector operations
- [ ] Permute/pack/unpack correctness
- [ ] VSCR SAT flag verification

---

## Phase 7: Exception and Interrupt Handling
**Goal:** Proper exception processing for Mac OS emulation.

- [ ] Exception vector table (0x100, 0x200, ..., 0xF20)
- [ ] SRR0/SRR1 save/restore
- [ ] System call (SC instruction → 0xC00)
- [ ] Program exception (illegal instruction → 0x700)
- [ ] External interrupt (0x500)
- [ ] Decrementer interrupt (0x900)
- [ ] FP Unavailable (0x800) - when MSR[FP]=0
- [ ] AltiVec Unavailable (0xF20) - when MSR[VEC]=0 (not officially in PPC spec but used)
- [ ] Alignment exception (0x600)
- [ ] MSR management on exception entry/exit

### Tests
- [ ] SC dispatches correctly
- [ ] Illegal instruction triggers program exception
- [ ] SRR0/SRR1 saved and restored by RFI

---

## Phase 8: MMU (Optional)
**Goal:** BAT and page table translation for full OS emulation.

- [ ] BAT register management (IBAT0-3, DBAT0-3)
- [ ] BAT address translation (block matching)
- [ ] Segment register management (SR0-SR15)
- [ ] SDR1 page table base configuration
- [ ] Page table walk (HTAB, PTE lookup)
- [ ] TLB (software, optional cache)
- [ ] Protection checking (PP bits, Ks/Kp)
- [ ] DSI/ISI exception generation on translation failure

### Tests
- [ ] BAT matching with various block sizes
- [ ] Page table lookup correctness
- [ ] Protection violations

---

## Phase 9: Integration and Validation
**Goal:** Full CPU validation, performance benchmarks, SheepShaver comparison.

### 9.1 Test Infrastructure
- [ ] SingleStepTests: **No SingleStepTests repo exists for PowerPC** as of 2025.
  Create our own comprehensive test suite:
  - [ ] Generate test vectors from SheepShaver/QEMU execution traces
  - [ ] Cross-validate against QEMU PPC user-mode emulation
  - [ ] Test every instruction with boundary values
  - [ ] Test all flag/CR combinations
- [ ] Instruction coverage report (ensure 100% of Phase 2-6 instructions tested)

### 9.2 Benchmarks
- [ ] Create `benchmarks/` project with BenchmarkDotNet
- [ ] Measure MIPS (millions of instructions per second)
- [ ] Compare CYCLE_ACCURATE vs Fast mode
- [ ] Profile hot paths, optimize dispatch

### 9.3 SheepShaver Integration
- [ ] Test harness that loads a PPC binary and compares execution with SheepShaver
- [ ] Validate against PowerPC Testsuite from SheepShaver docs

### 9.4 Documentation
- [ ] Update README.md with usage examples
- [ ] API documentation
- [ ] Supported CPU variants and feature matrix

---

## Phase 10: Mac Hardware Integration
**Goal:** Connect to Mac hardware emulation for running Mac OS.

- [ ] Create ISystemBus implementation for Mac memory map
- [ ] ROM loading (Power Mac ROMs)
- [ ] Open Firmware / boot sequence support
- [ ] SheepShaver-style native execution hooks
- [ ] Device tree / hardware description
- [ ] Interrupt controller (MPIC/OpenPIC emulation)

---

## Implementation Order Priority

1. **Phase 0** - Scaffolding (must be first)
2. **Phase 1** - Core state (foundation for everything)
3. **Phase 2** - Integer ALU (most instructions, needed for any program)
4. **Phase 3** - Load/Store (needed for memory access)
5. **Phase 4** - Branch/CR (needed for control flow)
6. **Phase 5** - FPU (needed for Mac OS)
7. **Phase 7** - Exceptions (needed for system calls)
8. **Phase 6** - AltiVec (optional, only for G4+ software)
9. **Phase 8** - MMU (optional, only for full OS emulation)
10. **Phase 9** - Validation
11. **Phase 10** - Mac integration

---

## Notes

- PPC instructions are fixed 32-bit width (simpler than 68K variable-length)
- PPC is big-endian (like 68K, unlike Z80/x86)
- The 6-bit primary opcode gives only 64 primary entries. Most instructions share primary opcode 31 (integer X/XO forms) or 4 (AltiVec). Need two-level dispatch.
- No SingleStepTests exist for PPC. We must build our own test vectors.
- Consider using QEMU PPC user-mode to generate golden test data.
- The MC68K NuGet package is the canonical reference for project structure and patterns.

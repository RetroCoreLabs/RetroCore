# SPARC CPU Emulator - Implementation Plan

## Phase 1: Research & Reference (COMPLETE)
- [x] Read all TME SPARC source files (mb86900.c, cy7c601.c, stp103x.c, sparc-impl.h, sparc-auto.h, sparc-execute.c)
- [x] Extract register definitions, instruction encoding, trap vectors, window mechanism
- [x] Create reference document: `E:\Dev\Emulators\68k\SUN\docs\sparc_cpu_emulation_reference.md`

## Phase 2: Scaffold & Core Infrastructure (COMPLETE)
- [x] NuGet package structure (sln, csproj, global.json, nuget.config, Directory.Build.props)
- [x] CpuLevel enum (MB86900/CY7C601/STP1030/STP1031)
- [x] CpuState struct with register windows (fixed arrays, WindowBase offset)
- [x] OpHandler delegate
- [x] OpcodeAttribute for dispatch registration
- [x] RegisterAccess (g0 hardwired zero, windowed access, FPR, PSR sync)
- [x] MemoryAccess (big-endian, byte/half/word/doubleword)
- [x] FieldExtract (all instruction fields: op, op2, op3, rd, rs1, rs2, simm13, disp22, etc.)
- [x] ConditionCodes (ICC evaluation, FCC evaluation, flag setting for ADD/SUB/logical)
- [x] ExceptionHandling (v7/v8 trap model, trap vectors, window overflow/underflow)
- [x] DispatchTable (two-level: op[4] -> op3/op2[64/8])
- [x] SPARCCpu wrapper (ExecuteOne with delay slot model, Reset, interrupts)
- [x] TestBus (ISystemBus implementation for unit tests)

## Phase 3: Core v7 Instructions (COMPLETE)
- [x] Arithmetic: ADD/ADDcc/ADDX/ADDXcc, SUB/SUBcc/SUBX/SUBXcc
- [x] Tagged arithmetic: TADDcc/TADDccTV, TSUBcc/TSUBccTV
- [x] MULScc (multiply step)
- [x] Logical: AND/ANDcc/ANDN/ANDNcc, OR/ORcc/ORN/ORNcc, XOR/XORcc/XNOR/XNORcc
- [x] Shift: SLL, SRL, SRA
- [x] Branch: Bicc (all 16 conditions), FBfcc, CALL, JMPL, RETT, Ticc, FLUSH
- [x] Window: SAVE, RESTORE
- [x] Format 2: SETHI/NOP
- [x] Load/Store: LD/LDUB/LDUH/LDD/LDSB/LDSH/ST/STB/STH/STD/LDSTUB
- [x] System: RDASR/WRASR(Y), RDPSR/WRPSR, RDWIM/WRWIM, RDTBR/WRTBR

## Phase 4: v8 Instructions (COMPLETE)
- [x] SWAP/SWAPA (atomic word swap)
- [x] UMUL/UMULcc (unsigned multiply)
- [x] SMUL/SMULcc (signed multiply)
- [x] UDIV/UDIVcc (unsigned divide, with saturation)
- [x] SDIV/SDIVcc (signed divide, with saturation)

## Phase 5: FPU Instructions (COMPLETE - single/double, no quad)
- [x] FPop1: FMOVs, FNEGs, FABSs
- [x] FPop1: FADDs/FADDd, FSUBs/FSUBd, FMULs/FMULd, FDIVs/FDIVd
- [x] FPop1: FSQRTs/FSQRTd
- [x] FPop1: FiTOs/FiTOd, FsTOi/FdTOi (int<->float conversions)
- [x] FPop1: FdTOs/FsTOd (precision conversions)
- [x] FPop1: FsMULd (single*single -> double)
- [x] FPop2: FCMPs/FCMPd, FCMPEs/FCMPEd (compare with/without exception)
- [x] LDF/LDDF/LDFSR/STF/STDF/STFSR/STDFQ (FP load/store)
- [ ] Quad precision (FP quad ops deferred - rarely used)

## Phase 6: Alternate Space Instructions (COMPLETE)
- [x] LDA/LDUBA/LDUHA/LDDA/STA/STBA/STHA/STDA (alternate space load/store)
- [x] LDSBA/LDSHA (signed alt space loads)
- [x] LDSTUBA/SWAPA (alternate space atomic)
- [x] Coprocessor stubs (CPop1/CPop2/LDC/STC etc. - trap as cp_disabled)
- [ ] Full ASI/MMU dispatch (deferred to machine integration)

## Phase 7: v9 Instructions (COMPLETE - core v9 ops)
- [x] XCC condition code infrastructure (SetICCXCCAdd64/Sub64/Logical64, EvaluateXCC)
- [x] BPcc (branch with prediction, 19-bit displacement, icc/xcc selection)
- [x] BPr (branch on register value: BRZ/BRLEZ/BRLZ/BRNZ/BRGZ/BRGEZ)
- [x] FBPfcc (FP branch with prediction, v9)
- [x] MOVcc (conditional move based on icc/xcc/fcc)
- [x] MOVr (conditional move based on register value)
- [x] MULX (64-bit multiply, no Y register)
- [x] SDIVX/UDIVX (64-bit signed/unsigned divide)
- [x] POPC (population count via BitOperations.PopCount)
- [x] LDX/STX (64-bit load/store)
- [x] CASA (compare-and-swap word)
- [x] PREFETCH (no-op in software emulation)
- [x] CASXA (compare-and-swap extended, 64-bit)
- [x] v9 trap model (Trap64: TL/TPC/TNPC/TSTATE/TT stacking, ReturnFromTrap64 DONE/RETRY)
- [x] v9 window model (CANSAVE/CANRESTORE/CLEANWIN, spill/fill traps via WSTATE)
- [x] RDPR/WRPR (read/write privileged registers: PSTATE/TL/TPC/TNPC/TSTATE/TT/TBA/PIL/CWP/CANSAVE/CANRESTORE/CLEANWIN/OTHERWIN/WSTATE/VER/TICK)
- [x] DONE/RETRY (return from trap)
- [x] v9 Ticc dispatches to Trap64
- [x] v9 SAVE/RESTORE with CANSAVE/CANRESTORE model
- [ ] LDXFSR/STXFSR (64-bit FSR access - using 32-bit FSR for now)
- [ ] FMOVcc/FMOVr (FP conditional move - deferred)
- [ ] MEMBAR/FLUSHW (no-op stubs present)

## Phase 8: Disassembler (COMPLETE - all v7/v8/v9 formats)
- [x] InstructionFormatter static disassembler
- [x] Format 1 (CALL) with target address
- [x] Format 2 (SETHI/NOP, Bicc, FBfcc, BPcc, BPr, FBPfcc) with annul flag
- [x] Format 3a ALU (all 64 op3 mnemonics, FPop/Ticc/RDY special cases)
- [x] Format 3b Memory (all load/store including FP and alt-space)
- [x] Register names (%g0-%g7, %o0-%o7/%sp, %l0-%l7, %i0-%i7/%fp)
- [x] Address formatting (reg+reg, reg+imm, reg-imm)

## Phase 9: Additional Tests (COMPLETE)
- [x] TrapTests: 12 tests (v7/v8 trap dispatch, privilege checks, window traps, double fault)
- [x] V9Tests: 18 tests (MULX, SDIVX, UDIVX, POPC, LDX/STX, BPcc icc/xcc, MOVcc/MOVr, CASA)
- [x] V9TrapTests: 18 tests (v9 trap model, TSTATE save/restore, DONE/RETRY, RDPR/WRPR, spill/fill, nested traps)
- [x] DisassemblerTests: 12 tests (NOP, SETHI, BA, CALL, ADD, JMPL, LD, ST, SAVE, RDY)

## Phase 10: Tracing & Polish (COMPLETE)
- [x] SPARCCpu.Trace.cs - partial class with trace support
- [x] v7/v8 trace format: PSR flags | PC | opcode | assembly | CWP + registers
- [x] v9 trace format: PSTATE/TL | PC | opcode | assembly | CWP + CCR + registers
- [x] TraceLineHandler delegate event
- [x] Zero overhead when IsTracing is false
- [x] FMOVcc (FP conditional move based on icc/xcc/fcc) added to FPop2 handler
- [x] MEMBAR handled as no-op within RDASR (rs1=15, i=1)
- [x] Delay slot comprehensive tests (6 tests)
- [x] dotnet format applied to all source files

## Test Results: 148 passed, 0 failed
- RegisterTests: 9 tests (g0 zero, globals, windowed, SAVE/RESTORE, CWP wrap)
- ArithmeticTests: 14 tests (ADD/SUB/SLL/SRL/SRA/AND/OR/XOR/XNOR with flags)
- BranchTests: 14 tests (all Bicc conditions, annul, SETHI, NOP, CALL)
- LoadStoreTests: 12 tests (all sizes, signed extension, doubleword, LDSTUB)
- MultiplyDivideTests: 11 tests (UMUL/SMUL/UDIV/SDIV with flags/saturation)
- FloatingPointTests: 15 tests (FADDs/FSUBs/FMULs/FDIVs/FMOVs/FNEGs/FABSs/FCMP/FiTOs/FsTOi/LDF/STF/FPU disabled)
- TrapTests: 12 tests (v7/v8 Ticc, privilege, window overflow/underflow, PC save, supervisor, double fault)
- V9Tests: 18 tests (MULX, SDIVX, UDIVX, POPC, LDX/STX, BPcc, MOVcc/MOVr, CASA)
- V9TrapTests: 18 tests (v9 trap stacking, TSTATE, DONE/RETRY, RDPR/WRPR, spill/fill, SAVE/RESTORE v9)
- DisassemblerTests: 12 tests (all major instruction formats)
- TraceTests: 7 tests (trace enable/disable, PC/flags/registers in output, v9 PSTATE)
- DelaySlotTests: 6 tests (branch+delay, not-taken+delay, annul, CALL+delay, JMPL+delay, sequential PC)

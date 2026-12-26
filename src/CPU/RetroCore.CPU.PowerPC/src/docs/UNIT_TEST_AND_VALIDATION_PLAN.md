# PowerPC Unit Test and CPU Validation Plan

Focus: Bring in as much as possible for unit testing and CPU validation.

---

## 1. Current Coverage

| Test File | What It Covers |
|-----------|----------------|
| `RegisterTests.cs` | GPR, CR, XER, FPR, SPR (LR, CTR) |
| `ArithmeticTests.cs` | ADDI, ADDIS, ADD, SUBF, NEG, MULLW, DIVW, CMPI (basic cases) |
| `LoadStoreTests.cs` | LWZ, LWZU, STW, STWU, LBZ, LHZ, LHA, STB, STH |
| `LoadStoreExtraTests.cs` | LWARX, STWCX, LWBRX, LHBRX, STWBRX, LMW, STMW, LSWI |
| `BranchTests.cs` | B, BL, BCLR, BC (beq, bne, bdnz) |
| `FloatingPointTests.cs` | LFD, STFD, LFS, STFS, FADD, FSUB, FMUL, FDIV, FNEG, FABS, FMR, FCMPU, FCTIWZ, FMADD, FADDS |

**Gaps:** Shift/rotate, logical (AND/OR/XOR), CR ops, string store, OE overflow, more branch BO combinations, AltiVec (if implemented), exceptions, MMU.

---

## 2. External Validation Sources

| Source | Location | Use |
|--------|----------|-----|
| **QEMU PPC user-mode** | `qemu-ppc -cpu 750` | Run PPC binary, capture state. Generate golden traces. |
| **QEMU functional tests** | `tests/functional/ppc/test_40p.py`, `test_mac.py`, `test_74xx.py` | Boot scenarios. Run on QEMU, document expected behavior. |
| **QEMU TCG tests** | `tests/tcg/ppc64/` | Mostly 64-bit. `mtfsf.c`, `byte_reverse.c` have ideas. |
| **DolphinPPCTests** | https://github.com/lioncash/DolphinPPCTests | Wii/Gekko validation. Compare emulator vs real hardware output. |
| **PowerPC Testsuite** | SheepShaver docs reference | If available, run same binary on our emulator. |
| **powerpc_cpu_emulation_reference.md** | `macemu_new/docs/` | Test patterns (Section 8), boundary values. |

---

## 3. Boundary Value Test Vectors

Use these for ALU, compare, shift, and FP tests (from powerpc_cpu_emulation_reference.md):

```csharp
public static readonly uint[] TestValues = {
    0x00000000,  // zero
    0x00000001,  // one
    0xFFFFFFFF,  // -1 / all ones
    0x80000000,  // min signed / MSB
    0x7FFFFFFF,  // max signed
    0x000000FF,  // byte max
    0x0000FFFF,  // halfword max
    0x55555555,  // alternating bits
    0xAAAAAAAA,  // alternating bits (inverse)
    0xDEADBEEF,  // recognizable pattern
};
```

**FP special values:** `±0`, `±1`, `±Inf`, `NaN`, denormals, `MIN_VALUE`, `MAX_VALUE`.

---

## 4. Instruction Coverage Matrix

Ensure every implemented instruction has at least one test. Track in a coverage report or test name convention.

**Integer arithmetic:** ADD, ADDC, ADDE, ADDME, ADDZE, SUBF, SUBFC, SUBFE, SUBFME, SUBFZE, NEG, MULLI, MULLW, MULHW, MULHWU, DIVW, DIVWU — test with OE=1 (overflow), Rc=1 (CR0).

**Shift/rotate:** SLW (shift 0, 1, 31, 32→0, 33), SRW, SRAW, SRAWI, RLWINM (MB/ME wrap), RLWIMI, RLWNM.

**Logical:** AND, ANDC, ANDI., ANDIS., OR, ORC, ORI, ORIS, XOR, XORI, XORIS, NAND, NOR, EQV, CNTLZW, EXTSB, EXTSH.

**Compare:** CMP, CMPI, CMPL, CMPLI — all CR fields (BF=0..7).

**Branch:** All BO combinations (BT, BF, BDNZ, BDZ, BDNZ+cond, BDZ+cond), BCLR, BCCTR, BL/BCL with LK.

**Load/store:** All indexed variants (LWZX, etc.), LSWX (XER byte count), STSWI, STSWX.

**FP:** FRES, FRSQRTE, FSEL, FPSCR rounding modes, FCMPO (ordered, VXVC on NaN), MFFS, MTFSF, MTFSFI.

**System:** MFSPR, MTSPR (all used SPRs), SC, MFTB.

---

## 5. Golden Trace Approach

**Concept:** Run a small PPC program on QEMU user-mode, capture (PC, instruction, GPRs, FPRs, CR, XER, memory) after each step. Replay on our emulator and compare.

**Steps:**
1. Write a minimal PPC ELF (or use `ppc.out` from Risu-style setup).
2. Run: `qemu-ppc -cpu 750 -d in_asm,cpu -D trace.log ./ppc_test`
3. Parse trace or use a small harness that single-steps and dumps state.
4. Format: `{PC:X8} {instr:X8} GPR3={val:X8} ...`
5. In C#: Load trace, run our `ExecuteOne()` at each PC, assert state matches.

**Alternative:** Use QEMU's `-singlestep` or GDB remote to single-step and dump registers. Script to extract golden JSON/YAML.

---

## 6. Exception Tests

| Exception | Trigger | Expected |
|-----------|---------|----------|
| SC (system call) | `sc` instruction | PC→0xC00, SRR0=instruction addr, SRR1=MSR |
| Program (illegal) | Unknown opcode | PC→0x700 |
| Alignment | Misaligned LW (e.g. addr=1) | PC→0x600 (if alignment check enabled) |
| FP unavailable | FP op when MSR[FP]=0 | PC→0x800 |
| External interrupt | RaiseInterrupt + MSR[EE]=1 | PC→0x500 |
| Decrementer | SPC_DECREMENTER + MSR[EE]=1 | PC→0x900 |

Test: Set up state, trigger, assert PC at vector, SRR0/SRR1 saved, MSR updated.

---

## 7. Test Infrastructure Additions

### 7.1 `TestValues` and `FPTestValues` (shared constants)

```csharp
// tests/TestVectors.cs
public static class TestVectors
{
    public static readonly uint[] U32 = { 0, 1, 0xFFFFFFFF, 0x80000000, 0x7FFFFFFF, 0x000000FF, 0x0000FFFF, 0x55555555, 0xAAAAAAAA, 0xDEADBEEF };
    public static readonly double[] FP64 = { 0, 1, -1, double.PositiveInfinity, double.NegativeInfinity, double.NaN };
}
```

### 7.2 `CpuStateSnapshot` (for golden compare)

```csharp
public record CpuStateSnapshot(uint PC, uint[] GPR, double[] FPR, uint CR, uint XER, uint LR, uint CTR, ...);
```

### 7.3 `ExecuteAndCapture(instructions)` helper

```csharp
CpuStateSnapshot ExecuteAndCapture(uint[] instructions, CpuState initial);
```

### 7.4 Instruction coverage report

Run all tests, emit list of `[Opcode]` handlers that were *not* exercised. Add tests for gaps.

---

## 8. QEMU Validation Workflow

1. **Build QEMU** with `--target-list=ppc-linux-user`
2. **Create minimal PPC binary**: `echo 'main: li r3,42; blr' | as -o t.o; ld t.o -o t`
3. **Single-step with GDB**: `qemu-ppc -g 1234 ./t` + GDB `stepi`, `info registers`
4. **Or use QEMU trace**: `-d in_asm,cpu` and parse
5. **Compare**: Our emulator runs same code, assert GPR3=42 at equivalent point

---

## 9. Implementation Checklist

- [x] Add `tests/TestVectors.cs` with U32 and FP64 constants
- [x] Add `ShiftRotateTests.cs` (SLW, SRW, SRAW, RLWINM, RLWIMI — some may need encoding fixes)
- [x] Add `LogicalTests.cs` (AND, OR, XOR, NAND, NOR, CNTLZW, EXTSB, EXTSH — encoding-dependent)
- [ ] Add `CR ops and CompareTests.cs` (MCRF, MFCR, MTCRF, CMP, CMPL)
- [ ] Extend `ArithmeticTests` with OE=1 overflow, SUBFC/ADDC carry
- [ ] Extend `BranchTests` with all BO values, BCCTR
- [x] Add `ExceptionTests.cs` (SC, illegal, external, decrementer)
- [ ] Add `FloatingPointEdgeTests.cs` (NaN, Inf, rounding modes, FRES, FRSQRTE)
- [ ] Add `CpuStateSnapshot` and golden trace loader (if golden files exist)
- [ ] Document instruction coverage: which [Opcode] has tests
- [ ] Script to run QEMU PPC user-mode and capture trace (optional, separate tool)

**Note:** Some new tests may fail until instruction encodings and FieldExtract bit positions are verified against the PowerPC manual. Use QEMU or a golden trace to validate encodings.

---

## 10. Reference: powerpc_cpu_emulation_reference.md Section 8

The reference lists specific test patterns for:
- R0 as 0 in RA_or_0
- ADD overflow with OE
- SUBF operand order (RB - RA)
- MULHW/MULHWU high 32 bits
- DIVW division by zero
- SLW/SRW shift ≥ 32 gives 0
- RLWINM mask MB>ME wrap-around
- Branch BO combinations
- LWARX/STWCX reservation
- FP special values, FMADD fused, FCMPU NaN handling
- AltiVec saturation, VPERM, VSCR SAT

Use these as canonical test cases.

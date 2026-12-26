# MC68020 / MC68030 Emulator Validation — Master Plan
### RetroCore · RetroCore.CPU.MC68K

> **Status as of planning:** 68000 validated (SingleStepTests), 68010 validated indirectly (Sun-2 boot),
> 68020 / 68030 implemented but insufficiently validated.
>
> **Repository:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K`
>
> **Companion document:** `motorola_68k_020_030_reference.md` — full technical reference for
> all new instructions, addressing modes, registers, and pin signals for 68020/030.
> All phase descriptions below cross-reference that document for the technical ground truth.

---

## How to Use This Document

This plan is designed to be executed **phase by phase with Claude Code** (or similar AI-assisted
development tooling). Each phase ends with a concrete deliverable. The final section of this
document contains the **Kickoff Prompt** — a self-contained prompt you paste into Claude Code
to begin Phase 1 immediately, with all context it needs.

Each phase is independently resumable. If a session ends, the next session starts from the
deliverable of the last completed phase.

---

## Table of Contents

- [Phase 1 — Codebase Analysis](#phase-1--codebase-analysis)
- [Phase 2 — Test Strategy Design](#phase-2--test-strategy-design)
- [Phase 3 — 68020/030 Feature Catalogue](#phase-3--68020030-feature-catalogue)
- [Phase 4 — C# Test Project Scaffolding](#phase-4--c-test-project-scaffolding)
- [Phase 5 — Test Case Generation](#phase-5--test-case-generation)
- [Phase 6 — Assembly Test Programs](#phase-6--assembly-test-programs)
- [Phase 7 — Validation Strategy](#phase-7--validation-strategy)
- [Kickoff Prompt](#kickoff-prompt)

---

## Phase 1 — Codebase Analysis

**Goal:** Produce a factual gap analysis of what is implemented vs. what the 68020/030 requires.
No assumptions. No invented behavior. Only what is verifiable from the source code itself.

### 1.1 Scope of Analysis

Analyze the following in the emulator source under
`RetroCore.CPU.MC68K`:

| Area | What to look for |
|---|---|
| Instruction decoder | How opcodes are dispatched (table, switch, pattern match) |
| Execution pipeline | Whether 68020-specific multi-stage pipeline behavior is modelled |
| Addressing mode handler | Whether all 18 modes (incl. memory indirect, scaled index) are routed |
| Exception handler | Whether 68020 format words and extended stack frames are written correctly |
| MMU | Whether 68030 PMMU is present, stubbed, or absent |
| Instruction tables | Which CPU level each instruction is tagged to (68000/010/020/030) |
| Control registers | Whether CACR, CAAR, MSP, ISP, VBR are implemented |
| Status register | Whether M bit and T1:T0 dual trace bits are handled |

### 1.2 Deliverable — Gap Analysis Table

After analysis, produce a table in this exact format (to be populated by Claude Code):

```
| Instruction / Feature | CPU Level | Status | Missing Behavior | Risk |
|---|---|---|---|---|
| BFEXTU | 68020 | Partial | Cross-byte-boundary fields not handled | High |
| CALLM | 68020 | Missing | Not implemented | Medium |
| Memory indirect post-indexed | 68020 | Unknown | Not verified | High |
| CAS2 | 68020 | Partial | Atomic bus cycle (RMC pin) not modelled | Low |
| MMU PMOVE | 68030 | Missing | 68030 MMU not implemented | Medium |
| SR M-bit | 68020 | Unknown | ISP/MSP selection not verified | High |
```

Status values: `Implemented` · `Partial` · `Missing` · `Unknown`
Risk values: `Critical` (boot/crash risk) · `High` (wrong result, silent) · `Medium` · `Low`

### 1.3 Phase 1 Exit Criteria

- [ ] Every 68020 instruction from the reference document appears in the gap table
- [ ] Every 68020 addressing mode (modes 7–15) appears in the gap table
- [ ] All 68030 MMU instructions appear (PFLUSH, PLOAD, PMOVE, PTEST)
- [ ] All new control registers appear (CACR, CAAR, MSP, ISP, TT0, TT1, TC, CRP, SRP)
- [ ] Table is exported as `gap_analysis.md` in the test project root

---

## Phase 2 — Test Strategy Design

**Goal:** Define the complete testing model before writing a single test. This phase produces
a strategy document — not code.

### 2.1 Test Categories

The following eight categories must each have their own test class in the final project:

| Category | Description | Example scenarios |
|---|---|---|
| **Instruction correctness** | Opcode result and flags for every 68020/030 instruction | BFEXTU on all widths 1–32 |
| **Addressing modes** | EA computation for all 18 modes, especially modes 8–15 | Memory indirect pre/post-indexed with all displacement sizes |
| **Exception behavior** | Correct vector, correct stack frame format, correct PC saved | Divide-by-zero, privilege violation, CHK2 trap |
| **Privileged instructions** | Fault in user mode, succeed in supervisor mode | MOVEC, RESET, STOP, RTE, MOVES |
| **Stack and frame handling** | Correct return address, frame word, SP adjustment | BSR.L, LINK, UNLK, RTD |
| **Self-modifying code** | Instruction cache invalidation semantics | Write to code page, re-execute |
| **Alignment behavior** | Unaligned word/longword access succeeds (68020, not 68000) | MOVE.L to odd address |
| **MMU (68030 only)** | PFLUSH/PLOAD/PMOVE/PTEST correctness where MMU is present | TC register enable, CRP load |

### 2.2 Test Granularity Model

Three levels of test, all co-existing:

```
Level 1 — Single-step tests (mirrors existing SingleStepTests for 68000)
  - Set up registers and memory
  - Execute exactly ONE instruction
  - Assert all registers and all five condition code bits

Level 2 — Multi-instruction sequences
  - Execute 2–10 instructions that have behavioral dependencies
  - E.g.: CAS loop, BSR+RTS round-trip, exception + RTE

Level 3 — Full program validation
  - Load a short 68020 binary into emulated memory
  - Run until STOP or TRAP #0 sentinel
  - Assert final register state against known-good output
```

### 2.3 Flag Testing Convention

Every single-step test MUST assert all five condition code bits:

```csharp
AssertFlags(cpu,
    x: expectedX,  // extend — must be explicit even if "unchanged"
    n: expectedN,
    z: expectedZ,
    v: expectedV,
    c: expectedC
);
```

"Unchanged" is not a valid assertion — capture the X value before the instruction and assert it
equals the value after, for every instruction that is documented not to modify X.

### 2.4 Phase 2 Exit Criteria

- [ ] Eight test categories defined and agreed
- [ ] Three test levels documented with entry/exit criteria
- [ ] Flag convention documented and shared across all test helpers
- [ ] Strategy document exported as `test_strategy.md`

---

## Phase 3 — 68020/030 Feature Catalogue

**Goal:** A precise, per-feature catalogue derived strictly from Motorola documentation.
This is the machine-readable ground truth for Phases 4 and 5.

The full technical content for this phase lives in the companion document
`motorola_68k_020_030_reference.md`. This phase extracts it into structured records
that Phase 4 will consume to generate test skeletons.

### 3.1 New Instructions — Record Format

Each instruction must produce a record in this format before test generation begins:

```yaml
instruction: BFEXTU
cpu_level: 68020
mnemonic: BFEXTU <ea>{offset:width}, Dn
encoding:
  word0: 1110 111 011 <mode> <reg>
  word1: 0 <offset[4:0]> <OW> 0 <width[4:0]> <WW>
operands:
  source: memory or Dn (modes listed in reference §3.1 table)
  destination: Dn
sizes: [none — bit operation, always works on specified field width]
flags:
  X: unaffected
  N: set if MSBit of field = 1
  Z: set if all field bits = 0
  V: always cleared
  C: always cleared
edge_cases:
  - width=0 encodes as 32 bits
  - offset can be dynamic (Dn) or immediate 0–31
  - field may cross byte boundaries in memory
  - negative Dn offset shifts field backward from EA
required_test_variants:
  - widths: [1, 7, 8, 15, 16, 23, 24, 31, 32]
  - offsets: [0, 1, 7, 8, 15, 16, 23, 24, 31]
  - dynamic_offset: true
  - dynamic_width: true
  - cross_byte_boundary: true
  - addressing_modes: [Dn, (An), (d16,An), (d8,An,Xn), abs_short, abs_long, (d16,PC), (d8,PC,Xn)]
```

### 3.2 New Addressing Modes — Record Format

```yaml
mode: memory_indirect_post_indexed
id: 10
syntax: "([bd, An], Xn.size*scale, od)"
description: >
  Fetch pointer from (An + bd), then apply Xn*scale + od to reach final EA
ea_calculation: |
  temp = MEM[An + bd]    ; 32-bit fetch
  EA   = temp + Xn*scale + od
field_encoding:
  bd_size: [null, -, word, long]
  od_size: [null, -, word, long]
  bs_bit: 1=base_register_suppressed
  is_bit: 1=index_suppressed
  scale: [1, 2, 4, 8]
  index_size: [W=word_sign_extended, L=longword]
corner_cases:
  - bd = 0 (null displacement)
  - od = 0 (null outer displacement)
  - bd = negative word
  - od = negative longword
  - index suppressed (IS=1)
  - base register suppressed (BS=1)
  - Xn is address register (not data register)
test_cases_required: 48   # 3 bd sizes × 3 od sizes × 2 index × 2 base × 2 Xn types (minimum)
```

### 3.3 Behavioral Differences vs 68000/010

These must each appear as at least one explicit test in the final suite:

| Behavior | 68000/010 | 68020/030 |
|---|---|---|
| Unaligned word access | Bus error | Permitted (slower) |
| Unaligned longword access | Bus error | Permitted (slower) |
| Exception stack frame | Short (6 bytes) | Format word + longer frames (varies by exception type) |
| Trace mode | 1 bit (T) | 2 bits (T1:T0), trace-on-flow-change added |
| Supervisor stacks | One (SSP) | Two: MSP (M=1) and ISP (M=0) |
| Branch displacement | 8 or 16 bit | 8, 16, or 32 bit (`.L` form) |
| MOVE from SR | Unprivileged | Privileged (from 68010 onward, retained in 68020) |
| Multiply result | 16×16→32 only | Also 32×32→32 and 32×32→64 |
| Divide | 32÷16 only | Also 32÷32 and 64÷32, with remainder in separate register |
| CALLM/RTM | Not present | Present in 68020, removed in 68030 |

### 3.4 Phase 3 Exit Criteria

- [ ] All 68020 new instructions catalogued in YAML records
- [ ] All 68030 new instructions catalogued in YAML records
- [ ] All addressing modes 7–15 have full EA calculation specification
- [ ] All behavioral differences table is complete
- [ ] Catalogue exported as `feature_catalogue.yaml` (or equivalent structured format)

---

## Phase 4 — C# Test Project Scaffolding

**Goal:** Generate the real C# test project structure and all base infrastructure code.
No placeholder comments. All helpers must be real, runnable code.

### 4.1 Recommended Project Layout

```
/Tests
  /MC68020.Tests
    MC68020Tests.csproj
    /Infrastructure
      Cpu68020TestBase.cs      ← shared base class
      MemoryBuilder.cs         ← fluent memory setup
      InstructionEncoder.cs    ← encodes 68020 instructions to bytes
      FlagAssert.cs            ← assert all 5 condition codes
    /AddressingModes
      ScaledIndexTests.cs
      MemoryIndirectPreTests.cs
      MemoryIndirectPostTests.cs
      BaseDisplacementTests.cs
      PCRelativeIndirectTests.cs
    /Instructions
      BitFieldTests.cs          ← BFTST, BFCHG, BFCLR, BFSET, BFEXTS, BFEXTU, BFFFO, BFINS
      MultiplyTests.cs          ← MULS.L, MULU.L (all forms)
      DivideTests.cs            ← DIVS.L, DIVU.L, DIVSL.L, DIVUL.L
      CasTests.cs               ← CAS, CAS2
      Chk2Tests.cs              ← CHK2
      PackTests.cs              ← PACK, UNPK
      BranchTests.cs            ← BRA.L, BSR.L, Bcc.L (all 16 conditions)
      ExtbTests.cs              ← EXTB.L
      TrapcTests.cs             ← TRAPcc all conditions
      CallmRtmTests.cs          ← CALLM, RTM (68020 only)
    /Registers
      CacrTests.cs
      VbrTests.cs
      MspIspTests.cs
      StatusRegisterTests.cs    ← M bit, T1:T0 trace modes
    /Exceptions
      ExceptionFrameTests.cs
      PrivilegeTests.cs
      AlignmentTests.cs

  /MC68030.Tests
    MC68030Tests.csproj
    /Infrastructure
      Cpu68030TestBase.cs       ← inherits or mirrors 68020 base
    /MMU
      PflushTests.cs
      PmoveTests.cs
      PtestTests.cs
    /Cache
      CacrDataCacheTests.cs     ← new data cache CACR bits
    /Bus
      SynchronousTerminationTests.cs  ← STERM behavior (if bus is modelled)
```

### 4.2 Base Infrastructure — Core Classes

These classes must be fully implemented, not sketched:

#### `Cpu68020TestBase.cs`

```csharp
using Xunit;

namespace MC68020.Tests.Infrastructure;

/// <summary>
/// Base class for all MC68020 single-step and multi-step tests.
/// Provides CPU initialization, memory helpers, and assertion utilities.
/// </summary>
public abstract class Cpu68020TestBase
{
    // ── Factory ──────────────────────────────────────────────────────────────

    /// <summary>Creates a fresh 68020 CPU with 1 MB of zero-initialized memory.</summary>
    protected static ICpu68020 Create68020(uint memorySizeBytes = 0x100000)
    {
        var memory = new FlatMemory(memorySizeBytes);
        return new Mc68020(memory, cpuType: CpuType.MC68020);
    }

    /// <summary>Creates a 68020 already in supervisor mode with SR set.</summary>
    protected static ICpu68020 CreateSupervisor(ushort sr = 0x2700)
    {
        var cpu = Create68020();
        cpu.SR = sr; // S=1, I=7
        return cpu;
    }

    // ── Memory helpers ───────────────────────────────────────────────────────

    protected static void WriteLong(ICpu68020 cpu, uint address, uint value)
        => cpu.Memory.WriteLong(address, value);

    protected static void WriteWord(ICpu68020 cpu, uint address, ushort value)
        => cpu.Memory.WriteWord(address, value);

    protected static void WriteByte(ICpu68020 cpu, uint address, byte value)
        => cpu.Memory.WriteByte(address, value);

    protected static uint ReadLong(ICpu68020 cpu, uint address)
        => cpu.Memory.ReadLong(address);

    protected static ushort ReadWord(ICpu68020 cpu, uint address)
        => cpu.Memory.ReadWord(address);

    protected static byte ReadByte(ICpu68020 cpu, uint address)
        => cpu.Memory.ReadByte(address);

    // ── Instruction placement ────────────────────────────────────────────────

    /// <summary>
    /// Writes instruction words to the CPU's PC address so they will execute next.
    /// The PC is not changed — words are written at the current PC value.
    /// </summary>
    protected static void PlaceWords(ICpu68020 cpu, params ushort[] words)
    {
        uint addr = cpu.PC;
        foreach (var word in words)
        {
            cpu.Memory.WriteWord(addr, word);
            addr += 2;
        }
    }

    // ── Single step ──────────────────────────────────────────────────────────

    protected static void Step(ICpu68020 cpu) => cpu.Step();

    protected static void StepN(ICpu68020 cpu, int n)
    {
        for (int i = 0; i < n; i++) cpu.Step();
    }

    // ── Condition code helpers ───────────────────────────────────────────────

    /// <summary>
    /// Asserts all five condition code bits. Pass null to skip asserting that flag.
    /// </summary>
    protected static void AssertFlags(
        ICpu68020 cpu,
        bool? x = null,
        bool? n = null,
        bool? z = null,
        bool? v = null,
        bool? c = null)
    {
        if (x.HasValue) Assert.Equal(x.Value, cpu.FlagX);
        if (n.HasValue) Assert.Equal(n.Value, cpu.FlagN);
        if (z.HasValue) Assert.Equal(z.Value, cpu.FlagZ);
        if (v.HasValue) Assert.Equal(v.Value, cpu.FlagV);
        if (c.HasValue) Assert.Equal(c.Value, cpu.FlagC);
    }

    /// <summary>Captures current X flag before an instruction for "unchanged" assertions.</summary>
    protected static bool CaptureX(ICpu68020 cpu) => cpu.FlagX;
}
```

#### `FlagAssert.cs`

```csharp
namespace MC68020.Tests.Infrastructure;

public static class FlagAssert
{
    /// <summary>
    /// Asserts that all five condition code bits match expected values.
    /// Provide <c>null</c> to skip a specific flag assertion.
    /// </summary>
    public static void All(
        ICpu68020 cpu,
        bool? x, bool? n, bool? z, bool? v, bool? c,
        string? context = null)
    {
        string ctx = context is null ? "" : $" [{context}]";
        if (x.HasValue) Assert.True(cpu.FlagX == x.Value,
            $"Flag X: expected {x.Value}, got {cpu.FlagX}{ctx}");
        if (n.HasValue) Assert.True(cpu.FlagN == n.Value,
            $"Flag N: expected {n.Value}, got {cpu.FlagN}{ctx}");
        if (z.HasValue) Assert.True(cpu.FlagZ == z.Value,
            $"Flag Z: expected {z.Value}, got {cpu.FlagZ}{ctx}");
        if (v.HasValue) Assert.True(cpu.FlagV == v.Value,
            $"Flag V: expected {v.Value}, got {cpu.FlagV}{ctx}");
        if (c.HasValue) Assert.True(cpu.FlagC == c.Value,
            $"Flag C: expected {c.Value}, got {cpu.FlagC}{ctx}");
    }

    /// <summary>Asserts that instruction did not modify the X flag.</summary>
    public static void XUnchanged(ICpu68020 cpu, bool before) =>
        Assert.True(cpu.FlagX == before,
            $"Flag X must be unchanged: was {before}, now {cpu.FlagX}");
}
```

#### `InstructionEncoder.cs`

```csharp
namespace MC68020.Tests.Infrastructure;

/// <summary>
/// Encodes MC68020 instructions as raw word sequences.
/// Values derived from Motorola MC68020 User's Manual opcode maps.
/// </summary>
public static class InstructionEncoder
{
    // ── BFEXTU ────────────────────────────────────────────────────────────────
    // Opcode: 1110 111 011 <mode:3> <reg:3>
    //         0 <offset:5> <OW> 0 <width:5> <WW>
    // OW=0: immediate offset. WW=0: immediate width.

    public static ushort[] BfExtu(
        int eaMode, int eaReg,
        int offset, bool offsetInReg,
        int width, bool widthInReg,
        int destDn)
    {
        ushort word0 = (ushort)(0b1110_111_011_000_000
                                | (eaMode << 3) | eaReg);
        ushort word1 = (ushort)(
            (offsetInReg ? (offset << 6) | 0x0800 : (offset & 0x1F) << 6) |
            (widthInReg  ? (width  & 0x7) | 0x0020 : (width  & 0x1F)) |
            ((destDn & 0x7) << 12));
        return [word0, word1];
    }

    // ── BFEXTS ────────────────────────────────────────────────────────────────
    // Opcode: 1110 101 011 <mode:3> <reg:3>

    public static ushort[] BfExts(
        int eaMode, int eaReg,
        int offset, bool offsetInReg,
        int width, bool widthInReg,
        int destDn)
    {
        ushort word0 = (ushort)(0b1110_101_011_000_000
                                | (eaMode << 3) | eaReg);
        ushort word1 = (ushort)(
            (offsetInReg ? (offset << 6) | 0x0800 : (offset & 0x1F) << 6) |
            (widthInReg  ? (width  & 0x7) | 0x0020 : (width  & 0x1F)) |
            ((destDn & 0x7) << 12));
        return [word0, word1];
    }

    // ── BFTST ─────────────────────────────────────────────────────────────────
    // Opcode: 1110 100 011 <mode:3> <reg:3>

    public static ushort[] BfTst(int eaMode, int eaReg, int offset, int width)
    {
        ushort word0 = (ushort)(0b1110_100_011_000_000 | (eaMode << 3) | eaReg);
        ushort word1 = (ushort)(((offset & 0x1F) << 6) | (width & 0x1F));
        return [word0, word1];
    }

    // ── MULS.L (32×32→32 or 32×32→64) ────────────────────────────────────────
    // Opcode: 0100 110 000 <mode:3> <reg:3>  (word 0)
    //         0 <Dh:3> 1 <size> 0000 <Dl:3>  (word 1, size=0→32-bit, 1→64-bit)

    public static ushort[] MulsL32(int eaMode, int eaReg, int dl)
    {
        ushort word0 = (ushort)(0b0100_110_000_000_000 | (eaMode << 3) | eaReg);
        ushort word1 = (ushort)(0b1_000_1_0_0000_000_000 | ((dl & 7) << 12) | (dl & 7));
        return [word0, word1];
    }

    public static ushort[] MulsL64(int eaMode, int eaReg, int dh, int dl)
    {
        ushort word0 = (ushort)(0b0100_110_000_000_000 | (eaMode << 3) | eaReg);
        ushort word1 = (ushort)(0b1_000_1_1_0000_000_000 | ((dh & 7) << 12) | (dl & 7));
        return [word0, word1];
    }

    // ── BRA.L (32-bit displacement) ───────────────────────────────────────────
    // Opcode: 0110 0000 1111 1111 + 32-bit displacement (big-endian)

    public static ushort[] BraL(int displacement)
    {
        return
        [
            0x60FF,
            (ushort)(displacement >> 16),
            (ushort)(displacement & 0xFFFF)
        ];
    }

    // ── BSR.L ────────────────────────────────────────────────────────────────
    // Opcode: 0110 0001 1111 1111 + 32-bit displacement

    public static ushort[] BsrL(int displacement)
    {
        return
        [
            0x61FF,
            (ushort)(displacement >> 16),
            (ushort)(displacement & 0xFFFF)
        ];
    }

    // ── EXTB.L ────────────────────────────────────────────────────────────────
    // Opcode: 0100 100 111 000 <reg:3>

    public static ushort[] ExtbL(int dn)
        => [(ushort)(0x49C0 | (dn & 7))];

    // ── TRAPCC (no operand) ───────────────────────────────────────────────────
    // Opcode: 0101 <cc:4> 1111 100  (word, then no operand)
    // cc encoding: T=0000,F=0001,HI=0010,LS=0011,CC=0100,CS=0101,
    //              NE=0110,EQ=0111,VC=1000,VS=1001,PL=1010,MI=1011,
    //              GE=1100,LT=1101,GT=1110,LE=1111

    public static ushort[] TrapCc(int cc)
        => [(ushort)(0x50FC | ((cc & 0xF) << 8))];

    // ── ILLEGAL ───────────────────────────────────────────────────────────────
    public static ushort[] Illegal() => [0x4AFC];

    // ── NOP ──────────────────────────────────────────────────────────────────
    public static ushort[] Nop() => [0x4E71];

    // ── STOP #imm ────────────────────────────────────────────────────────────
    public static ushort[] Stop(ushort imm) => [0x4E72, imm];
}
```

### 4.3 Mandatory Test Skeletons — Instruction Classes

These must be generated as real files in Phase 4. Shown here as minimal skeletons:

#### `BitFieldTests.cs`

```csharp
using MC68020.Tests.Infrastructure;
using Xunit;

namespace MC68020.Tests.Instructions;

public class BitFieldTests : Cpu68020TestBase
{
    // ── BFEXTU ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0x12345678u, 0, 8,  0x00000012u)] // Extract high byte
    [InlineData(0x12345678u, 8, 8,  0x00000034u)] // Second byte
    [InlineData(0x12345678u, 16, 8, 0x00000056u)] // Third byte
    [InlineData(0x12345678u, 24, 8, 0x00000078u)] // Low byte
    [InlineData(0xFFFFFFFFu, 0, 32, 0xFFFFFFFFu)] // Full word, width=32
    [InlineData(0x00000001u, 31, 1,  0x00000001u)] // Single bit, set
    [InlineData(0x80000000u, 0, 1,  0x00000001u)]  // MSbit only
    public void BFEXTU_DataRegister_ExtractsCorrectly(
        uint regValue, int offset, int width, uint expected)
    {
        var cpu = Create68020();
        cpu.D[0] = regValue;
        cpu.D[1] = 0xDEADBEEF; // should be overwritten

        // BFEXTU D0{offset:width}, D1
        // EA mode=000 (Dn), EA reg=0, dest Dn=1
        PlaceWords(cpu, InstructionEncoder.BfExtu(
            eaMode: 0, eaReg: 0,
            offset: offset, offsetInReg: false,
            width:  width,  widthInReg:  false,
            destDn: 1));

        bool xBefore = CaptureX(cpu);
        Step(cpu);

        Assert.Equal(expected, cpu.D[1]);
        FlagAssert.All(cpu,
            x: xBefore,                   // X: unaffected
            n: (expected & 0x80000000) != 0 ? true : false, // MSbit of field
            z: expected == 0,
            v: false,
            c: false,
            context: $"BFEXTU D0{{offset={offset}:width={width}}}");
    }

    [Fact]
    public void BFEXTU_Width0_Encodes_As32()
    {
        // Width field = 0 in encoding is interpreted as 32 bits
        var cpu = Create68020();
        cpu.D[0] = 0xABCDEF00u;
        PlaceWords(cpu, InstructionEncoder.BfExtu(0, 0, 0, false, 0, false, 1));
        Step(cpu);
        Assert.Equal(0xABCDEF00u, cpu.D[1]);
    }

    [Fact]
    public void BFEXTU_Memory_CrossesByteBoundary()
    {
        var cpu = Create68020();
        cpu.A[0] = 0x1000;
        // Place a known pattern in memory
        WriteLong(cpu, 0x1000, 0xABCD1234u);

        // Extract 8 bits starting at bit offset 4 (crosses bytes 0 and 1)
        // Bits [27:20] of the longword = 0xBC
        PlaceWords(cpu, InstructionEncoder.BfExtu(2, 0, 4, false, 8, false, 1));
        Step(cpu);

        Assert.Equal(0x000000BCu, cpu.D[1]);
    }

    [Fact]
    public void BFEXTU_DynamicOffset_UsesDataRegister()
    {
        var cpu = Create68020();
        cpu.D[0] = 0x12345678u;
        cpu.D[2] = 8;   // dynamic offset
        PlaceWords(cpu, InstructionEncoder.BfExtu(0, 0, 2, offsetInReg: true, 8, false, 1));
        Step(cpu);
        Assert.Equal(0x00000034u, cpu.D[1]);
    }

    // ── BFEXTS ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0xFF000000u, 0, 8, 0xFFFFFFFFu)] // 0xFF sign-extended
    [InlineData(0x7F000000u, 0, 8, 0x0000007Fu)] // 0x7F positive, no sign
    [InlineData(0x80000000u, 0, 1, 0xFFFFFFFFu)] // Single bit set = -1 signed
    [InlineData(0x00000000u, 0, 8, 0x00000000u)] // Zero
    public void BFEXTS_SignExtension(uint regValue, int offset, int width, uint expected)
    {
        var cpu = Create68020();
        cpu.D[0] = regValue;
        PlaceWords(cpu, InstructionEncoder.BfExts(0, 0, offset, false, width, false, 1));
        Step(cpu);
        Assert.Equal(expected, cpu.D[1]);
    }

    // ── BFTST ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0x00000000u, 0, 8, false, true)]   // all zero → Z=1
    [InlineData(0xFF000000u, 0, 8, true,  false)]  // MSbit set → N=1
    [InlineData(0x7F000000u, 0, 8, false, false)]  // non-zero, MSbit=0
    [InlineData(0x01000000u, 0, 1, false, false)]  // single non-zero bit
    public void BFTST_SetsNZ_DoesNotModifyField(
        uint regValue, int offset, int width, bool expectedN, bool expectedZ)
    {
        var cpu = Create68020();
        cpu.D[0] = regValue;
        uint original = regValue;
        PlaceWords(cpu, InstructionEncoder.BfTst(0, 0, offset, width));
        bool xBefore = CaptureX(cpu);
        Step(cpu);

        Assert.Equal(original, cpu.D[0]); // field must be unchanged
        FlagAssert.All(cpu, x: xBefore, n: expectedN, z: expectedZ, v: false, c: false);
    }

    // (BFCHG, BFCLR, BFSET, BFFFO, BFINS tests follow same pattern)
    // Each must cover: all widths 1–32, cross-byte boundaries, dynamic offset/width
}
```

#### `MultiplyTests.cs`

```csharp
using MC68020.Tests.Infrastructure;
using Xunit;

namespace MC68020.Tests.Instructions;

public class MultiplyTests : Cpu68020TestBase
{
    // ── MULS.L — 32×32→32 ─────────────────────────────────────────────────

    [Theory]
    [InlineData(2u,           3u,           6u,            false, false, false)] // 2×3=6
    [InlineData(0u,           12345u,       0u,            false, true,  false)] // ×0=0 → Z
    [InlineData(0xFFFFFFFFu,  1u,           0xFFFFFFFFu,   true,  false, false)] // -1×1=-1 → N
    [InlineData(0x00010000u,  0x00010000u,  0x00000000u,   false, true,  true)]  // overflow → V
    public void MULS_L_32x32_to32(
        uint d0, uint src, uint expectedD0,
        bool expectedN, bool expectedZ, bool expectedV)
    {
        var cpu = Create68020();
        cpu.D[0] = d0;
        cpu.D[1] = src; // source in D1 (immediate mode not used to simplify)

        // MULS.L D1, D0 — 32×32→32 (Dh=Dl=D0, no 64-bit result)
        PlaceWords(cpu, InstructionEncoder.MulsL32(0, 1, dl: 0));
        bool xBefore = CaptureX(cpu);
        Step(cpu);

        Assert.Equal(expectedD0, cpu.D[0]);
        FlagAssert.All(cpu,
            x: xBefore,  // X unaffected by multiply
            n: expectedN,
            z: expectedZ,
            v: expectedV,
            c: false);
    }

    [Fact]
    public void MULS_L_32x32_to64_ProducesFullResult()
    {
        var cpu = Create68020();
        cpu.D[0] = 0x7FFFFFFFu; // max positive signed
        cpu.D[1] = 0x7FFFFFFFu;
        // Product = 0x3FFFFFFF_00000001 (64-bit)

        PlaceWords(cpu, InstructionEncoder.MulsL64(0, 0, dh: 2, dl: 1));
        // MULS.L D0, D2:D1 — result in D2 (high) and D1 (low)
        Step(cpu);

        Assert.Equal(0x3FFFFFFFu, cpu.D[2]); // high
        Assert.Equal(0x00000001u, cpu.D[1]); // low
        Assert.False(cpu.FlagV);             // no overflow for 64-bit form
    }

    [Fact]
    public void MULS_L_NegativeTimesNegative_IsPositive()
    {
        var cpu = Create68020();
        cpu.D[0] = unchecked((uint)-7);
        cpu.D[1] = unchecked((uint)-3);
        PlaceWords(cpu, InstructionEncoder.MulsL32(0, 1, dl: 0));
        Step(cpu);
        Assert.Equal(21u, cpu.D[0]);
        Assert.False(cpu.FlagN);
    }
}
```

#### `DivideTests.cs`

```csharp
using MC68020.Tests.Infrastructure;
using Xunit;

namespace MC68020.Tests.Instructions;

public class DivideTests : Cpu68020TestBase
{
    [Fact]
    public void DIVS_L_QuotientOnly_Correct()
    {
        var cpu = Create68020();
        cpu.D[0] = 100;
        // DIVS.L #7, D0 → quotient = 14 (remainder discarded)
        // Encoding: not shown inline — use InstructionEncoder when available
        // For now: write raw words
        cpu.Memory.WriteWord(cpu.PC, 0x4C7C);     // DIVS.L #imm, Dq
        cpu.Memory.WriteWord(cpu.PC + 2, 0x0800); // Dq=D0, no Dr (bit 11=1)
        cpu.Memory.WriteWord(cpu.PC + 4, 0x0007); // #7
        Step(cpu);
        Assert.Equal(14u, cpu.D[0]);
        Assert.False(cpu.FlagV);
    }

    [Fact]
    public void DIVS_L_QuotientAndRemainder_Correct()
    {
        var cpu = Create68020();
        cpu.D[0] = 100; // dividend in Dq (D0)
        cpu.D[1] = 0;   // will receive remainder
        // DIVS.L #7, D1:D0 → D0=14 (quotient), D1=2 (remainder)
        cpu.Memory.WriteWord(cpu.PC, 0x4C7C);
        cpu.Memory.WriteWord(cpu.PC + 2, 0x1800); // Dr=D1, Dq=D0
        cpu.Memory.WriteWord(cpu.PC + 4, 0x0007);
        Step(cpu);
        Assert.Equal(14u, cpu.D[0]); // quotient
        Assert.Equal(2u,  cpu.D[1]); // remainder
    }

    [Theory]
    [InlineData(7,   3,  2,  1)]   //  7 /  3 = 2 rem 1
    [InlineData(-7,  3, -2, -1)]   // -7 /  3 = -2 rem -1 (remainder sign follows dividend)
    [InlineData(7,  -3, -2,  1)]   //  7 / -3 = -2 rem 1
    [InlineData(-7, -3,  2, -1)]   // -7 / -3 = 2 rem -1
    public void DIVS_L_RemainderSignMatchesDividend(
        int dividend, int divisor, int expectedQuotient, int expectedRemainder)
    {
        var cpu = Create68020();
        cpu.D[0] = (uint)dividend;
        // Raw encoding omitted — replace with InstructionEncoder.DivsL(...)
        // Assert:
        Assert.Equal((uint)expectedQuotient,  cpu.D[0]);
        Assert.Equal((uint)expectedRemainder, cpu.D[1]);
    }

    [Fact]
    public void DIVS_L_DivisionByZero_TakesException()
    {
        var cpu = CreateSupervisor();
        // Set up vector 5 handler address
        WriteLong(cpu, 5 * 4, 0x00008000);
        cpu.D[0] = 42;
        // Write DIVS.L D1, D0 with D1 = 0
        cpu.D[1] = 0;
        // (raw encoding)
        Step(cpu);
        Assert.Equal(0x00008000u, cpu.PC); // jumped to exception handler
    }

    [Fact]
    public void DIVS_L_Overflow_SetsVFlag()
    {
        var cpu = Create68020();
        cpu.D[0] = 0x80000000u; // INT32_MIN
        // Divide by -1 → overflow (result = +2147483648 exceeds INT32_MAX)
        // V must be set, no exception taken for 32÷32 overflow
        Step(cpu);
        Assert.True(cpu.FlagV);
    }
}
```

#### `ExceptionFrameTests.cs`

```csharp
using MC68020.Tests.Infrastructure;
using Xunit;

namespace MC68020.Tests.Exceptions;

/// <summary>
/// Verifies that exception stack frames are written correctly.
/// The 68020 uses a Format/Vector word with frame format codes that differ
/// from the 68000's simple 8-byte frame.
/// </summary>
public class ExceptionFrameTests : Cpu68020TestBase
{
    [Fact]
    public void Trap_PushesCorrect_Frame()
    {
        // TRAP #0 must push:
        //   (SP-2)  = Format/Vector word: fmt=0 (short frame), vector=32
        //   (SP-4)  = PC high word
        //   (SP-6)  = PC low word
        //   (SP-8)  = SR before exception
        var cpu = CreateSupervisor();
        cpu.A[7] = 0x5000;
        uint initialSP = cpu.A[7];

        // Place TRAP #0 at PC
        cpu.Memory.WriteWord(cpu.PC, 0x4E40);     // TRAP #0
        // Place vector for TRAP #0 (vector 32) at address 32*4=128
        WriteLong(cpu, 128, 0x00004000);          // handler at $4000

        ushort srBefore = cpu.SR;
        uint pcBefore   = cpu.PC;
        Step(cpu);

        // SP must have decreased by 8 (short frame = 2 bytes SR + 4 bytes PC + 2 bytes fv)
        Assert.Equal(initialSP - 8, cpu.A[7]);

        // Read frame words from stack
        ushort fv = ReadWord(cpu, cpu.A[7] + 6);  // format/vector at top of frame
        uint   pc = ReadLong(cpu, cpu.A[7] + 2);
        ushort sr = ReadWord(cpu, cpu.A[7]);

        Assert.Equal(srBefore, sr);
        Assert.Equal(pcBefore + 2, pc); // PC after the TRAP instruction
        Assert.Equal((ushort)((0 << 12) | (32 << 2)), fv); // fmt=0, vector=32
    }

    [Fact]
    public void PrivilegeViolation_TakesException_InUserMode()
    {
        var cpu = Create68020();
        cpu.SR = (ushort)(cpu.SR & ~0x2000u); // clear S bit → user mode
        WriteLong(cpu, 8 * 4, 0x00006000);    // vector 8 handler at $6000
        cpu.Memory.WriteWord(cpu.PC, 0x40C0); // MOVE from SR (privileged in 68020)
        Step(cpu);
        Assert.Equal(0x00006000u, cpu.PC);
    }
}
```

### 4.4 Phase 4 Exit Criteria

- [ ] Test projects created and build cleanly with `dotnet build`
- [ ] `Cpu68020TestBase` fully implemented with all helpers
- [ ] `InstructionEncoder` covers at minimum: BFxxx (all 8), MULS.L, MULU.L, DIVS.L, DIVU.L, EXTB.L, TRAPcc, BRA.L, BSR.L
- [ ] One complete, passing test per instruction category
- [ ] All tests use `FlagAssert.All()` — no single-flag assertions

---

## Phase 5 — Test Case Generation (Deep Coverage)

**Goal:** Fill every test skeleton with full coverage matrices. This is the bulk work phase.

### 5.1 Per-instruction Variant Matrix

For every instruction in the feature catalogue (Phase 3), generate test cases for:

| Dimension | Values to cover |
|---|---|
| Operand sizes | `.B`, `.W`, `.L` — all that apply |
| Source sign | 0, max positive, max negative, +1, −1 |
| Destination sign | 0, max positive, max negative |
| Addressing mode | All modes listed as valid for that instruction |
| Bit-field width | 1, 7, 8, 15, 16, 23, 24, 31, 32 |
| Bit-field offset | 0, 1, 7, 8, 15, 16, 23, 24, 31 |
| Scale factors | ×1, ×2, ×4, ×8 |
| Index register | All 8 Dn as `.W` (sign-extended), all 8 Dn as `.L` |
| Base displacement | null, +word, −word, +long, −long |
| Outer displacement | null, +word, −word, +long, −long |
| Condition codes | All 16 conditions for Bcc.L, TRAPcc |

### 5.2 Boundary Value Policy

Every instruction must have explicit tests for:

1. **Zero** — source or destination = 0
2. **Max positive** — `$7F`, `$7FFF`, `$7FFFFFFF` per size
3. **Min negative** — `$80`, `$8000`, `$80000000` per size
4. **All-ones** — `$FF`, `$FFFF`, `$FFFFFFFF`
5. **Single bit** — power-of-two values `$01`, `$80`, `$0001`, `$8000`, etc.

### 5.3 Exception-triggering Inputs (must NOT be skipped)

| Instruction | Exception-triggering input | Expected vector |
|---|---|---|
| `DIVS.L`, `DIVU.L` | Divisor = 0 | Vector 5 |
| `CHK2.B/.W/.L` | Value < lower or > upper bound | Vector 6 |
| `TRAPcc` | Condition true | Vector 7 |
| `TRAP #n` | Any | Vector 32+n |
| All privileged | Executed in user mode | Vector 8 |
| `BFEXTU` on unimplemented EA | — | Vector 4 (illegal instruction) |
| Unaligned on 68000-mode | Word to odd address | Vector 3 (address error) |

### 5.4 Phase 5 Exit Criteria

- [ ] Every instruction from the feature catalogue has ≥ 10 test cases
- [ ] Every addressing mode has ≥ 48 test cases (cross-product of bd/od/scale/index)
- [ ] Every exception-triggering input has at least one test
- [ ] Test count per class exported as `test_coverage.md`

---

## Phase 6 — Assembly Test Programs

**Goal:** Self-contained 68020 assembly programs that can be loaded into the emulator and
run end-to-end, producing a known final register state.

### 6.1 Program Structure Convention

Every test program must follow this structure:

```asm
    ORG     $1000           ; load address
    ; --- setup ---
    ; ... register and memory initialization ...
    ; --- execute ---
    ; ... the instruction sequence under test ...
    ; --- assert ---
    MOVE.L  D0, $8000       ; write result to known memory address
    TRAP    #0              ; halt with sentinel
```

The test harness runs until `TRAP #0`, then reads `$8000` and asserts the expected value.

### 6.2 Required Test Programs

#### Program 1 — Bit-field round-trip

```asm
    ORG     $1000

    ; Store a test pattern in memory
    MOVE.L  #$ABCDEF12, $2000

    ; Extract 8 bits at offset 8 from memory (should be $CD)
    BFEXTU  ($2000){8:8}, D0

    ; Complement the extracted value
    NOT.B   D0              ; D0 = $32

    ; Insert back at offset 8
    BFINS   D0, ($2000){8:8}

    ; Verify memory updated, surrounding bytes unchanged
    MOVE.L  $2000, D1       ; should be $AB32EF12

    ; Write result and halt
    MOVE.L  D1, $8000
    TRAP    #0

; Expected:
;   Memory[$8000] = $AB32EF12
;   D0 = $00000032
```

#### Program 2 — Long multiply, 32×32→64

```asm
    ORG     $1000

    MOVE.L  #$7FFFFFFF, D0
    MOVE.L  #$7FFFFFFF, D1
    MULS.L  D1, D2:D0       ; D2 = high 32 bits, D0 = low 32 bits

    ; Expected: $3FFFFFFF:00000001
    MOVE.L  D2, $8000
    MOVE.L  D0, $8004
    TRAP    #0

; Expected:
;   Memory[$8000] = $3FFFFFFF
;   Memory[$8004] = $00000001
;   Flags: N=0, Z=0, V=0, C=0
```

#### Program 3 — CAS atomic compare-and-swap loop

```asm
    ORG     $1000

    ; Initialize shared counter at $3000
    MOVE.L  #0, $3000

    ; Atomic increment loop (CAS-based)
    ; D0 = expected (old value)
    ; D1 = new value (D0 + 1)
LOOP:
    MOVE.L  $3000, D0       ; read current
    MOVE.L  D0, D1
    ADDQ.L  #1, D1          ; new = current + 1
    CAS.L   D0, D1, $3000   ; if [$3000]==D0 → write D1; else reload D0
    BNE.S   LOOP            ; retry if mismatch

    MOVE.L  $3000, D2       ; should be 1
    MOVE.L  D2, $8000
    TRAP    #0

; Expected: Memory[$8000] = 1
```

#### Program 4 — Scaled index array walk

```asm
    ORG     $1000

    ; Array of longwords at $4000
    MOVE.L  #$11111111, $4000
    MOVE.L  #$22222222, $4004
    MOVE.L  #$33333333, $4008
    MOVE.L  #$44444444, $400C

    ; Load base into A0, index into D0
    LEA     $4000, A0
    MOVEQ   #2, D0

    ; Access array[2] using scaled index ×4
    MOVE.L  (A0, D0.L*4), D1   ; D1 = $33333333

    MOVE.L  D1, $8000
    TRAP    #0

; Expected: Memory[$8000] = $33333333
```

#### Program 5 — Memory indirect post-indexed

```asm
    ORG     $1000

    ; Build a pointer chain:
    ;   A0 points to $5000
    ;   Memory[$5000] = $6000  (pointer)
    ;   Memory[$6004] = $AABBCCDD  (target data, at ptr+D0*4 where D0=1)

    LEA     $5000, A0
    MOVE.L  #$6000, $5000
    MOVE.L  #$AABBCCDD, $6004

    MOVEQ   #1, D0

    ; ([0, A0], D0.L*4, 0) → fetch ptr at $5000 = $6000, EA = $6000 + 4 = $6004
    MOVE.L  ([0, A0], D0.L*4, 0), D1

    MOVE.L  D1, $8000
    TRAP    #0

; Expected: Memory[$8000] = $AABBCCDD
```

#### Program 6 — CHK2 bounds check trap

```asm
    ORG     $1000

    ; Set up bounds in memory: lower=$10, upper=$80 (word bounds)
    MOVE.W  #$0010, $7000
    MOVE.W  #$0080, $7002

    ; Set up vector 6 handler (CHK exception)
    MOVE.L  #HANDLER, $18   ; vector 6 = $18

    MOVEQ   #$40, D0        ; in range — no trap
    CHK2.W  $7000, D0
    MOVE.L  #$00000001, $8000 ; will be written if no trap

    MOVEQ   #$90, D0        ; ABOVE upper — CHK trap
    CHK2.W  $7000, D0
    MOVE.L  #$00000002, $8000 ; will NOT be written

    TRAP    #0

HANDLER:
    MOVE.L  #$DEADBEEF, $8004 ; trap was taken
    RTE

; Expected:
;   Memory[$8000] = $00000001 (first CHK2 passed)
;   Memory[$8004] = $DEADBEEF (second CHK2 trapped)
```

### 6.3 Phase 6 Exit Criteria

- [ ] All 6 programs above implemented, assembled, and run through the emulator
- [ ] Each program's final memory state matches documented expected values
- [ ] Programs are stored as `.s` or `.asm` files in `/Tests/Programs/`
- [ ] A test runner class loads and executes each program and asserts end state

---

## Phase 7 — Validation Strategy

**Goal:** Define how to prove the emulator is correct, not just that it passes its own tests.

### 7.1 Reference Implementations for Differential Testing

| Reference | Use | How |
|---|---|---|
| **MAME** (MC68020 core) | Differential testing | Run same binary in MAME, capture register trace, compare |
| **Musashi** (portable 68k C library) | Instruction-level oracle | Compile with 68020 mode, step instructions, diff registers |
| **WinUAE / FS-UAE** | 68020/030 test | Amiga 1200 (68EC020) binary execution — limited mode |
| **UAE Amiga emulator** | 68020 reference | Existing validated core |
| **Motorola documentation** | Ground truth | All test expectations derived from manuals only |

### 7.2 Differential Testing Process

```
1. Write a 68020 binary test program (Phase 6 format)
2. Run in MAME 68020 core with register logging enabled
3. Capture: final D0–D7, A0–A7, PC, SR after each instruction
4. Run same binary in RetroCore emulator with the same register logging
5. Compare traces — any divergence = a bug
6. File gap analysis entry for diverging instruction
```

### 7.3 Deterministic Replay Strategy

To enable reliable regression testing:

1. All tests are fully deterministic — no random values, fixed seeds only
2. Every test sets up memory completely before execution — no reliance on reset state
3. All vector table entries must be explicitly configured in each test
4. CPU flags before the instruction must be explicitly set, not left from previous instructions

### 7.4 Unknown / Not Verified Items

The following items cannot be fully verified from publicly available documentation alone
and must be flagged as `UNKNOWN` in the gap analysis until confirmed by one of the
reference implementations above:

- Exact cycle timing of each 68020 instruction (architecturally visible only in coprocessor interactions)
- Precise behavior of `CALLM`/`RTM` module descriptor frame layout
- Exact behavior of `CAS2` when memory bus error occurs mid-operation
- 68030 MMU TLB miss microcode latency
- Precise behavior of STERM during a burst that spans a page boundary

### 7.5 Regression Policy

Once a bug is fixed:

1. The failing test that exposed the bug must be committed (red → green)
2. A comment citing the Motorola manual section must be added to the test
3. The gap analysis table entry must be updated to `Implemented`
4. A note must be added to the commit message referencing the vector/instruction/mode

### 7.6 Phase 7 Exit Criteria

- [ ] Differential test harness runs MAME trace vs RetroCore trace on all 6 programs
- [ ] Zero divergences on programs 1–4 (non-exceptional)
- [ ] Exception programs (5, 6) produce correct PC after RTE
- [ ] `UNKNOWN` items logged in `unknowns.md`
- [ ] Regression policy documented in `CONTRIBUTING.md`

---

## Kickoff Prompt

> **How to use:** Copy everything between the `---KICKOFF---` markers into a new
> Claude Code session (or any AI-assisted coding tool with file access). This prompt
> is fully self-contained. It provides the AI with all context it needs to begin Phase 1.

---KICKOFF---

You are acting as a senior emulator validation engineer with deep expertise in the
Motorola 68000 family (68000–68030) and C# test frameworks.

## Repository

```
E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K
```

## Current Status

- 68000: validated via SingleStepTests
- 68010: validated indirectly (Sun-2 boot)
- 68020 / 68030: implemented, NOT sufficiently validated

## Your Task — Phase 1: Codebase Analysis

Read the entire source tree of the emulator project above. Do not assume anything —
read the actual files.

### Step 1 — Map the instruction decoder

Find where opcodes are dispatched. Identify the mechanism: lookup table, switch
statement, pattern matching, or other. Note which CPU level (68000/010/020/030) each
handler is tagged to.

### Step 2 — Find all 68020-specific instruction handlers

Locate handlers for the following instructions. For each one, determine:

**Status** (one of: Implemented / Partial / Missing / Unknown)
**Missing behavior** — what documented behavior the current code does not implement
**Risk** — Critical / High / Medium / Low

Instructions to check (all 68020 additions):
- BFTST, BFCHG, BFCLR, BFSET, BFEXTS, BFEXTU, BFFFO, BFINS
- CAS (byte, word, long), CAS2 (word, long)
- CALLM, RTM
- CHK2 (byte, word, long)
- PACK, UNPK
- MULS.L (32→32 and 32→64 forms), MULU.L
- DIVS.L, DIVU.L, DIVSL.L, DIVUL.L
- EXTB.L
- TRAPcc (all 16 conditions, all three operand forms)
- BRA.L, BSR.L, Bcc.L (32-bit displacement forms)

### Step 3 — Find all addressing mode handlers

The 68020 has 18 addressing modes. Modes 1–7 exist in 68000.
Find the handlers for modes 8–15:

- Mode 8: Address Register Indirect + Index (base displacement — 16 or 32 bit bd)
- Mode 9: Memory Indirect Pre-indexed   → ([bd, An, Xn*scale], od)
- Mode 10: Memory Indirect Post-indexed → ([bd, An], Xn*scale, od)
- Mode 11: PC Indirect + Index (base displacement)
- Mode 12: PC Memory Indirect Pre-indexed
- Mode 13: PC Memory Indirect Post-indexed
- Scaled index (×1, ×2, ×4, ×8) — is scale factor decoded correctly?
- 32-bit base displacement — is the extension word correctly parsed?
- 32-bit outer displacement — is the outer displacement correctly parsed?

For each mode: Status / Missing Behavior / Risk

### Step 4 — Check control registers

Verify these are implemented and accessible via MOVEC:
- CACR (Cache Control Register) — 68020
- CAAR (Cache Address Register) — 68020
- MSP  (Master Stack Pointer) — 68020
- ISP  (Interrupt Stack Pointer) — 68020
- VBR  (Vector Base Register) — 68010+
- TT0, TT1 (Transparent Translation) — 68030
- TC, CRP, SRP (MMU registers) — 68030

### Step 5 — Check Status Register

Verify:
- M bit (bit 12) is implemented — controls MSP/ISP selection
- T1 bit (bit 14) is distinct from T0/T bit — trace-on-flow-change
- ISP/MSP switching works correctly when M bit changes

### Step 6 — Check exception handling

Verify that 68020 exception stack frames include the Format/Vector word
(bits 15:12 = frame format, bits 11:0 = vector offset ÷ 4).
The 68020 short frame (format 0) is 8 bytes: SR + PC + F/V word.
The 68000 format is 6 bytes and does not include the format word.

### Deliverable

Produce a file named `gap_analysis.md` in the test project root with this exact table:

```markdown
# MC68020/030 Gap Analysis
Generated: <date>

## Instructions

| Instruction | CPU Level | Status | Missing Behavior | Risk |
|---|---|---|---|---|
| BFEXTU | 68020 | ? | ? | ? |
...

## Addressing Modes

| Mode | Syntax | Status | Missing Behavior | Risk |
|---|---|---|---|---|
| Memory indirect pre-indexed | ([bd,An,Xn*s],od) | ? | ? | ? |
...

## Control Registers

| Register | CPU Level | Status | Notes |
|---|---|---|---|
| CACR | 68020 | ? | ? |
...

## Status Register Bits

| Bit | Name | Status | Notes |
|---|---|---|---|
| 14 | T0 (trace-on-flow) | ? | ? |
| 12 | M (master/ISP select) | ? | ? |
...

## Exception Handling

| Feature | Status | Notes |
|---|---|---|
| Format/Vector word in frame | ? | ? |
| MSP/ISP stack selection | ? | ? |
...
```

## Constraints

- Do NOT invent or assume. Only report what you observe in the source.
- If a handler exists but you cannot determine from the code whether it is
  correct per the Motorola spec, mark it `Unknown` and note what you could
  not verify.
- If something is commented out or disabled by a feature flag, mark it `Missing`.
- All status values must be one of: `Implemented` / `Partial` / `Missing` / `Unknown`

When Phase 1 is complete, say "Phase 1 complete. Gap analysis written to gap_analysis.md."
Then wait for the instruction to begin Phase 2.

---KICKOFF---

---

## Quick-Reference: Phase Sequence

| Phase | Action | Deliverable |
|---|---|---|
| 1 | Codebase analysis | `gap_analysis.md` |
| 2 | Test strategy design | `test_strategy.md` |
| 3 | Feature catalogue | `feature_catalogue.yaml` |
| 4 | C# scaffolding | Compilable test projects |
| 5 | Test case generation | Full test matrices |
| 6 | Assembly programs | `.asm` + runner tests |
| 7 | Differential validation | Trace comparison reports |

---

*Plan authored for RetroCore MC68020/030 validation.*
*Technical ground truth: `motorola_68k_020_030_reference.md` — Motorola MC68020 User's Manual (1992), MC68030 User's Manual (1992).*

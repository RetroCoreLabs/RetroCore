# Intel 8086 CPU Port — LLM Briefing

> **Forward pointer (2026-05-18, Phase 8 complete):** the target
> package was renamed from
> `RetroCore.CPU.Intel8086` to
> `RetroCore.CPU.Intelx86` to reflect its current
> scope (8086 / 8088 / 80186 / 80286 / 80386 / 80486 via the
> `CpuLevel` ctor parameter). All "CPU.Intel8086" references below
> mean the renamed `CPU.Intelx86` package; silicon-specific TYPE
> names (`Cpu8086`, `Intel8086Registers`, `RealModeSegmenter`, ...)
> are deliberately retained per the family-package pattern used by
> `Chips.MC68K`.

Self-contained brief for porting the **Intel 8086** CPU from
`Emulated.HW/Intel/CPU/IX86/` into the RetroCoreLabs NuGet ecosystem
as `RetroCore.CPU.Intel8086`. Read this end-to-end
before writing any code. The companion skills cited inline are
authoritative — when this brief disagrees with a skill, the skill
wins.

> **Status when this brief was written (2026-05-17):**
> - Target package `RetroCore.CPU.Intel8086` is an
>   empty scaffold (`TODO.md` only). Nothing else under `src/` or
>   `tests/`.
> - Option E MMU plug-in architecture is in master on MC68K and SPARC
>   (`IAddressTranslator`, `CpuState.Translator`, `CpuState.PhysicalBus`,
>   three-tier dispatch in `MemoryAccess`). 8086 will use this from
>   day 1 — do **not** repeat SPARC's half-retrofit pattern.
> - Reference template: `RetroCore.CPU.SPARC` (canonical
>   Option-E shape) and `RetroCore.CPU.Intel8080` (shape
>   for a small, sealed, dual-surface Intel CPU).
> - Legacy code: `Emulated.HW/Intel/CPU/IX86/` — `CpuX86` is partial
>   class spanning 8086 → 80486 with ~88 handler files in
>   `Instructions/`. Briefing scope is **8086 real-mode only**.
> - Per-package perf-history JSONL infrastructure is on master; the
>   1 M-instruction perf gate is mandatory before declaring the port
>   complete.

## Hard rules — non-negotiable

1. **Option E plug-in ready from day 1.** `CpuState.Translator`
   (nullable `IAddressTranslator`) and `CpuState.PhysicalBus`
   (concrete `SystemBus?`) declared in the initial commit;
   `MemoryAccess.ReadByte`/`ReadWord`/`WriteByte`/`WriteWord`/`FetchInstruction`
   do three-tier dispatch from the start. The 8086 segmented-addressing
   computation routes through `IAddressTranslator.Translate` with the
   active segment selector as the `sideChannel` (see "Segmented
   addressing decision" below). **Do not** retrofit later — SPARC paid
   for that mistake (commit `5612f450a`); copy the SPARC `MemoryAccess.cs`
   shape verbatim.
2. **Use canonical `SystemBus` everywhere.** No subclassed `ISystemBus`,
   no `SystemBusAdapter`. CPUs go through `cpu.Bus.ReadMemory*` /
   `PhysicalBus.ReadPhysical*` only. See
   `feedback_never_subclass_isystembus`.
3. **Preserve every comment verbatim** when lifting code from
   `Emulated.HW/Intel/CPU/IX86/`. URL citations, opcode notes,
   references to 8086tiny / MartyPC / Fake8086, BIOS / DOS quirks all
   stay. See `feedback_preserve_comments_on_migration`.
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`, no `async`/`await`/`Task`.** Use
   `RetroCore.Common.Logger`. See `feedback_no_async`.
5. **No Claude / AI attribution in git commits.**
6. **Per-instruction unit tests required** before declaring the
   instruction "done". Lifted-from-legacy is not "done"; the SPARC
   bar (one test fixture per opcode group, exercising every flag-bearing
   path) is the bar. See `retrocore-cpu-test`.
7. **Hot-path stays non-virtual.** `Cpu8086.ExecuteOne` /
   `ExecuteMany` are concrete (no `override`), `CpuBase` has no
   abstract execute method. See `feedback_cpu_hot_path_non_virtual`.
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`. See `CLAUDE.md`.

## Skills required reading (read in this order)

- `retrocore-cpu-design` — `CpuState` struct shape, dual register
  surface, dispatch table, attribute-based metadata.
- `retrocore-cpu-porting` — 12-phase porting sequence, file
  organisation, completion checklist, perf gating.
- `retrocore-cpu-test` — per-instruction test patterns, flag-flag
  combinations, disassembler validation.
- `retrocore-cpu-mmu` — `IAddressTranslator` plug-in pattern, the
  side-channel idea, software TLB notes. For 8086 the "MMU" is the
  segmentation unit (`seg << 4 + off`), but the same interface
  applies.
- `retrocore-csharp` — coding standards, member ordering, performance
  prohibitions. Especially: `Span`, `Unsafe.Add`,
  `AggressiveInlining`, no `foreach`, branch-free flag computation.

## Segmented addressing — THE critical design decision

Real-mode 8086 linear address = `(seg << 4) + off`. This is THE
question that shapes the entire port. Three options:

### Option (a) — Translator-as-segmenter (RECOMMENDED)

Treat segmented addressing as the Translator's responsibility:

- `cpu.State.Translator` is non-null from machine construction time,
  pointing at a sealed `RealModeSegmenter : IAddressTranslator` class
  shipped inside `RetroCore.CPU.Intel8086` (NOT a
  separate chips package — it's CPU-architecture-intrinsic, not a
  swappable hardware part).
- `MemoryAccess` passes the **active segment selector** (the 16-bit
  segment value, not register number) as the `sideChannel`. Per
  `IAddressTranslator.cs:101`: *"FC0-FC2 on 68K, ASI on SPARC, 0
  elsewhere"* — for 8086 the natural side-channel is the segment
  selector (16-bit), zero-extended into the `int` parameter.
- `RealModeSegmenter.Translate` computes
  `pa = ((uint)sideChannel << 4) + va` with `va` truncated to 16
  bits, masks to 20 bits, returns `space = 0`.
- This puts the architecture in a clean shape for the 80286
  protected-mode follow-up: swap in a `ProtectedModeSegmenter` that
  consults LDT / GDT descriptor caches without changing
  `MemoryAccess` at all.

**Pros:**
- Uniform shape across all RetroCore CPUs (Sun MMU, 68030 PMMU,
  SPARC RMMU, 8086 segmentation are all the same plug-in shape).
- Future-proof for 80286 protected mode and 80386 paging (which is
  literally a multi-level page walk on top of segment translation).
- Debugger memory inspection works naturally:
  `TranslateAtContext(va, kind, segValue, contextOverride=-1, ...)`
  gives the operator the "what physical address does CS:0x1234
  resolve to right now" answer for free.
- Zero-overhead in the common case: `RealModeSegmenter` is sealed,
  `Translate` is `AggressiveInlining`, the body is one shift + add
  + mask — the JIT folds it into the call site.

**Cons:**
- Adds one indirect call (sealed virt, guarded-devirt-friendly) per
  memory access vs. computing in-line in `MemoryAccess`.
- Slightly more code than option (b).

### Option (b) — Compute in MemoryAccess directly

`MemoryAccess.ReadByte` does `uint pa = ((uint)cpu.CurrentDataSeg << 4) + addr;`
right there, bypassing the Translator. `cpu.State.Translator` stays
nullable for the eventual 286+ port that needs it.

**Pros:**
- Marginally faster on paper (no indirect call).
- Less code.

**Cons:**
- Doesn't accommodate 80286 protected mode without rewriting
  `MemoryAccess`. The legacy `CpuX86` already covers 8086 through
  80486 in one partial class precisely because of this kind of
  conflation; we're trying to *escape* that pattern.
- Off-pattern. Every other CPU in the ecosystem uses the Translator
  for non-flat addressing. Reviewers will flag it.

### Option (c) — Hybrid: nullable Translator with in-line fast path

Compute in `MemoryAccess` when `Translator == null` (real mode);
route through Translator when non-null (future protected mode).

**Pros:**
- Best of both worlds for raw real-mode perf.

**Cons:**
- Two code paths for the same thing. Doubles the surface area.
- Cache locality is worse: the rare-path Translator call and the
  common-path in-line compute are both hot in the same loop.

### Recommendation: **Option (a)**.

Adopt Translator-as-segmenter unconditionally. The indirect call cost
is sub-1% in measured Intel8080 throughput (37 M instr/sec on the
dual-surface refactor — see `nuget_dual_surface_registers`); the
architectural payoff is large; the 286/386 follow-up is dramatically
easier.

`RealModeSegmenter` lives in
`Nuget/RetroCore.CPU.Intel8086/src/Translation/RealModeSegmenter.cs`.

### How segment overrides plumb through

8086 instructions can override the default segment with a prefix
byte (`0x26` ES:, `0x2E` CS:, `0x36` SS:, `0x3E` DS:). The decode
loop tracks the active override in a local; before each memory
access, the handler stores the resolved 16-bit segment value into
`CpuState.ActiveSegment` (analogous to SPARC's `ActiveASI`).
`MemoryAccess.ReadByte` reads `cpu.ActiveSegment` and passes it as
the `sideChannel`. After the instruction retires, the next
instruction's prefix loop resets `ActiveSegment` to the default for
that operand (DS for data, SS for `[BP]`-based, ES for string DI,
CS for code fetch).

For instruction fetch specifically, `MemoryAccess.FetchInstruction`
unconditionally sets `cpu.ActiveSegment = cpu.State.CS` before
calling the translator — instruction fetch is never overridable.

## CpuLevel enum — v1 scope

Survey the legacy `CpuType` (`Emulated.HW/Intel/CPU/IX86/CpuX86.cs:134-150`):

```csharp
public enum CpuType { CPU8086, CPU80186, CPU80286, CPU80386, CPU80486 }
```

The legacy `CpuX86` covers all five in one partial class. **Do not
do that.** The new port scope is:

```csharp
public enum CpuLevel
{
    /// <summary>Intel 8086 — the original 1978 16-bit part.</summary>
    Intel8086 = 8086,

    /// <summary>Intel 8088 — same instruction set, 8-bit external data bus. Software-identical to 8086.</summary>
    Intel8088 = 8088,

    // 80186/80286/80386/80486 are out of scope for this package.
    // The 80186 real-mode extensions (BOUND, ENTER, LEAVE, PUSHA, POPA,
    // IMUL imm, immediate-shift) are NOT included in v1. If a downstream
    // machine needs them, port to a follow-up package
    // RetroCore.CPU.Intel80186 that inherits CpuBase
    // independently — do not balloon this one.
}
```

**Rationale:** 8086 vs 8088 differ only in bus width (8 vs 16 bit
external data), which is a machine-level concern (the bus does the
splitting), not a CPU-level one. Software is identical. 80186+ adds
instructions and 80286+ adds protected mode — each is its own port.

If the user pushes back and wants 80186 real-mode in scope, **stop
and ask** before widening; the briefing's recommended scope is
8086/8088 only.

## Package layout

```
Nuget/RetroCore.CPU.Intel8086/
  RetroCore.CPU.Intel8086.sln
  Directory.Build.props
  global.json
  nuget.config
  TODO.md
  CHANGELOG.md
  README.md
  src/
    RetroCore.CPU.Intel8086.csproj
    docs/README.md
    Cpu8086.cs                       ← sealed CpuBase, partial entry point
    Cpu8086.Fetch.cs                 ← prefix loop + opcode fetch + ModR/M decode
    Cpu8086.Interrupts.cs            ← INT/IRET/exception dispatch, IRQ ack
    Cpu8086.Trace.cs                 ← ICpuTracer hook
    CpuState.cs                      ← public mutable struct, fast surface
    CpuLevel.cs                      ← Intel8086, Intel8088
    Intel8086Registers.cs            ← slow surface, [Register]-decorated
    Intel8086Instructionset.cs       ← partial dispatch root
    Intel8086Instructionset.Arithmetic.cs   ← ADD/SUB/ADC/SBB/CMP/INC/DEC/NEG/MUL/IMUL/DIV/IDIV
    Intel8086Instructionset.Logical.cs      ← AND/OR/XOR/NOT/TEST
    Intel8086Instructionset.Shift.cs        ← SHL/SHR/SAR/ROL/ROR/RCL/RCR
    Intel8086Instructionset.DataTransfer.cs ← MOV/XCHG/PUSH/POP/LEA/LDS/LES/LAHF/SAHF
    Intel8086Instructionset.String.cs       ← MOVS/CMPS/SCAS/LODS/STOS/REP/REPE/REPNE
    Intel8086Instructionset.ControlFlow.cs  ← JMP/CALL/RET/Jcc/LOOP/LOOPE/LOOPNE/JCXZ
    Intel8086Instructionset.Flags.cs        ← CLC/STC/CMC/CLD/STD/CLI/STI/CLT - flag ops
    Intel8086Instructionset.IO.cs           ← IN/OUT/INS/OUTS
    Intel8086Instructionset.Bcd.cs          ← AAA/AAS/AAM/AAD/DAA/DAS
    Intel8086Instructionset.Misc.cs         ← NOP/HLT/WAIT/LOCK/ESC/INT/INTO/IRET/BOUND-not
    DispatchTable.cs                 ← 256-entry primary opcode → handler delegate
    GroupHandlers.cs                 ← Group 1/2/3/4/5 sub-opcode dispatch (ModR/M reg field)
    OpcodeAttribute.cs               ← [Opcode] metadata for catalog
    OpHandler.cs                     ← delegate signature
    InstructionFormatter.cs          ← canonical mnemonic text formatter
    MemoryAccess.cs                  ← 3-tier dispatch (Translator → PhysicalBus → flat bus)
    IOAccess.cs                      ← IN/OUT port access via ISystemBus IO methods
    FlagCompute.cs                   ← static branch-free SF/ZF/AF/PF/CF/OF computation
    ModRm.cs                         ← ModR/M byte decode + EA computation
    Translation/
      RealModeSegmenter.cs           ← sealed IAddressTranslator, (seg<<4)+off
    Disassembler/
      Intel8086Disassembler.cs       ← from-fetch-bytes formatter
      Intel8086FetchedInstruction.cs ← FetchedInstructionBase subclass
  tests/
    RetroCore.CPU.Intel8086.Tests.csproj
    Smoke/
      Cpu8086SmokeTests.cs           ← construct, reset, FFFF:0000 fetch
      RealModeSegmenterTests.cs      ← (seg<<4)+off in every quadrant
    Instructions/
      AddTests.cs                    ← all addressing modes, all flag combinations
      SubTests.cs                    ... (one per group)
      MovTests.cs
      ... ~25 fixtures total ...
    Decode/
      ModRmDecodeTests.cs
      PrefixDecodeTests.cs           ← REP/LOCK/segment-override interactions
    Disassembly/
      Intel8086DisassemblerTests.cs
    Functional/
      Cpu8086FunctionalTests.cs      ← SingleStepTests/8088 JSON harness, if feasible
    Inheritance/
      Cpu8086InheritanceTests.cs     ← Registers : RegistersBase, [Register] discovery
    Perf/
      Cpu8086PerfTests.cs            ← 1 M-instruction floor, JSONL history
  perf/
    perf-history.jsonl               ← appended by perf gate, committed
```

## CpuState struct — public mutable fields, dual-surface fast side

Per `retrocore-cpu-design` + `nuget_dual_surface_registers`, the
struct is `public struct` (not `readonly struct`), fields are public,
packing is cache-friendly:

```csharp
public struct CpuState8086
{
    // ── General-purpose 16-bit registers (with 8-bit halves via union semantics) ──
    // We store as 16-bit; AL/AH accessors compute (byte)(AX & 0xFF) / (byte)(AX >> 8).
    // The 8086 has no 32-bit extensions, so a flat ushort is the natural shape.
    public ushort AX;
    public ushort BX;
    public ushort CX;
    public ushort DX;

    // ── Index / pointer registers ──
    public ushort SI;
    public ushort DI;
    public ushort BP;
    public ushort SP;

    // ── Segment registers ──
    public ushort CS;
    public ushort DS;
    public ushort ES;
    public ushort SS;

    // ── Program counter ──
    /// <summary>Instruction pointer (offset within CS). Linear PC is (CS &lt;&lt; 4) + IP.</summary>
    public ushort IP;

    // ── Flags — individual bool fields, branch-free (Musashi-style) ──
    /// <summary>Carry flag (FLAGS bit 0).</summary>
    public bool CF;
    /// <summary>Parity flag (FLAGS bit 2) — set when low byte of result has even parity.</summary>
    public bool PF;
    /// <summary>Auxiliary carry (FLAGS bit 4) — carry between bits 3 and 4 (BCD).</summary>
    public bool AF;
    /// <summary>Zero flag (FLAGS bit 6).</summary>
    public bool ZF;
    /// <summary>Sign flag (FLAGS bit 7).</summary>
    public bool SF;
    /// <summary>Trap flag (FLAGS bit 8) — single-step when set.</summary>
    public bool TF;
    /// <summary>Interrupt-enable flag (FLAGS bit 9) — gates maskable IRQs.</summary>
    public bool IF;
    /// <summary>Direction flag (FLAGS bit 10) — 0 = increment, 1 = decrement for string ops.</summary>
    public bool DF;
    /// <summary>Overflow flag (FLAGS bit 11).</summary>
    public bool OF;

    // ── Segment-override + active-segment side-channel ──
    /// <summary>
    /// Active segment selector for the next memory access. Set by the
    /// instruction handler before invoking MemoryAccess.Read* / Write*;
    /// MemoryAccess passes this to RealModeSegmenter.Translate as the
    /// <c>sideChannel</c>. Reset to the operand's default at the top of
    /// each instruction.
    /// </summary>
    public ushort ActiveSegment;

    /// <summary>
    /// Override-prefix tracker for the current instruction. -1 = no
    /// override; 0..3 = CS/DS/ES/SS resolved from the latest 0x26/0x2E/
    /// 0x36/0x3E prefix byte. The decoder sets this in the prefix loop
    /// and the EA computer consults it when picking the default segment.
    /// </summary>
    public sbyte SegmentOverride;

    /// <summary>REP / REPE / REPNE prefix carry-over for string ops; 0 = none.</summary>
    public byte RepPrefix;

    /// <summary>LOCK prefix latch for one-instruction-scope locking.</summary>
    public bool LockPrefix;

    // ── Execution state ──
    /// <summary>Current opcode being executed — used by trace / debug.</summary>
    public byte CurrentOpcode;

    /// <summary>Halted (HLT) latch. Cleared on interrupt acknowledge.</summary>
    public bool Halted;

    /// <summary>Pending non-maskable interrupt (NMI) latch.</summary>
    public bool NmiPending;

    /// <summary>Pending maskable interrupt request — set by PIC INTR line, cleared on INTA cycle.</summary>
    public bool IntrPending;

    /// <summary>Cycles remaining on the current instruction (cycle-accurate mode).</summary>
    public int Cycles;

    /// <summary>Monotonic retired-instruction counter since last reset.</summary>
    public long TotalInstructionsExecuted;

    // ── Bus references (single heap reference each — documented exception) ──
    /// <summary>System bus for flat-bus fallback and IN/OUT port access.</summary>
    public ISystemBus Bus;

    // ── Option E plug-in — MUST be present from day 1 ──
    /// <summary>
    /// Pluggable address translator. For 8086 real-mode, points at
    /// RealModeSegmenter. For future 80286 protected mode, would point
    /// at a ProtectedModeSegmenter that consults LDT/GDT descriptors.
    /// Never null in production wiring — Cpu8086 throws at construction
    /// if no translator is supplied. The nullable type is kept only so
    /// internal CPU-only tests can construct a flat-bus instance.
    /// </summary>
    public IAddressTranslator? Translator;

    /// <summary>
    /// Concrete-typed SystemBus reference for post-translation dispatch.
    /// Required when Translator is non-null. Kept as the concrete type
    /// (not ISystemBus) so SystemBus.ReadPhysical* — which is
    /// AggressiveInlined — folds into the hot path as a direct call.
    /// </summary>
    public RetroCore.SystemBus.SystemBus? PhysicalBus;
}
```

**Cache-locality packing:** put the 16-bit GP registers and segment
registers contiguous (they're hit on almost every instruction). Put
the bool flags after them. Put the bus references / Translator at
the end (cold, only consulted via wrappers that compiler inlines).

## Intel8086Registers — slow surface (debugger / reflection)

```csharp
public sealed class Intel8086Registers : RegistersBase
{
    // Holds the CpuState by ref to the CPU's struct field.
    // Property wrappers expose [Register]-attributed accessors for
    // reflection-driven debugger UI; the hot path reads/writes the
    // struct directly via Cpu8086.State.AX etc.

    [Register("AX", "Accumulator (16-bit)", Group = "General", Order = 1)]
    public ushort AX { get => _state.AX; set => _state.AX = value; }

    [Register("AL", "Accumulator low byte",  Group = "8-bit",  Order = 1)]
    public byte AL  { get => (byte)(_state.AX & 0xFF);
                      set => _state.AX = (ushort)((_state.AX & 0xFF00) | value); }

    [Register("AH", "Accumulator high byte", Group = "8-bit",  Order = 2)]
    public byte AH  { get => (byte)(_state.AX >> 8);
                      set => _state.AX = (ushort)((_state.AX & 0x00FF) | (value << 8)); }

    // ... same shape for BX/BL/BH, CX/CL/CH, DX/DL/DH ...

    [Register("SI", "Source Index",     Group = "Index", Order = 1)]
    [Register("DI", "Destination Index", Group = "Index", Order = 2)]
    [Register("BP", "Base Pointer",      Group = "Index", Order = 3)]
    [Register("SP", "Stack Pointer",     Group = "Index", Order = 4)]

    [Register("CS", "Code Segment",  Group = "Segment", Order = 1)]
    [Register("DS", "Data Segment",  Group = "Segment", Order = 2)]
    [Register("ES", "Extra Segment", Group = "Segment", Order = 3)]
    [Register("SS", "Stack Segment", Group = "Segment", Order = 4)]

    [Register("IP",    "Instruction Pointer", Group = "Core",   Order = 1)]
    [Register("FLAGS", "Status flags packed",  Group = "Status", Order = 1)]
    // FLAGS getter packs the nine bool fields into a ushort with the
    // reserved 0xF002 baseline (bits 1 always 1; 3,5,15 always 0 on 8086).
}
```

The `[CpuDescription]` attribute on `Cpu8086`:

```csharp
[CpuDescription(
    endian: "LittleEndian",
    addressBits: 20,
    numericPresentation: "Hex",
    callStackConvention: "StackBased",
    stackRegister: "SP")]
```

## Instruction dispatch — variable-length, prefix-driven

8086 instructions are 1–6 bytes (the legacy
`X86InstructionDecoder.cs:32` claims 15 max — that's the 80386+
figure with all prefixes; for 8086, 6 bytes is the real ceiling).

### Decode pipeline

```
1. Reset prefix state:  ActiveSegment = default;  SegmentOverride = -1;
                        RepPrefix = 0;  LockPrefix = false.
2. Prefix loop:
     byte b = MemoryAccess.FetchInstruction(ref state);  // CS:IP
     state.IP++;
     switch (b) {
       case 0x26: SegmentOverride = 0; goto fetch_next;  // ES:
       case 0x2E: SegmentOverride = 1; goto fetch_next;  // CS:
       case 0x36: SegmentOverride = 2; goto fetch_next;  // SS:
       case 0x3E: SegmentOverride = 3; goto fetch_next;  // DS:
       case 0xF0: LockPrefix = true;   goto fetch_next;  // LOCK
       case 0xF2: RepPrefix = 0xF2;    goto fetch_next;  // REPNE/REPNZ
       case 0xF3: RepPrefix = 0xF3;    goto fetch_next;  // REP/REPE/REPZ
       default:   break;  // b is the opcode
     }
3. opcode = b;  state.CurrentOpcode = b;
4. handler = DispatchTable.Primary[opcode];
5. handler(ref state);   // handler fetches ModR/M, displacement, immediate as needed
6. PC increment is done inside the handler via state.IP += operandBytes.
```

The 8086 has **no SIB byte** (introduced in 80386) — only ModR/M.
This simplifies EA decode significantly compared to the legacy
`Emulated.HW/Intel/CPU/IX86/` code which carries 80386+ baggage.

### DispatchTable shape

```csharp
internal static class DispatchTable
{
    /// <summary>Primary opcode → handler delegate; 256 entries.</summary>
    public static readonly OpHandler[] Primary = new OpHandler[256];

    /// <summary>
    /// Group dispatch tables for opcodes whose actual operation comes
    /// from the ModR/M.reg field. Indexed [group][reg(3 bits)].
    /// Group 1: 0x80/0x81/0x82/0x83 (immediate arithmetic)
    /// Group 2: 0xD0/0xD1/0xD2/0xD3 (shift/rotate)
    /// Group 3: 0xF6/0xF7 (TEST/NOT/NEG/MUL/IMUL/DIV/IDIV)
    /// Group 4: 0xFE (INC/DEC byte)
    /// Group 5: 0xFF (INC/DEC/CALL/JMP/PUSH word)
    /// </summary>
    public static readonly OpHandler[][] Groups = new OpHandler[6][];

    static DispatchTable()
    {
        // Default: every slot starts as OpHandlers.Invalid (raises #UD-equivalent).
        for (int i = 0; i < 256; i++) Primary[i] = OpHandlers.Invalid;
        Instructionset.RegisterAll(Primary, Groups);
    }
}

public delegate void OpHandler(ref CpuState8086 state);
```

### ModR/M decode (no SIB on 8086)

The 8086 has 8 EA modes selected by `mod:r/m`:

| mod | r/m | EA computation |
|---|---|---|
| 00 | 000–101 | `[BX+SI]`, `[BX+DI]`, `[BP+SI]`, `[BP+DI]`, `[SI]`, `[DI]`, **`[disp16]`** (special: r/m=110, mod=00 ⇒ direct), `[BX]` |
| 01 | 000–111 | same + signed 8-bit displacement |
| 10 | 000–111 | same + signed 16-bit displacement |
| 11 | 000–111 | register (no memory; AL/CL/DL/BL/AH/CH/DH/BH for byte, AX/CX/DX/BX/SP/BP/SI/DI for word) |

EA default segment is **DS** except for r/m forms involving BP
(`[BP+SI]`, `[BP+DI]`, `[BP+disp]`) where it's **SS**. The
`SegmentOverride` byte from the prefix loop overrides that.

```csharp
internal static class ModRm
{
    public readonly struct DecodedEa
    {
        public readonly ushort Offset;
        public readonly ushort DefaultSeg;   // 16-bit segment value, not register #
        public readonly bool IsRegister;     // mod=11
        public readonly byte  RegOrRm;       // for register form
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DecodedEa Decode(ref CpuState8086 s, byte modrm, bool wordSize)
    {
        // ... see Emulated.HW/Intel/CPU/IX86/Instructions/* for reference ...
    }
}
```

## Flags computation — branch-free, Musashi-style

Per `retrocore-csharp` §performance, every flag is computed without
conditional branches. Reference shapes:

```csharp
// CF for ADD8:  (a + b) >> 8
state.CF = (sum > 0xFF);

// ZF:  result == 0
state.ZF = (result8 == 0);

// SF: top bit
state.SF = (result8 & 0x80) != 0;

// AF: carry between bit 3 and bit 4
state.AF = (((a ^ b ^ result8) & 0x10) != 0);

// PF: parity of low byte (use Hamming-weight LUT or POPCNT-style)
state.PF = ParityLut[result8 & 0xFF];

// OF for ADD8: signs of operands match AND differ from result
state.OF = (((a ^ result8) & (b ^ result8) & 0x80) != 0);
```

`ParityLut` is a `static readonly byte[256]` initialised once at
type-load time; lookup is one indexed read.

For 16-bit ops, swap masks: `0x8000`, `0xFFFF`, `(result16 >> 16)`,
etc. PF is **always** computed over the low byte only (8086 quirk).

## Memory access — Option E from day 1

`MemoryAccess.cs` mirrors the SPARC shape verbatim
(`src/CPU/RetroCore.CPU.SPARC/src/MemoryAccess.cs`):

```csharp
internal static class MemoryAccess
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadByte(ref CpuState8086 s, ushort offset)
    {
        IAddressTranslator? t = s.Translator;
        if (t != null)
        {
            if (!t.Translate(offset, AccessKind.Read, s.ActiveSegment,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseGpFault(ref s, offset, fault, isWrite: false);
                return 0;
            }
            return s.PhysicalBus!.ReadPhysical(pa, space);
        }

        // Flat-bus fallback (CPU-only tests).
        return s.Bus.ReadMemory((uint)((s.ActiveSegment << 4) + offset) & 0xFFFFFu);
    }

    // ... ReadWord (little-endian), WriteByte, WriteWord, FetchInstruction ...

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte FetchInstruction(ref CpuState8086 s)
    {
        s.ActiveSegment = s.CS;
        IAddressTranslator? t = s.Translator;
        if (t != null)
        {
            if (!t.Translate(s.IP, AccessKind.InstructionFetch, s.CS,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseCodeFault(ref s, s.IP, fault);
                return 0;
            }
            return s.PhysicalBus!.ReadPhysical(pa, space);
        }
        return s.Bus.ReadMemory((uint)((s.CS << 4) + s.IP) & 0xFFFFFu);
    }
}
```

**WriteWord must split unaligned cross-page accesses** — the 8086
allows word access at any byte offset; a word at offset `0xFFFF`
wraps to offset `0x0000` of the same segment. Handle the wrap
explicitly (two single-byte writes when `(offset == 0xFFFF)`).

### Fault delivery

8086 doesn't have a real GP fault (#GP is 80286+). On 8086, address
wrap is silent (`(seg<<4)+off` mod 1 MB). The only "fault" the
translator can produce on 8086 is `TranslationFault.BusError` for
references above the 20-bit address space — which on real 8086
silicon just wraps. **For real mode, the segmenter never returns
false.** The fault handling code is a stub for the eventual 80286
port. Document this clearly in `RealModeSegmenter.cs`:

```csharp
// Real-mode 8086: this translator never returns false. The 20-bit
// physical address is computed as ((seg << 4) + off) & 0xFFFFF —
// wrap is silent silicon behaviour, not a fault. The out fault
// parameter is always set to TranslationFault.None.
```

## I/O port access — separate 64 KB I/O space

8086 has a 16-bit I/O port address space, accessed via `IN` / `OUT`
(and `INS` / `OUTS` for string I/O). The `ISystemBus` already exposes
I/O port accessors:

```csharp
// IOAccess.cs
internal static class IOAccess
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadPort(ref CpuState8086 s, ushort port)
        => s.Bus.ReadIO(port);   // or whatever the canonical name is — verify

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WritePort(ref CpuState8086 s, ushort port, byte value)
        => s.Bus.WriteIO(port, value);

    // 16-bit IN/OUT: legacy ports may register one chip per byte port,
    // so 16-bit accesses split into two single-byte accesses unless the
    // bus exposes a 16-bit overload. Verify against MachineBuilder.IO()
    // shape.
}
```

**Honest unknown:** the canonical `ISystemBus` IO method names need
verification — `ReadIO`/`WriteIO`/`ReadIOPort`/`WriteIOPort` —
survey `src/Core/RetroCore.Abstractions/src/Bus/ISystemBus.cs`
before writing the IOAccess wrapper.

## Interrupt model

8086 has three interrupt sources:

1. **NMI** — non-maskable, vector 2, edge-triggered, latched into
   `state.NmiPending`. Serviced at the next instruction boundary
   regardless of `IF`.
2. **INTR** (single line, no PIC built in) — maskable by `IF=0`,
   level-sensitive. The 8259 PIC sits on the machine and asserts
   INTR; on INTA cycle, the CPU fires `OnInterruptAcknowledge` so
   the machine asks the PIC for the vector byte (per the legacy
   `CpuX86.cs:114`).
3. **Software interrupts** — `INT n` / `INT 3` / `INTO`. Dispatched
   via the IVT at physical `[0..0x3FF]`: vector `n` reads CS:IP from
   `[n*4 + 2]:[n*4]` (16-bit segment, 16-bit offset).

**Exceptions** in 8086 silicon are limited:
- `0x00` Divide error (DIV/IDIV overflow or divide-by-zero)
- `0x01` Single-step (TF=1 after instruction retires)
- `0x02` NMI
- `0x03` Breakpoint (INT 3)
- `0x04` Overflow (INTO when OF=1)

No #UD on 8086 — invalid opcodes either get silently treated as NOP
or cause hangs depending on encoding. Recommendation: route invalid
opcodes through `OpHandlers.Invalid` which logs via `Logger.Log` at
`LogLevel.CPU` and treats as one-byte NOP. Document the divergence
from silicon.

### Interrupt service sequence

```csharp
internal static void DeliverInterrupt(ref CpuState8086 s, byte vector)
{
    // Push FLAGS, then CS, then IP (matches silicon order).
    PushWord(ref s, PackFlags(ref s));
    PushWord(ref s, s.CS);
    PushWord(ref s, s.IP);

    // Clear IF and TF (atomic with the push).
    s.IF = false;
    s.TF = false;

    // Read new CS:IP from IVT.
    uint vecAddr = (uint)(vector * 4);
    s.ActiveSegment = 0;  // IVT lives in segment 0
    ushort newIp = MemoryAccess.ReadWord(ref s, (ushort)vecAddr);
    ushort newCs = MemoryAccess.ReadWord(ref s, (ushort)(vecAddr + 2));
    s.CS = newCs;
    s.IP = newIp;
}
```

`IRET` reverses the sequence — pop IP, CS, FLAGS.

## Disassembler

Mirror `Cpu8080Disassembler.cs` shape: a sealed class taking a fetch
delegate `Func<uint, byte>` (or `ref` byte reader), returning a
`Intel8086FetchedInstruction : FetchedInstructionBase` with:

- `StartAddress` — linear (CS:IP-resolved) start
- `InstructionSize` — total bytes including prefixes
- `Mnemonic` — canonical text (`"ADD AX,BX"`, `"MOV [BX+SI+0x10],AL"`)
- `OperandText` — for tracer integration
- `IsControlFlow`, `IsConditionalBranch`, `IsCall`, `IsReturn` flags
  (from the legacy `Instruction.Flags`)

Lift the bulk of `Emulated.HW/Intel/CPU/IX86/DisAssembler.cs` —
preserve every comment — but **drop** the 80286/80386/80486-specific
formatting paths.

## Performance gate

Mirror `Intel8080PerfTests` (the 8080 package's gate is the closest
analogue):

```csharp
[TestFixture]
public class Cpu8086PerfTests
{
    [Test]
    public void Perf_TightNopLoop_MeetsFloorAndRecordsHistory()
    {
        var bus  = new FlatTestBus(1024 * 1024);
        var cpu  = new Cpu8086(bus, CpuLevel.Intel8086);
        // Fill segment 0 with 0x90 (NOP), 1 M instructions.
        for (uint i = 0; i < 1_000_000; i++) bus.WriteMemory(i, 0x90);
        cpu.Reset();
        cpu.State.CS = 0;
        cpu.State.IP = 0;

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 1_000_000; i++) cpu.ExecuteOne();
        sw.Stop();

        double ips = 1_000_000.0 / sw.Elapsed.TotalSeconds;
        Assert.That(ips, Is.GreaterThan(1_000_000.0),
            "Cpu8086 floor: > 1 M instr/sec on tight NOP loop");

        PerfHistory.Append(
            package: "RetroCore.CPU.Intel8086",
            scenario: "TightNopLoop",
            instructions: 1_000_000,
            seconds: sw.Elapsed.TotalSeconds);
    }
}
```

Records to `Nuget/RetroCore.CPU.Intel8086/perf/perf-history.jsonl`.

**Expected baseline:** ≥ 15 M instr/sec on the user's machine.
Intel8080 hits 37 M; 8086 is ~2× the per-instruction work (prefix
loop, ModR/M, segmentation), so 15–20 M is the realistic target. The
hard gate is 1 M — well under any reasonable implementation.

## 8-point completion checklist

Per `retrocore-cpu-porting`:

1. **Build clean** — `dotnet build` zero warnings, zero errors.
2. **All tests pass** — `dotnet test` green across smoke / decode /
   per-instruction / disassembler / inheritance / perf fixtures.
3. **`Intel8086Registers : RegistersBase` wired** — `[Register]`
   attributes on all public state, reflection discovery works.
4. **Functional inheritance test green** — confirms the dual surface
   stays in sync.
5. **Per-instruction tests for every opcode group** in `Instructions/`
   subfolder. Lift handlers + lift tests + write new tests for any
   path that was implicitly tested in legacy.
6. **1 M-instruction perf test green** with history appended to
   JSONL. Hard floor 1 M instr/sec.
7. **README + CHANGELOG updated** — README describes scope (8086/8088
   real-mode only), CHANGELOG records every commit's user-facing
   change.
8. **No pending blocker tracked in TODO.md** — clear ownership and
   blockers before marking Done.

See `feedback_finish_cpu_before_next` — Wave-2 chain doesn't move on
until this CPU is 100% complete.

## What you can defer

These are explicitly NOT in v1 scope:

- **8087 FPU (x87 stack)** — `ESC` opcodes go to `OpHandlers.Esc`
  which is a one-line stub: log + advance PC. No FPU emulation.
  Minix doesn't need it; DOS programs that need x87 are out of scope.
- **80186 real-mode extensions** (BOUND, ENTER, LEAVE, PUSHA, POPA,
  IMUL imm, immediate-shift). The opcodes exist in legacy but stay
  routed to `OpHandlers.Invalid` in v1.
- **Halt-and-catch-fire / undocumented opcode** behaviour. Real 8086
  silicon has lockup encodings; we don't emulate them. Invalid opcodes
  log and NOP.
- **Cycle-accurate timing** — count instructions, not cycles. The
  `Cycles` field exists on CpuState for future cycle-accurate mode
  but stays at 1 per instruction in v1.
- **Prefetch queue (BIU)** — 8086 has a 6-byte instruction prefetch
  queue with self-modifying-code quirks (SMC writes don't see the
  prefetch). Emulating this is its own multi-week task. v1 fetches
  on-demand; SMC works naively.
- **Single-stepping (`TF` trap)** beyond setting the flag. The trap
  fires at instruction boundary when `TF=1`; that mechanism must be
  in place but the debugger integration via TF is downstream.

## What you MUST NOT defer

- **Real-mode segmented addressing** — the entire Option E
  Translator wiring (`RealModeSegmenter`, `ActiveSegment`,
  segment-override prefix handling).
- **All 8 GPRs** — AX/BX/CX/DX/SI/DI/BP/SP plus their 8-bit halves
  for AX–DX. Missing any is a guaranteed Minix boot failure.
- **All 4 segment registers** — CS/DS/ES/SS. (FS/GS are 80386+; skip.)
- **All 9 flag bits** — CF/PF/AF/ZF/SF/TF/IF/DF/OF. Plus the FLAGS
  pack/unpack with reserved bits (bit 1 always 1, bits 3/5/15 always
  0 on 8086, bits 12–15 always 1 on 8086 — verify against Intel
  manual).
- **All prefix byte handling** — segment overrides (4 of them),
  REP/REPE/REPNE (2 of them), LOCK. Without these, string ops and
  most non-trivial code fail.
- **`IF` and `TF` semantics on interrupt entry/exit** — IRQ ack
  clears IF and TF atomically with the IVT push/jump; IRET pops
  FLAGS which restores them. Without this, every nested IRQ hangs.
- **INT/IRET pair** including the IVT lookup at segment 0.
- **DIV/IDIV with exception on divide-by-zero or overflow** (vector
  0x00). DOS uses this; Minix uses this; not having it is fatal.
- **String operations (MOVS/CMPS/SCAS/LODS/STOS)** with proper DF
  direction, segment override, REP loop counting in CX. DOS
  filesystem and Minix block I/O routinely use these.

## Honest unknowns to flag before committing

1. **ISystemBus I/O port API surface.** Does `ISystemBus` expose
   `ReadIO(ushort port)` / `WriteIO(ushort port, byte value)` already,
   or is the I/O surface a separate interface? Survey
   `src/Core/RetroCore.Abstractions/src/Bus/ISystemBus.cs`
   and `MachineBuilder.IO()` before wiring `IOAccess.cs`. If the API
   is missing, decide: extend `ISystemBus`, or add a parallel
   `IIOBus` interface. Lean: extend `ISystemBus`, since I/O is a
   first-class CPU concern.

2. **Whether `IAddressTranslator.Translate` is called per-byte for
   16-bit word accesses.** SPARC's `ReadHalf` translates once
   per-halfword; on 8086, a word access could straddle a segment
   wrap (offset 0xFFFF + 1 byte = offset 0x0000 same segment). Two
   options:
   - (a) Translate the offset, then translate offset+1 (two calls).
   - (b) Translate offset, then physical+1 within the same physical
     page (one call).
   Option (b) is faster but wrong when (seg<<4)+offset wraps the
   20-bit physical address. Option (a) is correct and slow. Pick (a)
   and document; the perf hit is sub-2% on typical code.

3. **Whether the legacy `Bios.glaBios` array can be ported verbatim
   to the machine package.** The CPU port itself doesn't ship a
   BIOS, but the machine port does — flag this for
   `pcxt-machine-port-briefing.md`.

4. **Whether `CpuBase` has an `OnInterruptAcknowledge` event already**
   or if the legacy `Func<byte>?` callback shape needs to be reshaped
   as a typed delegate per project rules ("never use `event Action`").
   Survey `src/Core/RetroCore.CPU.Base/src/`. Likely
   declare `public delegate byte InterruptAcknowledgeHandler();` +
   `public event InterruptAcknowledgeHandler? OnInterruptAcknowledge`
   on `Cpu8086`.

5. **Decimal-adjust (DAA/DAS/AAA/AAS) corner cases.** The legacy
   handlers in `Emulated.HW/Intel/CPU/IX86/Instructions/DAA.cs`
   etc. were debugged against MartyPC and 8086tiny. Lift verbatim
   and add tests cross-referencing the SingleStepTests/8088 vectors
   for these specifically — they're the highest-bug-density opcodes
   in any 8086 emulator. Do not "improve" them.

6. **Whether SingleStepTests/8088 JSON test harness is in scope.**
   The legacy code refers to <https://github.com/SingleStepTests/8088>.
   This is gold-standard validation but is its own integration
   effort. Recommend: include the harness as an `[Explicit]` test
   fixture (off by default), with a TODO to enable in a follow-up.
   Ask the user whether to defer or include.

7. **Number of instruction-handler files.** Legacy has ~88 in
   `Instructions/`. The brief proposes ~12 partial-class files
   grouping by category (Arithmetic, Logical, Shift, etc.). If lifting
   verbatim is faster than re-grouping, start with the legacy
   layout and consolidate later. Either is fine; the **content** is
   what matters.

8. **Whether `Cpu8086` should inherit `CpuBase` directly or sit
   under a new `Intel86FamilyCpuBase`** in anticipation of 80186/80286
   ports. Lean: direct inheritance. Per `feedback_analyse_reuse_before_coding`,
   build the second part *before* introducing a base class — speculative
   abstraction is a maintenance liability.

## Stop and ask

Do not guess. Stop and ask when:

- The user pushes to widen scope to 80186/80286/80386 in this
  package. Refuse and cite "Hard rules #1 + CpuLevel enum scope".
- The 397 SPARC tests or the 1505 MC68K tests fail after one of your
  commits — the new code is wrong (memory
  `feedback_never_change_unit_tests`).
- You find an `ISystemBus` shape mismatch that would require changing
  the interface. Ask before extending; the interface is shared with
  every other CPU and chip.
- The SingleStepTests/8088 harness inclusion question (see Unknown
  #6) hits a deciding milestone.
- A legacy handler references something not in the new ecosystem
  (legacy `IOPorts`, legacy `CpuDebugger`, legacy `ctx`). These are
  off-pattern; replace with the new equivalents (`ICpuTracer`,
  `IDebuggerHost`, `ref state`) and ask if the replacement isn't
  obvious.

## Commit cadence

One commit per logical unit; never commingle CPU plumbing changes
with instruction additions:

1. Package scaffolding (csproj, README, sln, empty Cpu8086 + CpuState
   shell) — empty package builds.
2. `CpuState8086` struct + `Intel8086Registers` slow surface +
   inheritance test fixture.
3. `RealModeSegmenter : IAddressTranslator` + unit tests covering
   wrap cases.
4. `MemoryAccess.cs` three-tier dispatch + smoke tests for read/write
   through both translator and flat-bus paths.
5. `ModRm.Decode` + decode unit tests covering every (mod, r/m)
   combination, both byte and word.
6. Prefix loop in `Cpu8086.Fetch.cs` + prefix decode tests (segment
   override + REP/REPE/REPNE + LOCK).
7. `DispatchTable` + `OpHandler` delegate + first handler batch:
   MOV (all variants), PUSH/POP. Per-instruction tests.
8. Arithmetic: ADD/SUB/ADC/SBB/INC/DEC/CMP/NEG. Branch-free flag
   computation tests.
9. Logical + shift: AND/OR/XOR/NOT/TEST/SHL/SHR/SAR/ROL/ROR/RCL/RCR.
10. Control flow: JMP (near + far + short), CALL, RET, RETF, all
    Jcc, JCXZ, LOOP/LOOPE/LOOPNE.
11. String ops: MOVS/CMPS/SCAS/LODS/STOS with REP prefix integration.
12. I/O: IN/OUT/INS/OUTS via `IOAccess`. Verify `ISystemBus` IO API
    first (Unknown #1).
13. Interrupts: INT/INTO/IRET + IVT lookup + INTR ack delegate.
14. Multiply/divide: MUL/IMUL/DIV/IDIV with divide-by-zero exception.
15. BCD: AAA/AAS/AAM/AAD/DAA/DAS — verify against SingleStepTests/8088
    vectors specifically.
16. Disassembler — lift from `Emulated.HW/.../DisAssembler.cs`,
    preserve comments, drop 80286+ formatting.
17. Performance gate — 1 M-instruction NOP loop, JSONL history.
18. README + CHANGELOG + PORT-STATUS.md row update.

Status update after each commit — one-paragraph summary in the chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across all new fixtures (smoke + decode + per-
   instruction + disassembler + inheritance + perf).
3. Perf gate measurement (instr/sec) — expected ≥ 15 M on baseline.
4. Confirmation that `[CpuDescription]` reflection works (debugger
   discovers Cpu8086 with `endian=LittleEndian, addressBits=20`).
5. Confirmation that `Intel8086Registers` slow surface enumerates
   all `[Register]`-decorated properties for the debugger UI.
6. Honest list of unknowns / blockers encountered.
7. Recommended next package — almost certainly
   `RetroCore.Machines.PCXT`.

## Cross-references

- **Companion machine brief**: `DOCS/Architecture/pcxt-machine-port-briefing.md`
- **Canonical CPU template**: `src/CPU/RetroCore.CPU.SPARC/src/`
  (esp. `CpuState.cs`, `MemoryAccess.cs` — Option E shape).
- **Shape template for a small Intel CPU**: `src/CPU/RetroCore.CPU.Intel8080/src/`
- **Option E interface**: `src/Core/RetroCore.Abstractions/src/Cpu/IAddressTranslator.cs`
- **Legacy CPU**: `Emulated.HW/Intel/CPU/IX86/` — `CpuX86.cs`,
  `Registers.cs`, `InstructionSet*.cs`, `Instructions/` (~88 files),
  `X86InstructionDecoder.cs`, `DisAssembler.cs`.
- **Legacy docs**: `Emulated.HW/Intel/CPU/IX86/Doc/instruction-set.md`,
  `instruction-decoding.md`, `x86-instruction-set-analysis.md`,
  `Instruction-Coverage-Analysis.md`.
- **External reference**:
  - Intel 8086 Family User's Manual (PDF in legacy comment block).
  - <https://www.pastraiser.com/cpu/i8086/i8086_opcodes.html> — opcode chart with EA.
  - <https://www.felixcloutier.com/x86/index.html> — per-instruction spec.
  - MAME `src/devices/cpu/i86/i86.cpp` — cross-reference for behaviour.
  - 8086tiny — minimal C reference (license-compatible MIT).
  - MartyPC — modern Rust reference with test vectors.
  - SingleStepTests/8088 — JSON test harness (Unknown #6).
- **Skills**: `retrocore-cpu-design`, `retrocore-cpu-porting`,
  `retrocore-cpu-test`, `retrocore-cpu-mmu`, `retrocore-csharp`.
- **Memory entries**: `nuget_cpu_base_architecture`,
  `nuget_cpu_construction_pattern`, `nuget_dual_surface_registers`,
  `nuget_perf_tracking_requirement`,
  `feedback_never_subclass_isystembus`,
  `feedback_cpu_hot_path_non_virtual`,
  `feedback_preserve_comments_on_migration`,
  `feedback_finish_cpu_before_next`, `feedback_no_async`.

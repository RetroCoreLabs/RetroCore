# Cycle timing — the "good-enough" table-driven model  [AUTHORITATIVE]

Decision date: 2026-06-25. **This supersedes the cycle-EXACT plan.** The two
companion docs `cycle-accurate-design.md` and `cycle-accurate-implementation.md`
(BIU + prefetch queue + per-cycle `CYCL` matching) are **PARKED** — kept for
reference, not the active plan. The user chose the good-enough model to keep
**hot-path overhead minimal**; we are NOT pursuing per-cycle SingleStepTests
`CYCL` conformance.

Full path: `src\CPU\RetroCore.CPU.Intelx86\docs\cycle-timing-good-enough.md`

---

## What we are building

A **table-driven cycle estimate** modelled on a published per-instruction
timing-table approach (i86 / i286 / i386):
per-instruction cycle cost computed from (a) a per-CPU base-cost timing slot,
(b) the effective-address calculation cost for memory operands, and (c) runtime
adjustment in the handful of variable-cost instructions. `ExecuteOne` returns
the computed total so a machine scheduler can tick devices. **No BIU, no
prefetch queue, no per-cycle bus trace.**

Honest accuracy statement: this matches real silicon **approximately** — good
enough to run software with believable timing. It deliberately does NOT model
the prefetch-queue interaction, so it will NOT reproduce the dbalsom `CYCL`
per-cycle traces, and a single computed number cannot match the full spread of
captured totals (opcode `01` showed 22 distinct totals). We validate the
computed total against the captured **minimum / full-queue baseline** (the
no-stall case) within a documented tolerance — see §5.

---

## Decisions (all confirmed with the user)

 1. **Drop cycle-exact.** Good-enough table-driven model only.
 2. **NOT attribute-driven.** Verified: the x86 `DispatchTable` is populated by
    explicit per-level assignment (`Primary[0x88] = OpMov_88_...`), with NO
    `[Opcode]` attributes or reflection. Adding a cycle ATTRIBUTE would require
    a new reflection pass + decorating ~256 static methods for ZERO hot-path
    benefit. Instead: a **sibling data table** filled the same way as `Primary`.
 3. **Per-CPU tables — FIVE profiles.** 8086, 8088, 80186, 80286, 80386 all
    differ. Notably **8086 ≠ 8088**: the 8088's 8-bit bus adds a penalty on
    every 16-bit memory access the 8086 does not pay. Published references
    ship separate timing arrays per device; we mirror that.
 4. **One scalar per opcode is NOT enough** (verified against the published
    tables): the model is
    **named timing slots + register/memory form + EA cost + variable-handler
    adjustment**, not a flat `byte[256]`.
 5. **EA cost is computed in `ModRm.Decode16` / `Decode32`** (which already
    switch on mod/rm) into a new `CpuState8086.EaCycles` field; +2 for a
    segment-override prefix. Mirrors `m_i8086_ea_timing[]`.
 6. **Minimal hot-path overhead.** Cost accumulates into a `CpuState8086`
    field; `ExecuteOne` returns it via the existing `AccountInstruction`. A
    handler that hasn't been wired yet falls back to a safe default so the
    rollout is incremental and never breaks the build or the 717-test gate.

---

## Components

### 1. Timing slots + per-CPU tables — `src/CycleTiming/CycleTables.cs`

A named timing-slot enum (a fixed `i8086` timing layout: EXCEPTION, IRET, the
INT slots, flag ops, ALU_RR / ALU_RM / ALU_MR / ALU_RI / ALU_MI, MOV variants,
JMP/CALL/RET families, shift/rotate, MUL/DIV, string ops, …). For each CPU
profile a `byte[]` indexed by that enum, ported from published timing arrays:

```csharp
internal enum T : byte { Exception, Iret, IntV, ... AluRR, AluRM, AluMR, ... }

internal static class CycleTables
{
    internal static readonly byte[] I8086  = { /* published 8086 timing */ };
    internal static readonly byte[] I8088  = { /* + 8-bit-bus penalties */ };
    internal static readonly byte[] I80186 = { ... };
    internal static readonly byte[] I80286 = { ... };
    internal static readonly byte[] I80386 = { ... };

    // 8086 EA-timing, indexed by (mod,rm); mirrors m_i8086_ea_timing[].
    internal static readonly byte[] Ea8086 = { 7,8,8,7,5,5,6,5, /* mod=1 */ 11,... };

    internal static byte[] For(CpuLevel level) => level switch { ... };
}
```

### 2. State fields — `CpuState8086`

```csharp
internal byte[] Timing;       // selected per CpuLevel at construction (ref to CycleTables.For)
internal byte[] EaTiming;     // selected per CpuLevel
internal int InstructionCycles;   // accumulator, reset per instruction
internal byte EaCycles;           // set by ModRm.Decode, added when a memory operand is used
```

### 3. EA cost in the decoder

`ModRm.Decode16` sets `cpu.EaCycles` from the (mod,rm) pair via `EaTiming`,
plus 2 when `cpu.SegmentOverride >= 0`. Register-direct (mod=3) leaves it 0.

### 4. Timing is applied CENTRALLY — NOT in the handlers

This is the key structural decision (and the correct answer to "do we add a
`Timing.Add` to every handler?" — **no**). Instruction handlers carry **zero**
timing code. Instead:

 - A **level-independent `opcode → {regSlot, memSlot}` map** lives in
   `CycleTables.OpSlotReg[256]` / `OpSlotMem[256]`, built once. The SAME opcode
   uses the SAME slot on every CPU; only the slot VALUE differs per level (the
   per-level `Timing[]` arrays). The reg-vs-mem DIRECTION is fixed by the opcode
   byte, so one `{reg,mem}` pair per opcode suffices for non-group opcodes.
 - `ExecuteOne`, after dispatch, knows the operand form from `s.EaCycles`
   (>0 ⟺ memory operand decoded) and computes the cost in ONE place:
   `cost = Timing[slot] + (memory ? EaCycles : 0) + overrideSurcharge`.
 - `Timing.cs` keeps `AddRaw(ref s, delta)` ONLY for the genuinely runtime-
   variable instructions (conditional branches taken/not, shift-by-CL `+4×count`,
   REP string `+count×per-iter`) — those add their delta from inside their own
   handler because the cost depends on data only the handler has. That is ~30
   opcodes, not 200. (`Add`/`AddMem` slot helpers remain available but are not
   the primary path.)
 - Group opcodes (0x80-0x83, 0xC0-0xC1, 0xD0-0xD3, 0xF6-0xF7, 0xFE-0xFF) and
   the 0x0F escape are left `Unmapped` for now (sub-op via ModR/M.reg) — a later
   increment adds a group sub-map keyed on the decoded reg field; until then
   they hit `DefaultCycles`.

### 5. `ExecuteOne` wiring

```csharp
s.Cycles = 0;                  // accumulator (reuses the CpuState8086.Cycles field)
s.EaCycles = 0;
... prefix loop + dispatch (handlers add ONLY a variable delta, if any) ...
bool mem = s.EaCycles > 0;
CycleSlot slot = mem ? CycleTables.OpSlotMem[opcode] : CycleTables.OpSlotReg[opcode];
if (slot != CycleTables.Unmapped)
{
    s.Cycles += Timing[(int)slot];
    if (mem) s.Cycles += s.EaCycles;
    if (s.SegmentOverride >= 0) s.Cycles += Timing[(int)CycleSlot.Override];
}
int cycles = s.Cycles > 0 ? s.Cycles : DefaultCycles;
AccountInstruction(cycles);
return cycles;
```

`DefaultCycles` (a small constant) covers opcodes not yet wired so the rollout
is incremental: an unwired opcode returns a believable default instead of 0,
the build stays green, and the 717-test gate (which doesn't assert cycles) is
unaffected.

---

## Validation

 - Reuse the Step-0 `MooCycleReadout`: for each opcode compare our computed
   total against the captured **minimum** (full-queue, no-stall) from `CYCL`.
   Document tolerance; "good enough" explicitly does not match the spread.
 - The existing 717 unit tests + register/memory conformance gate must stay
   green (they do not assert cycle counts).

---

## Rollout order

 1. Foundation: `CycleTables` (8086 + 8088 numbers), `EaCycles` in the decoder,
    `Timing` helper, `ExecuteOne` wiring + `DefaultCycles` fallback. Build clean.
 2. Wire handler groups to their slots, group by group, validating totals
    against the readout (ALU, MOV, stack, jumps/calls, shifts, string, mul/div).
 3. Fill 80186 / 80286 / 80386 profiles + validate against their corpora.

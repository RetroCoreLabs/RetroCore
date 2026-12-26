# SPARC CPU — Performance Improvement Plan

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\docs\perf-imporvement.md`

**Status:** Plan — not yet started. Awaiting go-ahead before implementation.
**Last update:** 2026-05-19
**Owner:** —
**Baseline:** ~25–33M instr/sec on `MB86900 / TightLoopNOP` (i7-12700, .NET 9 Release) — see `perf\perf-history.jsonl`.

---

## 1. Background

Performance analysis of `SPARCCpu.ExecuteOne` and the two-level delegate dispatcher identified five candidate optimisations. They are listed in `todo-plan.md` and the conversation transcript that produced this document. Ranked by expected return-on-effort:

| # | Item | Risk | Expected gain | Notes |
|---|------|------|--------------|-------|
| 1 | Remove PC/NPC reconciliation block in `ExecuteOne` | medium | 3–5 % | Requires handler contract unification |
| 2 | Lazy PSR↔ICC sync (drop the eager `SyncPSR` after every cc op) | low | 4–8 % | Many cc ops never read PSR back |
| 3 | Cache `ActiveASI` instead of re-deriving in `FetchInstruction` | low | 1–2 % | Cheap, isolated |
| **4** | **`PhysIndex[32]` branchless register lookup table** | **medium** | **10–15 %** | **Subject of this document** |
| 5 | Predecoded basic-block cache (QEMU TCG-lite) | high | 20–40 % | Large architectural change; deferred |

This document covers **#4 only**. It is the biggest single static win that does **not** require an architectural change. #5 is the only lever larger than #4 but is out of scope until the smaller wins are banked.

---

## 2. The problem

Every integer ALU instruction calls `RegisterAccess.ReadReg` / `WriteReg` 3 times on the v7/v8 path (rs1, rs2, rd) — typical hot path. The current implementation (see `src\RegisterAccess.cs` lines 24-81) costs **3 branches plus a modulo** per call:

```csharp
public static unsafe uint ReadReg(ref CpuState cpu, int reg)
{
    if (reg == 0) return 0;                       // branch 1 (predictable)
    if (reg < 8) return cpu.RegFile[reg];         // branch 2 (NOT predictable — rs1/rs2 vary)
    int physReg;
    if (reg < 24)                                  // branch 3 (NOT predictable)
        physReg = cpu.WindowBase + (reg - 8);
    else {
        int nextWindow = (cpu.CWP + 1) % cpu.NWindows;   // modulo (idiv)
        physReg = nextWindow * 16 + 8 + (reg - 24);
    }
    return cpu.RegFile[physReg];
}
```

On a typical ALU instruction we incur **9 unpredictable branches + 3 idivs** purely for register addressing. The branches' targets depend on the encoded register numbers in the user program, so the branch predictor cannot help.

The same pattern exists in `ReadReg64` / `WriteReg64` for v9 (with reversed CWP mapping).

---

## 3. Design

### 3.1 Idea

Maintain a **per-CPU `PhysIndex[32]` table** that maps each of the 32 logical SPARC register numbers to its current physical slot in `RegFile`. The table is rebuilt whenever the active window changes — which is rare (`SAVE`, `RESTORE`, trap entry/exit, `RETT`, `WRPSR`-touching-CWP). Each rebuild is bounded to 32 writes — vastly cheaper than the ~32 branches per ALU instruction we avoid after.

After rebuild, the hot path becomes:

```csharp
public static unsafe uint ReadReg(ref CpuState cpu, int reg)
    => cpu.RegFile[cpu.PhysIndex[reg]];           // 2 indexed loads, ZERO branches
```

### 3.2 PhysIndex table contents

For v7/v8 (`WindowBase = CWP*16 + 8`):

| Logical reg | PhysIndex value | Recomputed when |
|-------------|----------------|-----------------|
| r0 (g0)     | `0`            | never — RegFile[0] is permanently 0 |
| r1..r7 (globals) | `1..7`     | never |
| r8..r23 (outs+locals) | `WindowBase + (reg-8)` | CWP change |
| r24..r31 (ins) | `((CWP+1) % NWindows)*16 + 8 + (reg-24)` | CWP change |

For v9 (reversed CWP direction, `WindowBase = (NWindows-1-CWP)*16 + 8`): same logic but ins uses `(NWindows-1 - ((CWP+1) % NWindows))*16 + 8 + (reg-24)`.

### 3.3 g0 semantics

Two correctness-critical invariants:

1. **`RegFile[0]` must stay `0` forever** — it is the backing slot for r0.
2. **Writes to r0 must be discarded.**

We keep the single predictable `if (reg == 0) return;` branch inside `WriteReg`. Writes to r0 are rare in compiled SPARC code, so the branch predictor handles it with no measurable cost. This is the simplest correct design.

We deliberately reject the QEMU "sink-slot + re-zero" trick at this stage — it trades a predictable branch for an unconditional second write per `WriteReg`. We can revisit it later if profiling shows the branch is actually a cost.

### 3.4 Rebuild trigger points

Every existing CWP mutation already funnels through one of two helpers:

- `RegisterAccess.UpdateWindowBase(ref cpu)` — v7/v8
- `RegisterAccess.UpdateWindowBase64(ref cpu)` — v9

We extend these two helpers to **also rebuild PhysIndex**. Every call site that changes CWP (`SAVE`, `RESTORE`, trap entry, `RETT`, `WRPSR`) already calls one of those — so no audit of call sites is required.

Additionally:

- `RegisterAccess.InitPhysIndex(ref cpu)` is called from `SPARCCpu` constructor and `Reset()` to populate the table at startup with the initial CWP.

### 3.5 Hot-path rewrite

```csharp
[MethodImpl(MethodImplOptions.AggressiveInlining)]
public static unsafe uint ReadReg(ref CpuState cpu, int reg)
    => cpu.RegFile[cpu.PhysIndex[reg]];

[MethodImpl(MethodImplOptions.AggressiveInlining)]
public static unsafe void WriteReg(ref CpuState cpu, int reg, uint value)
{
    if (reg == 0) return;                          // g0 discard — predictable
    cpu.RegFile[cpu.PhysIndex[reg]] = value;
}
```

Same shape for `ReadReg64` / `WriteReg64` on v9.

### 3.6 Storage layout

Add a single field to `CpuState.cs`, placed adjacent to `WindowBase` for cache locality (both touched on every register access):

```csharp
// Logical→physical register index, branchless ReadReg / WriteReg path.
// Rebuilt only when CWP changes (rare). See RegisterAccess.cs.
public unsafe fixed int PhysIndex[32];
```

`32 × sizeof(int) = 128 bytes` — fits in two cache lines, often co-resident with `CWP` / `WindowBase` / `NWindows`.

---

## 4. Critical pre-flight observation

**The current perf gate `TightLoopNOP` will not show this win.**

The NOP encoding `0x01000000` is `SETHI 0, %g0` with `rd=0, imm22=0`. The `OpSETHI` handler short-circuits on `rd=0` (see `src\Instructions\Branch.cs` line 40) and performs **zero register accesses**. So whatever we do to `ReadReg` / `WriteReg`, the existing benchmark is unchanged.

Before measuring #4 we must add a representative ALU benchmark.

### 4.1 New benchmark — `TightLoopALU`

Add a second test method to `tests\SPARCPerfTests.cs`:

- 4-instruction ring at `0x1000..0x100C` of pure ALU:
  - `add %g1, %g2, %g3`
  - `sub %g4, %g5, %g6`
  - `and %g3, %g6, %g7`
  - `xor %g7, %g1, %g2`
- 1,000,000 instructions, PC wraps inside the ring.
- Initial register state: `g1=1, g2=2, ... g7=7` (any non-zero values; values do not matter).
- Same harness wrapper as `TightLoopNOP`; appends to the same JSONL history file; same 1M instr/sec absolute floor.

Per ALU instruction: **3 register accesses** (2 reads, 1 write). 4M accesses per benchmark run — enough signal to measure the change reliably.

---

## 5. Implementation phases

Each phase is a single git commit. Phase 0 must land **before** phase 1 so the baseline number is preserved in `perf-history.jsonl`.

### Phase 0 — Add `TightLoopALU` benchmark + baseline

**Files:**

- `src\CPU\RetroCore.CPU.SPARC\tests\SPARCPerfTests.cs` — add `Perf_TightAluLoop_MeetsFloorAndRecordsHistory`.

**Validation:** `dotnet test` green; new line appended to `perf\perf-history.jsonl` for benchmark `TightLoopALU`.

**Risk:** none.

### Phase 1 — Add `PhysIndex` field + rebuild helpers (dead)

**Files:**

- `src\CPU\RetroCore.CPU.SPARC\src\CpuState.cs` — add `fixed int PhysIndex[32];` adjacent to `WindowBase`.
- `src\CPU\RetroCore.CPU.SPARC\src\RegisterAccess.cs` — add `RebuildPhysIndex`, call it from the tail of both `UpdateWindowBase` and `UpdateWindowBase64`. Add `InitPhysIndex` for ctor/Reset use. **Do not change `ReadReg` / `WriteReg` yet.**
- `src\CPU\RetroCore.CPU.SPARC\src\SPARCCpu.cs` — call `InitPhysIndex` at the end of the constructor and any `Reset`-equivalent path.

**Validation:** full SPARC test suite (~940 tests) green. PhysIndex is computed but dead — proves the maintenance path is correct without altering behaviour. Re-run `TightLoopALU` — number should be identical.

**Risk:** low. PhysIndex is unused so any miscomputation is silent.

### Phase 2 — Switch `ReadReg` / `WriteReg` to PhysIndex (live)

**Files:**

- `src\CPU\RetroCore.CPU.SPARC\src\RegisterAccess.cs` — rewrite `ReadReg`, `WriteReg`, `ReadReg64`, `WriteReg64` per §3.5 above.

**Validation:**

- Full SPARC test suite green. The critical tests are `RegisterWindowExhaustiveTests` (windows), `ArithmeticExhaustiveTests` (ALU), `BranchFullTests`, `MemoryAccessTests` (loads/stores).
- Re-run `TightLoopALU` — expect **+10–15 %** vs phase-0 baseline.
- `TightLoopNOP` unchanged (it never touches the reg file).

**Risk:** medium. The whole point. Tests must be green at commit time — no exceptions.

### Phase 3 — Status sync

**Files:**

- `src\CPU\RetroCore.CPU.SPARC\TODO.md` — add follow-up section noting the perf win and pointing at this doc + `perf-history.jsonl`.
- No `PORT-STATUS` sync required — this package lives under `CPU.SPARC`, not `Machines.*`.

**Risk:** none.

---

## 6. Out of scope

- **g0 sink-slot trick** — defer. Keep predictable `reg==0` branch for now.
- **FP register access** (`FRegFile`) — already branchless; no window logic.
- **v9 alternate global register banks** (`PSTATE.AG` switches g1-g7 to ag1-ag7) — separate small table; defer to a follow-up if v9 perf becomes a target.
- **Items #1, #2, #3, #5** from §1 — independent follow-up work.

---

## 7. Rollback

Each phase is a single commit. If phase 2 regresses behaviour the rebase is one `git revert`. If we want to disable PhysIndex without reverting we can restore the old `ReadReg` / `WriteReg` bodies in a single file edit — PhysIndex maintenance from phase 1 is harmless even when unused.

---

## 8. Success criteria

1. All SPARC unit tests green at every phase boundary.
2. `TightLoopALU` JSONL median improves by ≥ 10 % after phase 2 on the same processor model that recorded phase-0 baseline.
3. `TightLoopNOP` JSONL median unchanged (within machine-local noise band).
4. No new tests modified — code-side changes only (per `feedback_never_change_unit_tests`).
5. Commit messages contain **no** Claude / AI attribution (per `CLAUDE.md`).

---

## 9. Open questions for the owner

1. **Single commit per phase, or one combined commit?** Plan recommends one per phase so phase 0 baseline is preserved in git history for bisect.
2. **Do we want a `TightLoopMemory` benchmark too** (load/store hot path)? Out of scope for this plan but a natural next addition.

Waiting for explicit go-ahead before starting phase 0.

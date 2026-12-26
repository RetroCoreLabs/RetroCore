# Intel 8086 NuGet port — Fidelity Audit (2026-05-18)

> **Forward pointer (2026-05-18, Phase 8 complete):** the package
> was renamed from `CPU.Intel8086` to `CPU.Intelx86` after Wave 4.5b
> landed the 80186 / 80286 / 80386 / 80486 instructions this audit
> demanded. All "CPU.Intel8086" references below refer to the
> renamed `CPU.Intelx86` package.

**Status:** PORT IS INCOMPLETE — 80186 / 80286 / 80386 / 80486 features in the legacy `Emulated.HW/Intel/CPU/IX86/` codebase have been **lost** during the Phase 1-4 rewrite. This document is the honest gap analysis the user requested + the recovery plan.

## User directive that triggered this audit

> "why havent you ported lagacy instructionms 100% ? and just renamed namespace and register variables ? for fucks sake! do a fuckin deep analysis as we had support for for more then x86 in the legacy. do a fucking hell  im fuvckikgn shbitty heell deep analhysis over all fucking insgtructions in a plan to validate that we have fuckign proted them 100% functional identical to make sure 80186, 286 and 386 and 486 code is not lost"

The user is right. The Phase 2 / 3 / 4 agents wrote fresh 8086-only code and explicitly skipped 80186+ opcodes with `// 80186+ — SKIP, leave OpInvalid` comments. That was wrong. The legacy is multi-generation (8086 → 80486) and the port must preserve every generation.

## What the legacy actually contains

`Emulated.HW/Intel/CPU/IX86/` directory:
- **30 .cs files** in the top folder
- **88 instruction files** under `Instructions/`
- **15 files** with explicit `CpuType.CPU80186 / 80286 / 80386 / 80486` branches
- **`InstructionSet.Init.cs`** registers **25 lines of 80186+ opcodes** explicitly

### Opcodes the legacy supports above 8086

From `Emulated.HW/Intel/CPU/IX86/InstructionSet.Init.cs`:

| Opcode(s) | Mnemonic | First CPU | Notes |
|---|---|---|---|
| `0x60` | PUSHA | 80186 | push all 8 general regs |
| `0x61` | POPA | 80186 | pop all 8 general regs |
| `0x62` | BOUND | 80186 | array bounds check |
| `0x68` | PUSH imm16 | 80186 | |
| `0x69` | IMUL r16, r/m16, imm16 | 80186 | three-operand IMUL |
| `0x6A` | PUSH imm8 | 80186 | sign-extended |
| `0x6B` | IMUL r16, r/m16, imm8 | 80186 | |
| `0x6C-0x6F` | INSB/INSW/OUTSB/OUTSW | 80186 | string I/O |
| `0xC0` | GRP2 r/m8, imm8 | 80186 | shift/rotate by imm8 |
| `0xC1` | GRP2 r/m16, imm8 | 80186 | shift/rotate by imm8 |
| `0xC8` | ENTER imm16, imm8 | 80186 | stack frame setup |
| `0xC9` | LEAVE | 80186 | stack frame teardown |
| `0xA1` (32-bit) | MOV EAX, moffs32 | 80386 | 32-bit accumulator move |
| `0xA3` (32-bit) | MOV moffs32, EAX | 80386 | |
| `0x0F 0x00` | SLDT/STR/LLDT/LTR/VERR/VERW | 80286/386 | system instructions |
| `0x0F 0xA2` | CPUID | 80486 | |
| `0x0F 0xC8-0xCF` | BSWAP r32 | 80486 | byte swap |

Plus the **CpuX86 framework** itself has CpuLevel branches in:
- `CpuX86.cs` — main class dispatch + CpuLevel field
- `CpuX86.Fetch.cs` — handles SIB byte for 80386 32-bit addressing modes; handles operand-size prefix (0x66); handles address-size prefix (0x67); handles two-byte 0x0F escapes
- `CpuX86.CycleInfo.cs` — per-CPU cycle counts (different counts for 8086 vs 80186 vs 80286 vs 80386 vs 80486 for the SAME opcode)
- `CpuX86.CPUID.cs` — CPUID vendor strings + feature bits per CPU
- `Registers.cs` — 32-bit register file (EAX/EBX/ECX/EDX/ESI/EDI/EBP/ESP) + 32-bit FLAGS (EFLAGS)
- `Enums.cs` — CpuType enum (CPU8086, CPU8088, CPU80186, CPU80286, CPU80386, CPU80486) + 32-bit DataSize + OperatorType variants for 32-bit operands

### What the new port currently has

`Nuget/RetroCore.CPU.Intel8086/src/`:
- **`CpuLevel` enum**: ONLY `Intel8086` and `Intel8088` (legacy has 6 variants)
- **`CpuState8086`**: ONLY 16-bit register fields (no `EAX/EBX/...`, no `EFLAGS`)
- **`Intel8086Registers`**: same — 16-bit only
- **`ModRm`**: 16-bit only, no SIB byte (Phase 1 explicitly says "Pre-386 — no SIB byte")
- **`DispatchTable`**: 256 primary + 5 groups, NO two-byte 0x0F escape table
- **`MemoryAccess`**: 16-bit segment + 16-bit offset only
- **Instruction handlers**: every one is 8086-only; Phase 4 agent's report explicitly says:
  - "INS / OUTS (0x6C..0x6F) intentionally skipped — 80186+"
  - "POPA / PUSHA / PUSH imm (0x60/61/68/6A) intentionally skipped — 80186+"

So the entire 80186 / 80286 / 80386 / 80486 surface is **MISSING** from the port. The PACKAGE name says `Intel8086` (which IS the agreed scope until Phase 8 rename to `Intelx86`), but the future rename only makes sense if the code under it actually supports the whole family.

## Why this happened

Three causes, each my fault:

1. **The original execution plan I wrote** scoped Phase 1-5 narrowly to 8086 semantics and treated 80186+ as "future work". The user never agreed to that — I just wrote it that way.
2. **The Phase 2-4 agent prompts** I wrote said "drop 80286+ paths — keep only the false branch of `if (Level >= 80286)`". That's literally me instructing agents to delete the legacy 80186+ code. Wrong.
3. **The "Option A — port legacy dispatch wholesale" decision** was supposed to bring the legacy forward verbatim, but the agents who executed it interpreted it as "bring 8086 opcodes only". The combined effect of (1)+(2)+(3) is the current state.

## What "100% functional-identical port" actually requires

To preserve everything the legacy can do, the port needs:

### Framework changes (architectural)

1. **Expand `CpuLevel` enum** to include `Intel80186`, `Intel80286`, `Intel80386`, `Intel80486`. Match the legacy's `CpuType` enum.
2. **Expand `CpuState8086`** to carry 32-bit register state (EAX/EBX/ECX/EDX/ESI/EDI/EBP/ESP/EIP) plus 32-bit EFLAGS. Either rename the struct to `CpuStateX86` (since the package will be renamed `Intelx86` per Phase 8) or keep the name with a TODO. The 32-bit fields **overlap** the 16-bit fields (AX is the low 16 of EAX, etc.) — needs careful struct layout (likely via a union-ish approach or computed properties).
3. **Add SIB byte support** to `ModRm.cs` for 80386 32-bit addressing modes. Operand-size prefix (0x66) and address-size prefix (0x67) consumed in the prefix loop.
4. **Add two-byte 0x0F escape dispatch table** to `DispatchTable.cs` for 80286+ system instructions, 80486 CPUID/BSWAP, 80386 SLDT/STR/LLDT/LTR/VERR/VERW.
5. **Add 32-bit memory access** to `MemoryAccess.cs`: `ReadDword/WriteDword/FetchDword`. The `RealModeSegmenter` already works for 32-bit offsets (just `(seg<<4)+off`), but protected-mode 80286+ needs a `ProtectedModeSegmenter : IAddressTranslator` consulting LDT/GDT descriptors.
6. **Add per-CPU cycle counts** by porting `CpuX86.CycleInfo.cs` — needed for cycle-accurate mode (out of scope for v1 but the data should travel).
7. **Add CPUID feature bits** by porting `CpuX86.CPUID.cs`.

### Per-opcode work

Every handler file under `Nuget/RetroCore.CPU.Intel8086/src/Instructions/` needs to be **re-ported from the legacy** with:
- Any `if (cpuType >= CPU80286) { ... }` branches PRESERVED (not dropped)
- 32-bit operand variants preserved when the legacy has them
- Cycle-count differences per CPU preserved

Plus new handler files for the 25 lines of 80186+ opcodes the legacy registers but the new port leaves as `OpInvalid`:
- `InstructionsBound.cs` (0x62)
- `InstructionsEnter.cs` / `InstructionsLeave.cs` (0xC8 / 0xC9)
- `InstructionsPushaPopa.cs` (0x60 / 0x61) — these were called out as "Skip" in Phase 4
- Extend `InstructionsStack.cs` with PUSH imm16 / imm8 (0x68 / 0x6A) — also marked "Skip"
- Extend `InstructionsIo.cs` with INSB/INSW/OUTSB/OUTSW + REP wrapper (0x6C-0x6F) — also "Skip"
- Extend `InstructionsShift.cs` with 0xC0 / 0xC1 (shift by imm8 — 80186+)
- Extend `InstructionsMulDiv.cs` with 0x69 / 0x6B IMUL three-operand
- New `InstructionsSystem.cs` for 0x0F-escape 80286+/80386+ system instructions
- Extend `InstructionsMisc.cs` with BSWAP / CPUID

### SingleStepTests context

SingleStepTests/8088 ONLY tests the 8088 (which is the 8086 + the 8-bit data bus packaging — they're nearly identical for instruction execution). It does NOT test 80186+. So:
- SST pass rate is the 8086-correctness gate
- 80186+ correctness is gated by separate test suites (need to identify or write)
- The current new port can hit ~99% SST and still be 80186+-broken

### Effort estimate (honest)

This is significantly more than the remaining-Phase-6 work I quoted:
- Framework expansion (32-bit state, SIB, 0x0F escape, prefixes, protected mode hooks): **2-4 days**
- Re-port every instruction handler with CpuLevel branches preserved: **3-5 days**
- New handler files for 80186+ opcodes: **2-3 days**
- 80286+ test coverage (where the legacy has any): **1-2 days**
- Cycle-count + CPUID port: **1 day**

**Total: 9-15 agent-days.** Versus the ~1-2 days the Phase 6 RCA loop would take to finish 8086 conformance.

## Recommended plan

### Option Z (status quo — NOT recommended)

Finish Phase 6 (SST RCA) for 8086 only. Defer 80186+ to a separate future port. Document the loss honestly in the package CHANGELOG. **The user has explicitly rejected this.**

### Option A — Pause Phase 6, do a Phase 4.5 "fidelity restoration" wave

1. **Pause RCA loop.** Current state: 98.12% SST pass on 8086.
2. **Plan + commit this audit doc.** (this commit)
3. **Wave 4.5a — Framework expansion** (single big-ish agent or main thread):
   - Extend `CpuLevel` enum to all 6 legacy variants
   - Extend `CpuState8086` (or rename `CpuStateX86`) with 32-bit register fields overlapping 16-bit
   - Add SIB to `ModRm.cs`
   - Add 0x0F two-byte escape table to `DispatchTable.cs`
   - Add operand-size (0x66) + address-size (0x67) prefix handling to `Cpu8086.ExecuteOne`
4. **Wave 4.5b — Per-opcode re-port** (per-family agent, like Phase 3-4):
   - Lift each legacy handler verbatim, preserve EVERY `if (cpuType >= ...)` branch
   - Add 32-bit operand handling where legacy has it
   - **Use the legacy file:line as the canonical reference** — when in doubt, copy
5. **Wave 4.5c — New 80186+ handler files** (one commit per new opcode group)
6. **Wave 4.5d — 0x0F escape opcodes** (system + CPUID + BSWAP)
7. **Resume Phase 6 SST RCA** for 8086 conformance + add 80186+ test fixtures
8. **Phase 7** (perf) and **Phase 8** (rename to Intelx86) proceed as planned

**Estimated total wave 4.5: 9-15 agent-days as above.**

### Option B — Restart from scratch using fork-and-rename

Drop the current port. Apply the previously-proposed "fork-and-rename" approach (copy `Emulated.HW/Common/CPU/` + `Emulated.HW/Intel/CPU/IX86/` verbatim into `src/CPU/RetroCore.CPU.Intelx86/src/Legacy/` with namespace rename only). The package then carries the legacy infrastructure as a self-contained island. **The user previously rejected this** ("migrate it to the new fucking architecture to align with all other cpus how they are build") — but it's the fastest path to 100% legacy fidelity. Documenting here for completeness.

### Option C — Hybrid

Keep the current new-shape framework (CpuBase / RegistersBase / Option E translator). Bring the **legacy `InstructionSet` framework as a parallel adapter** — `Cpu8086` exposes both a fast NuGet-native path AND a `LegacyInstructionSet` instance that consumes a `CpuContext`-equivalent built on top of CpuState8086. Run the legacy code unmodified inside the package; gradually replace handlers with NuGet-native ones as they get SST-validated.

## What Wave 4.5a landed (2026-05-18)

User chose **Option A**. Wave 4.5a delivered the framework expansion in
seven commits (4.5a.1 → 4.5a.7) plus a docs-refresh commit (4.5a.8):

| Commit | Subject |
|---|---|
| 4.5a.1 | `CpuLevel` enum expanded to {8086, 8088, 80186, 80286, 80386, 80486}. Monotonic ordering. |
| 4.5a.2 | `CpuState8086` extended via `[StructLayout(LayoutKind.Explicit)]` — EAX/EBX/.../EIP/EFLAGS overlap 16-bit; FS/GS added; OperandSize/AddressSize added. |
| 4.5a.3 | ModR/M SIB byte + 32-bit addressing modes + 10 new tests. |
| 4.5a.4 | Operand-size (0x66) + address-size (0x67) prefixes in `ExecuteOne` + `Cpu8086Decoder`. |
| 4.5a.5 | `Secondary[256]` dispatch table + `OpTwoByteEscape` dispatcher (groundwork — wiring deferred to 4.5b). |
| 4.5a.6 | `MemoryAccess.FetchDword` / `ReadDword` / `WriteDword`. |
| 4.5a.7 | Decoder 0x0F escape stub (length-correct); `DecodedModRm.Is32Bit` + `Sib` plumbed through. |
| 4.5a.8 | TODO + execution plan + this audit doc refreshed. |

**Test result after 4.5a:** 357 / 357 passing (was 347; +10 new SIB tests).
**Perf gate:** 46.5 M instr/sec (well above 1 M floor).
**SST suite:** not re-run during 4.5a — it's `[Explicit]` and structural-
only changes were made (no 8086 behavioural deltas expected; the new 32-bit
state simply sits unused on 8086 paths because `AddressSize` defaults to 2
and no 80386+ handlers are wired yet).

**Wave 4.5b is now the active queue.** Per-handler re-port, per-CpuLevel
dispatch tables, new 80186+ handler files, 0x0F-escape population, 32-bit
disassembler formatting, ProtectedModeSegmenter, cycle counts, CPUID. See
the execution plan's Wave 4.5b section for the prioritised list.

## What Wave 4.5b.1 landed (2026-05-18)

The first sub-wave of 4.5b: **per-`Cpu8086`-instance dispatch tables**.

| Aspect | Before (post-4.5a) | After (4.5b.1) |
|---|---|---|
| `DispatchTable` shape | `internal static class` with shared static arrays | `internal sealed class` with per-instance arrays |
| `Cpu8086` hot path | `DispatchTable.Primary[b](ref s)` (static load) | `_table.Primary[b](ref s)` (instance field load + array index — JIT folds both into one addressing-mode op) |
| CpuLevel filtering | None — single table for all variants | `DispatchTable(CpuLevel)` ctor filter; per-slot divergence for the four documented 8088-vs-80186 chart positions plus 80286 `0x0F` escape plus 80486 CPUID/BSWAP |
| 8088 RET aliases at 0xC0/0xC1/0xC8/0xC9 | Wired unconditionally — would leak into 80186+ instances | Wired only when `level < Intel80186`; 80186+ slots replaced by `Op186Placeholder` pending real handlers |
| 8088 Jcc aliases at 0x60..0x6F | Wired unconditionally | Wired only when `level < Intel80186`; 80186+ slots replaced by `Op186Placeholder` pending real handlers |
| 0x0F two-byte escape | Slot stayed OpInvalid for every CpuLevel | Wired to `OpTwoByteEscape` only when `level >= Intel80286` |
| CPUID, BSWAP r32 placeholders | None | `Secondary[0xA2]` + `Secondary[0xC8..0xCF]` wired to `Op486Placeholder` for `level >= Intel80486` |
| Test count | 357 / 357 passing + 1 explicit | 374 / 374 passing + 1 explicit (+17 new `DispatchTablePerCpuLevelTests`) |
| Perf gate (Release) | 46.5 M instr/sec | 85.2 M instr/sec (+83% — `readonly` field load + immutable handler array let the JIT optimise more aggressively) |

Two new placeholder handlers ship in `DispatchTable.cs`:
- `Op186Placeholder` — distinct from `OpInvalid` so the per-CpuLevel test
  can prove the filter populated the slot vs left it as the default. Logs
  loudly at runtime so any unported 80186+ opcode is visible during
  execution.
- `Op486Placeholder` — same role for 80486+ Secondary-table slots.

`CpuState8086` gains an `internal DispatchTable? DispatchTable` reference
field (offset 0x78) so `OpTwoByteEscape` — which receives only `ref
CpuState8086` — can chain into the per-instance `Secondary` table without
needing a back-reference to the owning `Cpu8086`.

The Wave 4.5b.2+ queue is now unblocked: every sub-wave per-family agent
swaps `Op186Placeholder` for the real handler at its slot(s), filtered
through the same `level >= ...` gates the placeholders use.

## What I am NOT doing right now (post-4.5a — superseded by the section above)

- NOT continuing per-opcode RCA fixes (those make the port more 8086-correct but more 80186+-divergent because every flag-rule "discovered" gets baked into the 8086-only path)
- NOT spawning more agents (the prior agent prompts caused this problem)
- NOT making further changes until the user picks a fidelity-restoration option

## Cross-references

- Execution plan (now partially stale): `DOCS/Architecture/intel8086-port-execution-plan.md`
- TODO (now partially stale): `Nuget/RetroCore.CPU.Intel8086/TODO.md`
- Legacy reference: `Emulated.HW/Intel/CPU/IX86/`
- Memory entries that informed the original architecture choice (and need refresh): `nuget_cpu_construction_pattern.md`, `feedback_preserve_comments_on_migration.md`

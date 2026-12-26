# improve-6809.md — MC6809 hot-path optimisation plan

> After approval, this file should be moved to `E:\Dev\Repos\Ronny\RetroCore\DOCS\improve-6809.md` (plan-mode restriction keeps it here for now).

## 0. Context

MC6809 is currently the slowest of the seven ported CPUs on the common `TightLoopNOP` benchmark, on a 12th-gen Intel i7-12700, same harness, same process:

| CPU | TightLoopNOP instr/sec | vs. Z80 |
|---|---:|---:|
| MC68K | 50.1 M | +96 % |
| SPARC | 44.2 M | +73 % |
| PowerPC (median) | 53.6 M | +109 % |
| **Z80** | **25.6 M** | **baseline** |
| MOS6502 | 21.8 M | −15 % |
| Intel8080 | 18.4 M | −28 % |
| **MC6809** | **14.2 M** | **−44 %** |

The ~11 M gap to Z80 is not from 6809 semantic complexity — it's from avoidable per-instruction overhead in `CpuMC6809.ExecuteOne` and the helpers it calls. A targeted Explore-agent analysis confirmed that per NOP, MC6809 does **3 method calls** for interrupt sampling, **5 auto-property writes** for debug scaffolding, **1 virtual Clear()** call, and **1 unconditional `AddressAbsolute = 0`** for Inherent instructions — all absent from Z80 / 8080.

**Target**: ≥ 22 M instr/sec (within ~15 % of Z80) on `TightLoopNOP`; matching Z80 on `MixedInstructionLoop`. No semantic changes, no breakage of the 87 existing MC6809 tests, and the Dragon 32 machine (legacy) continues to boot its ROM.

## 1. Files touched (authoritative list)

| File | Role | Change |
|---|---|---|
| `src\CPU\RetroCore.CPU.MC6809\src\CpuState6809.cs` | hot-path struct | +11 public fields (`FetchedValue`, `AddressAbsolute`, `AddressRelative`, `LastExecutedEA`, `extraCycles`, `post`, `FetchedFlag`, `StoredFlag`, `StoredValue`, `PendingIrqMask`) |
| `src\CPU\RetroCore.CPU.MC6809\src\MC6809Registers.cs` | reflection surface | 9 auto-properties → forwarders; override `OnIrqFlagsChanged` |
| `src\CPU\RetroCore.CPU.MC6809\src\CpuMC6809.cs` | execute loop | rewrite interrupt gate, drop `AddressAbsolute=0` else, gate `LastExecutedEA` |
| `src\CPU\RetroCore.CPU.MC6809\src\CpuMC6809.Fetch.cs` | fetch path | inline-reset (no virtual `Clear()`), early-return for Inherent |
| `src\Core\RetroCore.CPU.Base\src\RegistersBase.cs` | shared base | add `protected virtual OnIrqFlagsChanged(IrqType)` hook (empty default) |

**Not touched**: `MC6809Instructionset.Helpers.cs`, `.Branch.cs`, `.Index.cs`, `.Misc.cs`, `.Accumulator8.cs`, `.Accumulator16.cs`, `.InterRegister.cs`, `.Init.cs`, disassembler, test files, any other CPU package. Handler files keep `_regs.AddressAbsolute` etc. — the forwarder is zero-cost on Release JIT.

## 2. Reference patterns (already in the tree — re-use, don't reinvent)

- `src\CPU\RetroCore.CPU.Intel8080\src\CpuState8080.cs:100` — `public int InterruptPending;` plain-field model for `PendingIrqMask`.
- `src\CPU\RetroCore.CPU.Intel8080\src\Cpu8080.cs:176` — `if (_regs.InterruptPending != 0) CheckForInterrupt();` single-field gate.
- `src\CPU\RetroCore.CPU.Z80\src\CpuZ80.cs:111–118` — short-circuit interrupt test on struct fields.
- `src\CPU\RetroCore.CPU.Z80\src\CpuZ80.Fetch.cs:47–49` — inline reset, no virtual `Clear()`.
- `src\CPU\RetroCore.CPU.Z80\src\Z80Registers.cs:59–99` — forwarder-property pattern for `[Register]` reflection surface over struct fields.

## 3. Phased execution

### Phase 0 — Baseline capture

**Steps**

1. `dotnet build src\CPU\RetroCore.CPU.MC6809 -c Release` — must be 0 errors before starting.
2. `dotnet test src\CPU\RetroCore.CPU.MC6809 -c Release --filter "Category!=Performance"` — note the pass count (expect 85).
3. `dotnet test src\CPU\RetroCore.CPU.MC6809 -c Release --filter Category=Performance` — note `TightLoopNOP` and `MixedInstructionLoop` instr/sec from console output AND from `src\CPU\RetroCore.CPU.MC6809\perf\perf-history.jsonl`.
4. Record the last JSONL line count for later diffing.
5. Run the legacy Dragon 32 smoke (see Phase 4 step 3) once — record "boots to BASIC READY prompt" as the baseline.

**Gate**: if any non-perf test fails before any change, stop — something is already broken.

### Phase 1 — Tier-1 changes (expected 14.2 → 18–19 M)

#### Step 1.1 — Add scratch fields to `CpuState6809`

Append to `CpuState6809.cs`, preserving every existing comment and keeping the new block clearly separated:

```csharp
// ── Debug / scratch populated during fetch/execute ──────────────────
public ushort FetchedValue;
public uint   AddressAbsolute;
public ushort AddressRelative;
public ushort LastExecutedEA;
public byte   extraCycles;
public byte   post;
public bool   FetchedFlag;
public bool   StoredFlag;
public ushort StoredValue;
// ── IRQ latch mirror ────────────────────────────────────────────────
public byte   PendingIrqMask;
```

#### Step 1.2 — Convert auto-properties on `MC6809Registers` to forwarders

For each of `FetchedValue`, `AddressAbsolute`, `AddressRelative`, `LastExecutedEA`, `extraCycles`, `post`, `FetchedFlag`, `StoredFlag`, `StoredValue` — keep the `[Register]` attribute verbatim, keep the `<summary>` XML doc verbatim, replace `{ get; set; } = <init>;` with:

```csharp
[MethodImpl(MethodImplOptions.AggressiveInlining)]
get => State.X;
[MethodImpl(MethodImplOptions.AggressiveInlining)]
set => State.X = value;
```

Delete the `= <init>` field initialisers. `ResetRegs()` still calls `State = default;` then sets `AddressAbsolute = 0xFFFF;` explicitly through the forwarder — keep that exact sequence.

#### Step 1.3 — Add `OnIrqFlagsChanged` hook on `RegistersBase`

Add one `protected virtual` method with an empty body; call it from the three IRQ setters (`SetIrqFlag`, `ClearIrqFlag`, `ClearAllIrqFlags`). Default is empty → zero behavioural impact on Z80 / 8080 / 6502 / 68K / SPARC / PowerPC.

Override in `MC6809Registers`:

```csharp
protected override void OnIrqFlagsChanged(IrqType current)
{
    State.PendingIrqMask = (byte)current;
    State.NmiPending  = (current & IrqType.NMI)  != 0;
    State.IrqPending  = (current & IrqType.IRQ)  != 0;
    State.FirqPending = (current & IrqType.FIRQ) != 0;
}
```

#### Step 1.4 — Rewrite `CpuMC6809.ExecuteOne` interrupt gate + EA-write

Replace the three `_regs.State.NmiPending = _regs.ReadIrqFlag(...)` lines with a single `PendingIrqMask` check; drop the `AddressAbsolute = 0` else branch:

```csharp
// SYNC wait — wake on any latched interrupt.
if (_regs.State.WaitingForSync)
{
    if (_regs.State.PendingIrqMask != 0) _regs.State.WaitingForSync = false;
    else { AccountInstruction(1); return 1; }
}

// Single-byte interrupt gate — the hook keeps the mirror in sync.
if (_regs.State.PendingIrqMask != 0 && CheckForInterrupt())
{
    int intCycles = _regs.State.Cycles;
    AccountInstruction(intCycles);
    return intCycles;
}

// CWAI wait unchanged.
// ...

// Cache mode; only write EA when the instruction needs one.
MC6809AddressingMode mode = inst.AddressingMode;
bool needsEA = mode != MC6809AddressingMode.Inherent
            && mode != MC6809AddressingMode.Immediate
            && mode != MC6809AddressingMode.ImmediateW;
if (needsEA) _regs.State.AddressAbsolute = _inst.GetEffectiveAddress();
```

#### Step 1.5 — Build + validate Phase 1

**Validation steps** (run in order, halt on first failure):

1. `dotnet build src\CPU\RetroCore.CPU.MC6809 -c Release` → 0 errors, 0 new warnings.
2. `dotnet test src\CPU\RetroCore.CPU.MC6809 -c Release --filter "Category!=Performance"` → 85 pass, 0 fail.
3. `dotnet test src\CPU\RetroCore.CPU.MC6809 -c Release --filter Category=Performance` → `TightLoopNOP ≥ 18 M instr/sec`; JSONL has 2 new lines.
4. `dotnet build src\Core\RetroCore.CPU.Base -c Release && dotnet test src\Core\RetroCore.CPU.Base -c Release` → no regression from the new `OnIrqFlagsChanged` hook.
5. Spot-check sibling CPUs: `dotnet test src\CPU\RetroCore.CPU.Z80 -c Release` and `dotnet test src\CPU\RetroCore.CPU.Intel8080 -c Release` each → unchanged pass counts.

**Stop criteria**: if any of 1–5 fails, roll back Phase 1 and re-measure what went wrong. Do NOT proceed to Phase 2.

### Phase 2 — Tier-2 changes (expected → 22–26 M)

Only execute if Phase 1 lands but `TightLoopNOP < 22 M`.

#### Step 2.1 — Inline reset in `FetchInstruction`

Replace `di.Clear();` at `CpuMC6809.Fetch.cs:44` with the explicit 8-field reset listed in the original plan (only fields that affect downstream dispatch; the rest are unconditionally overwritten).

#### Step 2.2 — Early-return Inherent in `FetchInstruction`

Wrap the `FetchOperandBytes(di, opAddr + 1u);` call in `if (di.Instruction!.AddressingMode != MC6809AddressingMode.Inherent)`.

#### Step 2.3 — Gate `LastExecutedEA` stamping

Replace the stamp at `CpuMC6809.cs:251–256` with:

```csharp
if (needsEA && (TraceActive || Debugger != null))
{
    _regs.State.LastExecutedEA = (ushort)_regs.State.AddressAbsolute;
}
```

#### Step 2.4 — Build + validate Phase 2

Same five validation steps as Phase 1.5, with `TightLoopNOP ≥ 22 M` as the new target. If all five pass, proceed to Phase 3. If `TightLoopNOP` lands between 18 M and 22 M, that's still an acceptable outcome — call it done and proceed.

### Phase 3 — Full verification

#### Step 3.1 — Full MC6809 suite

`dotnet test src\CPU\RetroCore.CPU.MC6809 -c Release --nologo` → 87 pass, 0 fail. Every category.

#### Step 3.2 — Cross-CPU regression check

Run each sibling test suite in turn, note pass counts match Phase 0:

```
dotnet test src\Core\RetroCore.CPU.Base -c Release
dotnet test src\CPU\RetroCore.CPU.Intel8080 -c Release
dotnet test src\CPU\RetroCore.CPU.Z80 -c Release
dotnet test src\CPU\RetroCore.CPU.MOS6502 -c Release
dotnet test src\CPU\RetroCore.CPU.MC68K -c Release
dotnet test src\CPU\RetroCore.CPU.SPARC -c Release
dotnet test src\CPU\RetroCore.CPU.PowerPC -c Release
```

Gate: each suite's pass count ≥ Phase 0 pass count. New failures = stop and investigate.

#### Step 3.3 — Reflection sanity

Instantiate a fresh `CpuMC6809` and call `cpu.Registers.GetRegisterLayout()`. Confirm the `Debug` group still lists `FTCH / NAME / EA / REL / MODE`. A missing entry means a `[Register]` attribute was dropped during the forwarder conversion.

#### Step 3.4 — Aggregate perf report

```
dotnet run --project src\tools\PerfReport -- --cpu=MC6809 --output=perf-after.md
```

Then a before/after comparison table:

```
dotnet run --project src\tools\PerfReport -- --output=perf-final.md
```

### Phase 4 — Dragon machine verification

**Why**: the NuGet MC6809 port is intended to eventually power a NuGet `Machines.Dragon32`. The legacy `Emulated.Machines\DragonData\Dragon32\Dragon32Machine.cs` currently binds to the legacy `Emulated.HW.Motorola.CPU.MC6809` — our changes can't affect it directly, but we still want to prove the NuGet MC6809 runs Dragon ROM correctly before declaring the port production-ready.

Three tiers of Dragon verification, each a separate optional step:

#### Step 4.1 — Legacy Dragon32 smoke (zero-risk baseline)

Run the existing `Dragon32Machine` through the legacy SDL2 UI. Confirm it boots to the `DRAGON 32` / BASIC `READY` prompt. This is a safety net — if it broke, it's unrelated to our changes (we didn't touch legacy), but the user wants confirmation.

```
dotnet run --project Emulated.UI.SDL2 -- dragon32
```

Gate: ROM boots to READY prompt. If it doesn't, that's a pre-existing bug — open a separate issue, do not block this plan.

#### Step 4.2 — NuGet MC6809 + Dragon ROM integration test (new)

Add a single NUnit test under `src\CPU\RetroCore.CPU.MC6809\tests\` that:

1. Loads the Dragon 32 ROM from the repo (path already resolvable via the legacy Dragon bits — the binary is in `TOVERIFY\Dragon*` or similar; confirm during execution).
2. Constructs a `CpuMC6809` over a `TestBus` with the ROM mapped into the appropriate region.
3. Runs 10 M instructions and asserts:
    - Reset vector was loaded (PC no longer at `0x0000`).
    - `TotalInstructionsExecuted == 10_000_000`.
    - No `Cpu6809Trap*` / unhandled exception.
    - Some byte of the Dragon BASIC cold-start screen (e.g., the `"DRAGON 32"` header) appears in the VRAM region at `0x0400..0x0600`.

This is a **smoke test**, not a full conformance suite — it proves the NuGet port doesn't crash on real 6809 code across 10 M instructions (which includes indexed / branch / JSR / RTS / RTI paths that NOP-only perf tests don't exercise).

Gate: test passes. If it fails, a regression landed in Phase 1 or 2 — bisect.

#### Step 4.3 — NuGet Dragon32 machine (out-of-scope stretch)

Full `src\Machines\DragonData\RetroCore.Machines.Dragon32` port — not part of this plan. Captured here so a future slice has a clear landing pad. Dependencies: `Machines.Base`, `Chips.Motorola.SAM` / `Chips.Motorola.PIA` (neither ported yet).

### Phase 5 — Speed-compare report

**Deliverable**: a Markdown table comparing Phase-0 baseline vs. post-Phase-2 throughput for both MC6809 benchmarks + all sibling CPUs (unchanged).

```
dotnet run --project src\tools\PerfReport -- --output=E:\Dev\Repos\Ronny\RetroCore\DOCS\improve-6809-before-after.md
```

The table must include:

- MC6809 TightLoopNOP before / after / delta %
- MC6809 MixedInstructionLoop before / after / delta %
- All other CPUs' latest numbers (should be unchanged) — proves no collateral regression
- Row for Z80 so the reader can see how close MC6809 got to parity

Append to the delivered PR / commit description a one-line summary: `MC6809 perf: NOP XX.X M → YY.Y M (+ZZ %)`.

## 4. Risks and mitigations

| Risk | Likelihood | Mitigation |
|---|---|---|
| Reflection UI breaks because `[Register]` attribute was dropped during forwarder conversion | Medium | Step 3.3 — `GetRegisterLayout()` sanity check. |
| `OnIrqFlagsChanged` hook regresses Z80/8080/6502/68K/SPARC/PowerPC behaviour | Very low | Default is empty virtual; Step 3.2 runs every CPU's full test suite. |
| Moving scratch fields breaks a test that reads `_regs.AddressAbsolute` after an Inherent instruction (previously saw `0`, now sees a stale value) | Low | Grep: no test asserts `AddressAbsolute == 0` after an Inherent instruction. Step 1.5 validation will surface any such assertion. |
| Phase 1 improves less than expected (< 18 M) | Low | Proceed to Phase 2 anyway; Tier-2 items compound rather than depend on Tier-1 delivering its full share. |
| Dragon integration test (Step 4.2) fails on some indexed-addressing edge case we missed | Medium — 6809 indexed modes are intricate | Bisect by instruction category; if rare enough, tag as follow-up rather than block the perf improvement. |
| `_regs.State.AddressAbsolute` type mismatch with existing `uint` property | Low | Use `uint` on the struct field to match; all existing call sites already use `uint`. |

## 5. Single-commit deliverable

Title: `perf(MC6809): match Z80-class throughput via struct-field scratch + single-byte IRQ gate`

Commit body should list:

- Before / after instr/sec for both MC6809 benchmarks.
- The `OnIrqFlagsChanged` hook (backwards-compatible addition).
- Confirmation that 87 MC6809 tests + all sibling CPU tests pass unchanged.
- Dragon smoke-test outcome (if Phase 4.2 was completed).

## 6. Expected outcome

- **`TightLoopNOP`**: 14.2 M → 22–26 M instr/sec.
- **`MixedInstructionLoop`**: 11.7 M → 18–22 M instr/sec.
- 87 existing MC6809 tests pass unchanged.
- All sibling CPU packages unchanged.
- Legacy Dragon 32 continues to boot (Step 4.1 — unchanged anyway).
- NuGet MC6809 + Dragon ROM integration test passes 10 M-instruction run (Step 4.2, new).
- Speed-compare table delivered in `DOCS\improve-6809-before-after.md`.

## 7. Explicit out-of-scope

- No NuGet `Machines.Dragon32` port (Step 4.3 stretch only).
- No legacy-MC6809 changes (different codebase, not our concern).
- No cycle-accuracy improvements — this plan is throughput-only.
- No new 6309 opcodes (still registered as illegal stubs).
- No changes to the disassembler's indexed-mode rendering (open follow-up).

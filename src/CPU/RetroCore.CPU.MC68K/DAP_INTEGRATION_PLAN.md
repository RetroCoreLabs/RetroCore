# MC68K DAP Integration Plan

**Date:** 2026-05-23
**Scope:** Full skill rollout per `retrocore-cpu-dap-validation`, the 15-item completion checklist.
**Authority:** `~/.claude/skills/retrocore-cpu-dap-validation/SKILL.md` (the recipe),
plus the production patterns from Intel8080 / Z80 / MOS6502 / MC6809.

---

## Survey of current MC68K state

### Already in place
- `MC68KCpu : CpuBase` — mature, four CPU levels (M68000 / M68010 / M68020 / M68030 / M68040 / M68060), full FPU (MC68881/2), PMMU (MC68030/40).
- `ExecuteOne()` at `src/MC68KCpu.cs:271` (also `ExecuteOneSafe`, `ExecuteMany`).
- `CpuState` mutable struct, public fields, Musashi-style flags.
- `MC68KRegisters` class with `[Register]`-decorated properties (audit needed).
- 65536-entry dispatch table built by source generator from `[Opcode]` attributes.
- Instruction handlers are templates expanded by the generator into `obj/Debug/.../generated/Instructions.Op*.g.cs` files.
- Single `Instructions.cs` shim file + `Instructions/Templates/*.template.cs` source.
- 42 hand-written test files + Tom Harte 68000.official.json SingleStep harness.

### Gaps against the skill
1. **No CALL/RET tracker hooks** — `OpBSR`, `OpJSR`, `OpRTS`, `OpRTE`, `OpRTR`, `OpTRAP`, `OpLINK`, `OpUNLK`, `OpJMP` (when it's a tail call), exception entry path, `OpCALLM`/`OpRTM` (68020), `OpA_Line`/`OpF_Line` traps — none of these notify `CallStack.OnCall/OnReturn`.
2. **No BP check at ExecuteOne entry** — `CheckBreakpointAndHaltIfHit()` not invoked.
3. **`CpuState` has no backref to its owning CpuBase** — instruction handlers can't reach the `CallStack` / `Debugger` / `Tracer` fields because those live on the heap CpuBase, not in the struct. Need to add `public MC68KCpu? Owner;` (or `CpuBase? Owner`) to CpuState.
4. **`MC68KRegisters` [Register] audit needed** — verify D0-D7 (32-bit), A0-A6 (32-bit), USP/SSP/MSP (32-bit), PC (32-bit), SR/CCR (16/8-bit) all carry correct `BitWidth`; internal scratch (`FetchedValue`, `AddressAbsolute`, EA pre/post-inc, etc.) marked `IsVisible = false`.
5. **No `Machines.Generic68K` package** — needed for a CPU-only DAP test machine (parallel to `Machines.Generic8080`, `GenericZ80`, `Generic6502`, `Generic6809`).
6. **No DAP integration test fixtures** — needs the 12-fixture suite plus the 68K-specific scenarios listed below.

---

## 15-item completion checklist mapping (from skill §12)

| # | Item | Today | Action |
|---|------|-------|--------|
| 1 | CALL handlers invoke `OnCall(callerPc, targetPc, returnPc)` | ❌ | Edit BSR/JSR/CALLM templates + exception path |
| 2 | RET handlers invoke `OnReturn(toPc)` | ❌ | Edit RTS/RTE/RTR/RTM templates |
| 3 | Interrupt service invokes `OnCall` | ❌ | Edit `ExceptionHandling.ProcessInterrupt` + `ProcessException` |
| 4 | `[Register]` BitWidth correct | ⚠️ | Audit MC68KRegisters.cs (32 = D/A/PC/USP/SSP/MSP, 16 = SR, 8 = CCR) |
| 5 | Internal scratch `IsVisible = false` | ⚠️ | Same audit |
| 6 | `Machines.Generic68K` package exists with `MountProgram` + Ram | ❌ | New csproj + `Generic68KMachine.cs` + `[Machine(Id="generic68k")]` |
| 7 | Reset eagerly fetches the entry vector | ⚠️ | 68K Reset reads SSP at $00000000 then PC at $00000004. Verify behavior; MountProgram patches the reset vector. |
| 8 | 12-fixture DAP test suite implemented | ❌ | Mirror the 8080 patterns in `tests/DapIntegration/` |
| 9 | Adversarial composition tests (P2-7, 4 tests) implemented | ❌ | Same |
| 10 | CPU registered in `aggregate-dap-test-report.ps1` | ❌ | Add row to the host-list array |
| 11 | Aggregate report regenerates clean | ❌ | Verify after wiring |
| 12 | No regressions in other CPUs' DAP tests | ❌ | Final verification pass |
| 13 | `ExecuteOne()` first line is `if (CheckBreakpointAndHaltIfHit()) return 0;` | ❌ | Insert at top of `MC68KCpu.ExecuteOne()` |
| 14 | Machine `Run()` loop bails on `_cpu.StopMode != NONE` | ❌ | `Generic68KMachine.Run` |
| 15 | Run-loop BP regression test exists | ❌ | `Cpu68KDapRunLoopBreakpointTests.cs` |

---

## 68K-specific scenarios (P2-7 adversarial set, adapted)

Beyond the canonical 8080-style adversarial composition (corrupted-return, self-modifying loop, IRQ-during-corrupted, corrupted-recursion), the 68K needs scenarios that exercise its unique architecture:

1. **TRAP #N via A-line / F-line dispatch** — `Mac` ROMs use `0xAxxx` opcodes as A-trap calls dispatched through the OS jump table (vector 10). The tracker must see this as a CALL frame (vector 10 trap handler) AND `RTE` must pop it. Tom Mac toolbox patterns.

2. **68020 LINK long-form + UNLK** — long LINK (`4E16` form) pushes A-reg, sets A-reg=SP, subtracts 32-bit immediate from SP. UNLK reverses. Stack frame creation/destruction — tracker doesn't see these as CALL/RET (they're frame management) but the frame-walk fixture should verify they don't confuse the tracker.

3. **MOVEM register-set stack push/pop** — `MOVEM.L D0-D7/A0-A6,-(SP)` saves 15 registers atomically; `MOVEM.L (SP)+,D0-D7/A0-A6` restores them. Function prologue/epilogue idiom on 68K. Must NOT push tracker frames (these aren't CALLs).

4. **Supervisor / user stack split** — `MOVE.L A7,USP` (or vice versa) switches active SP. BSR pushes to whatever SP is active. Trap into supervisor pushes to SSP. Need to verify the tracker captures both contexts. (Foreshadows ADR 0004 multi-context — start a thread per stack mode if needed.)

5. **Bus-error stack frame** — 68000 pushes 7 words; 68010 pushes 29 words; 68020+ formats 8/A/B. RTE must walk the right format. Tracker should treat this as a CALL-equivalent into the bus-error handler.

6. **A-line trap with backed-up PC** — `OpILLEGAL` already backs up PC to PPC so the OS sees the A-opcode at the saved PC. Tracker `OnCall` must record `callerPc = PPC` (the A-opcode address), NOT the post-fetch PC.

7. **CALLM / RTM (68020 only)** — module-call instruction with module-descriptor-driven dispatch. Tracker sees it as a CALL; RTM pops with stack-pointer adjustment.

8. **STOP instruction** — supervisor opcode that halts the CPU until interrupt. The Run loop must detect STOP-mode-set and bail, similar to HLT on 8080.

---

## Execution order (P0 first; later items can land independently)

### Phase 1 — Foundation (skill items 4, 5, 6, 13, 14)
- Audit `MC68KRegisters.cs` `[Register]` attributes — BitWidth + IsVisible.
- Add `public MC68KCpu? Owner;` to `CpuState` (the one allowed heap backref, set in MC68KCpu ctor).
- Insert `if (CheckBreakpointAndHaltIfHit()) return 0;` at top of `MC68KCpu.ExecuteOne()`.
- Build clean.

### Phase 2 — Tracker hooks (skill items 1, 2, 3)
- Edit `Templates/BSR.template.cs` + JSR template + CALLM template — invoke `cpu.Owner?.CallStack?.OnCall(...)`.
- Edit `Templates/RTS.template.cs` (RTS + RTE + RTR) + RTM template — invoke `OnReturn`.
- Edit `ExceptionHandling.ProcessException` + `ProcessInterrupt` — invoke `OnCall` for exception entries (TRAP, IRQ, bus error, A-line, F-line, etc.) before jumping to the vector.
- Edit `OpILLEGAL` (A-line / F-line handling) — invoke OnCall with `callerPc = PPC` (per scenario #6).
- Build clean; verify Tom Harte 68000.official.json still 100% (tracker hooks add per-CALL/RET cost only, not per-instruction).

### Phase 3 — Generic68K machine (skill item 6, 7, 14)
- Scaffold `src/Machines/Generic/RetroCore.Machines.Generic68K/` from `_template` or by clone-adapting `Generic8080`.
- `Generic68KMachine.cs` — `[Machine(Id="generic68k", DisplayName="Generic Motorola 68000", Family="68K", Vendor="Motorola")]`, 1 MB RAM, no peripherals.
- `MountProgram(byte[] program, uint origin = 0x400)` — write program at $0400 (above exception vectors at $0000-$03FF); patch reset vector at $0000 (SSP) + $0004 (PC); `DoEagerReset()` reads them like Generic6502 does.
- `Run(int maxInstructions)` — tight loop; checks BOTH `_cpu.StopMode != NONE` (BP halt) AND CRASHED/HALT bits.

### Phase 4 — 12-fixture DAP test suite (skill items 8, 15)
Clone-adapt each fixture from `tests/DapIntegration/Cpu8080Dap*Tests.cs`:
- `Cpu68KDapIntegrationTests` (basic scopes / stack trace / instruction BP)
- `Cpu68KDapStepOutTests` (primitives + DAP roundtrip)
- `Cpu68KDapStepOutRobustnessTests` (IRQ during stepOut, self-modifying return during stepOut)
- `Cpu68KDapStackMemoryTests` (silicon stack vs tracker — 68K BSR pushes 32-bit PC, big-endian; SP pre-decrements by 4)
- `Cpu68KDapStackBoundaryTests` (wraparound at $00000000, supervisor/user stack split, MOVE.L A7,USP)
- `Cpu68KDapCorruptedReturnTests` (rewrite stacked return PC + divergence pinning)
- `Cpu68KDapNestedInterruptTests` (IRQ-level priority — IPL0..IPL7)
- `Cpu68KDapAdversarialCompositionTests` (4 tests: nested-corruption / self-modifying-loop / IRQ-during-corruption / corrupted-recursion — plus the 68K-specific: A-line interleave)
- `Cpu68KDapPartialSymbolsTests` (no symbols / partial map / overlapping)
- `Cpu68KDapJmpIntoMiddleTests` (JMP doesn't push tracker frame)
- `Cpu68KDapRecursionTests` (deep recursion)
- `Cpu68KDapMidExecutionAttachTests` (attach after history)
- `Cpu68KDapAttachDetachTests` (3 tests: attach during IRQ / detach mid-frame / reconnect preserves tracker)
- `Cpu68KDapRunLoopBreakpointTests` (the new pattern from 8080 — must call `machine.Run`, not `cpu.ExecuteOne`)

### Phase 5 — 68K-specific scenarios
- `Cpu68KDapAlineTrapTests` — Mac A-trap dispatch via vector 10.
- `Cpu68KDapSupervisorStackSplitTests` — bus error in supervisor while user code was running on USP.
- `Cpu68KDapBusErrorFrameTests` — 68000 7-word vs 68020 format 8 frames; tracker handles both RTE paths.
- `Cpu68KDapMOVEMTests` — MOVEM register-set push doesn't create tracker frames.
- `Cpu68KDapStopInstructionTests` — STOP halts machine.Run cleanly.

### Phase 6 — Aggregator integration (skill items 10, 11)
- Register `Generic68K` in `src/eng/scripts/aggregate-dap-test-report.ps1`.
- Regenerate report; verify all CPU sections render.

### Phase 7 — Final verification (skill item 12)
- Full sweep: `dotnet test` per CPU solution (Intel8080, Z80, MOS6502, MC6809, MC68K) — zero regressions across all five.
- Spot-check Tom Harte 68000.official.json — still 100% after tracker hook insertions.

---

## Risk inventory

- **Source generator + templates** — instruction handlers are generated. Changing a template invalidates incremental build; the generator must re-run. Tooling-wise, this should be transparent (the generator runs as part of `dotnet build`), but if a hook insertion breaks the generated code's compile, the error will appear in `obj/Debug/.../generated/Instructions.Op*.g.cs` — point there, not the template, when debugging.

- **Tom Harte 68000.official.json regression** — adding tracker hooks to CALL/RET means EVERY case in the corpus exercises the hook (null-checked when no debugger attached). Per-CALL/RET cost should be ~1 ns; the hot-path of non-CALL instructions is untouched. But if the hook accidentally allocates (boxing a value type, etc.), the perf gate will surface it. Pre-flight: add CheckBreakpointAndHaltIfHit FIRST (skill item 13), run perf gate, ensure ≥ baseline; then add the CALL/RET hooks; re-run perf.

- **Supervisor stack split** — the 68K has up to four SP candidates (USP/SSP/ISP/MSP). Run-loop bus reads of "SP" are unambiguous (the active SP is selected by SR bits), but tracker-side bookkeeping might confuse user vs supervisor frames. ADR 0004 (multi-context tracker) calls this out as future work; for v1 we accept that the tracker shows a single linear stream across supervisor / user transitions.

- **Exception frame formats** — 68000 vs 68010 vs 68020+ push different frame sizes onto the stack. The RTS-template `OpRTE` already handles formats 0/1/2/8/A/B. `OnReturn` should fire once per `OpRTE` regardless of format — the tracker doesn't care about the silicon-stack details, only that "a return happened".

- **No A7 single field** — the active A7 is `USP` or `SSP` or `MSP` selected by `SupervisorFlag` + `MasterFlag`. CpuState has separate `USP`, `SSP`, `MSP` fields. `[Register]` attributes need to expose ALL THREE plus a synthetic "A7" that resolves through `RegisterAccess.A7(ref cpu)` based on mode bits.

---

## Estimated effort

| Phase | Hours |
|---|---|
| 1 — Foundation (registers + BP at ExecuteOne) | 1.5 |
| 2 — Tracker hooks (CALL/RET/IRQ) | 2 |
| 3 — Generic68K machine | 1.5 |
| 4 — 12-fixture DAP test suite | 4 |
| 5 — 68K-specific scenarios | 2 |
| 6 — Aggregator integration | 0.5 |
| 7 — Final verification | 0.5 |
| **Total** | **~12 hours** |

Lands in 2-3 focused sessions. Phase 1+2 can land independently (foundation only); Phase 3 unblocks any GUI debugger use; Phase 4+5 are the test wall that pins the contract.

---

## What to commit per phase

- **Phase 1 commit:** "MC68K: BP at ExecuteOne + Owner backref + Registers audit"
- **Phase 2 commit:** "MC68K: CALL/RET/IRQ tracker hooks"
- **Phase 3 commit:** "Machines.Generic68K: scaffold + MountProgram + Run loop"
- **Phase 4 commit:** "MC68K DAP integration tests (12-fixture canonical suite)"
- **Phase 5 commit:** "MC68K: A-line trap + supervisor-stack + bus-error frame tests"
- **Phase 6+7 commit:** "MC68K: register in aggregator + final verification"

Each phase ends with all tests green per the verification protocol.

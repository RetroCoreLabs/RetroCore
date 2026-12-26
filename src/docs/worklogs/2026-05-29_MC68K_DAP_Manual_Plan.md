# Worklog — MC68K DAP suite expansion + manual test plan (2026-05-27 → 2026-05-29)

Follow-on session after `2026-05-23_MC68K_DAP_Integration.md` (the original 7-phase MC68K DAP integration). Three deliverables:

1. Closed the gap to the Intel 8080 reference DAP suite (11 → 36 tests, near-parity).
2. Wired the missing prerequisites in `DapMachineHost` so a human can actually drive 68K manual testing.
3. Shipped `DOCS/DAP_Manual_Test_Plan_MC68K.md` — a ~80-step manual walkthrough with explicit paths and per-client attach instructions.

## Commits

| Date | Commit | Headline |
|---|---|---|
| 2026-05-23 | `f5c4b221b` | MC68K DAP suite expansion: 11 → 36 tests across 13 new fixture files (RunLoopBreakpoint, AttachDetach, MidAttach, Recursion, InvalidFlow, JmpIntoMiddle, StackBoundary, DisassembleResponse, ScopesVariables, PartialSymbols, StaleBreakpoint, StepOutRobustness, AdversarialComposition × 4). Production bug fixed: `MC68KCpu.DebuggerDisassembler` returned null → DAP `disassemble` was returning 1-byte rows. Caught by the new disassemble test on first run. |
| 2026-05-27 | `8b5d6e181` | DapMachineHost prerequisites: wired Generic6502 / Generic6809 / GenericZ80 / Generic68K project references + new `--load <path>[@hexaddr]` + `--symbols <path>` flags. All five Generic\* now show in `machine.list`. End-to-end smoke verified: PC=$00001000, SSP=$000FFFFC after reset reads loaded vectors. |
| 2026-05-27 | `5f3622627` | DOCS/DAP_Manual_Test_Plan_MC68K.md — 1113-line manual test plan (~80 steps + 17 appendix programs + vector table reference + log template). |
| 2026-05-27 | `5d68e5411` | Manual plan revision: explicit "where to run" — paths table, two-terminal layout diagram, per-client attach steps (VS Code F5 / dap-debugger GUI cargo run / MCP debug_connect / in-repo DapClient). +120 lines. |
| 2026-05-29 | (this commit) | MC68K DAP.md tail link to manual plan + skill update + this worklog. |

## What landed

### Test suite expansion (2026-05-23 — commit `f5c4b221b`)

| Fixture file | Tests | Pins |
|---|---|---|
| `Cpu68KDapRunLoopBreakpointTests.cs` | 4 | `machine.Run()` honors BPs (real GUI regression cover); first-of-many BP wins; resume after BP hit; no spurious stop without BP |
| `Cpu68KDapAttachDetachTests.cs` | 3 | Attach during pending TRAP; detach mid-frame preserves tracker; reattach picks up existing frames |
| `Cpu68KDapMidAttachTests.cs` | 1 | ADR 0001 limit: mid-execution attach reports current PC only |
| `Cpu68KDapRecursionTests.cs` | 1 | Depth grows linearly; duplicate frames not collapsed; drain to zero |
| `Cpu68KDapInvalidFlowTests.cs` | 1 | RTS-without-JSR drifts gracefully |
| `Cpu68KDapJmpIntoMiddleTests.cs` | 1 | JMP doesn't push frame; DAP renders SYMBOL+offset |
| `Cpu68KDapStackBoundaryTests.cs` | 2 | SP into code; SP into vector table |
| `Cpu68KDapDisassembleResponseTests.cs` | 1 | One row per instruction (not per byte) — the canary that surfaced the `DebuggerDisassembler` bug |
| `Cpu68KDapScopesVariablesTests.cs` | 1 | Full 68K register layout with bit-width values |
| `Cpu68KDapPartialSymbolsTests.cs` | 3 | Stripped binary; partial map; overlapping entries (last-write-wins) |
| `Cpu68KDapStaleBreakpointTests.cs` | 2 | stepOut fires on hit; stale BP after corrupted RTS remains (ADR 0003 limit) |
| `Cpu68KDapStepOutRobustnessTests.cs` | 1 | TRAP fires mid-SUB after stepOut armed — BP still fires on return |
| `Cpu68KDapAdversarialCompositionTests.cs` | 4 | Corrupted-return during nested unwind; self-modifying-return loop ×4; corrupted recursion 3-deep + outermost frame; TRAP DURING corrupted unwind |

**Result**: 36 tests, all green in 457 ms. Aggregator report (`DOCS/DAP_Integration_Test_Report.md`) now 3961 lines covering 5 CPUs.

**Production bug**: `MC68KCpu.cs` previously had no `DebuggerDisassembler` override → DAP `disassemble` fell through to the byte-record stub returning 1 byte per row. Fix: add `private MC68KDisassembler? _disassembler;` field + `public override DisassemblerBase? DebuggerDisassembler => _disassembler;` override. Disassemble now correctly returns 6-byte `JSR (xxx).L` rows.

### DapMachineHost prerequisites (2026-05-27 — commit `8b5d6e181`)

Without these, a human couldn't run 68K manual tests:

- **Project refs**: added `Generic6502`, `Generic6809`, `GenericZ80`, `Generic68K` to `DapMachineHost.csproj`. Previously only `Generic8080` + `CPM80` + `Tiki100` + `Dragon` were reachable.
- **`--load <path>[@hexaddr]`**: writes a binary blob into RAM at the given hex address (default 0). Repeatable. After the last load, the machine is reset so any vectors written into low memory take effect. Address forms: `0x1000`, `$1000`, bare hex.
- **`--symbols <path>`**: loads a text symbol map (`HEXADDR NAME` per line, `#` comments, blanks skipped). Multiple `--symbols` accumulate into one `MutableSymbolProvider` installed on `Cpu.SymbolProvider`.

End-to-end smoke (`dotnet run -- --machine generic68k --load vec.bin@0x0 --load prog.bin@0x1000 --symbols prog.sym --eval cpu.regs`) confirms: PC=$00001000, SSP=$000FFFFC after `machine.reset` re-reads the loaded vectors; 2 symbols loaded and visible to `stackTrace`.

### Manual test plan (2026-05-27 — commits `5f3622627` + `5d68e5411`)

**File**: `E:\Dev\Repos\Ronny\RetroCore\DOCS\DAP_Manual_Test_Plan_MC68K.md` (1233 lines, ~80 steps).

Layout:

| Section | Steps | Scope |
|---|---|---|
| 0 | 6 subsections | **Prerequisites** — paths table, two-terminal layout, build command, four client options + VS Code launch.json, final checklist |
| 1 | 3 | Launch & attach (Terminal A + Terminal B labelling) |
| 2 | 8 | Basic execution control |
| 3 | 10 | Stack trace + symbols (basic, nested, BSR.W, mid-attach, stripped, partial, recursion) |
| 4 | 8 | Register inspection (full surface, bit-widths, setVariable, FPU on 68040+) |
| 5 | 5 | Memory operations |
| 6 | 6 | Disassembly (multi-byte JSR/MOVEM/TRAP/BSR.W, symbols, neg offset) |
| 7 | 11 | **68K-specific exceptions** — TRAP/A-line/F-line push-PC divergence, CHK, DIVU, illegal, privilege, bus, address |
| 8 | 8 | Stack mechanics (BE longword push, USP/SSP/MSP toggle, MOVEM layout, STOP, A7 absence) |
| 9 | 6 | Interrupts (autovector, vectored, IPL mask, NMI, wake-from-STOP, nested-during-JSR) |
| 10 | 4 | stepOut robustness |
| 11 | 5 | Adversarial scenarios |
| 12 | 4 | Lifecycle (detach, reattach, restart, terminate) |
| 13 | 3 | CPU-level variants (M68010 / M68020 / M68040) |
| 14 | 2 | Exit & cleanup |
| Appendix A | 18 | Ready-to-load hex dumps (A.0 vectors through A.17 TRAP-during-corrupt) |
| Appendix B | — | Vector table reference (0–47 + 64+) |
| Appendix C | — | Expected-vs-actual log template |

Estimated time: ~90 minutes full suite, ~10 minutes smoke-only (sections 0, 1, 2, 14).

### Documentation cross-references (2026-05-29 — this commit)

- `src/docs/dap-cpu-tails/MC68K.md` §9.6 now links to the manual plan.
- `src/CPU/RetroCore.CPU.MC68K/DAP.md` regenerated.
- `retrocore-cpu-dap-validation` skill §8b mentions the manual-test-plan pattern so future CPU ports know to write one.

## Final gates

- Build: 0 errors / 0 warnings.
- MC68K DAP integration suite: **37 tests, all green** (full parity with the Intel 8080 reference).
- MC68K full suite (excl. SingleStep + Performance): **1394+ tests green**.
- Generic68K harness: **5/5 smoke tests green**.
- DapMachineHost catalogue: 5 Generic\* + CPM80 + Tiki100 + Dragon32/64 reachable.
- Aggregator report: 5 CPUs, 3961 lines.
- DAP.md: 358 lines, 9 sections including the manual-plan reference.

## What's still open

- ~~`--cpu-level <level>` flag in DapMachineHost — not yet exposed; Generic68K's default ctor is M68000. Section 13 of the manual plan flags this and asks the tester to skip M68010/M68020/M68040-specific tests until the flag is added. ~10 LOC.~~
- ~~`setDataBreakpoints` server-side wiring — touched during the framework refactor but no integration test covers it yet. Section 5.5 of the manual plan calls this out as "skip if unimplemented".~~ **Partially closed 2026-05-29.** Server side is complete (`DapDebugSession.HandleSetDataBreakpoints` + `HandleDataBreakpointInfo` + `supportsDataBreakpoints` capability + `MatchAndFire` emitting `stopped/data breakpoint` events; unit-tested in `src/Debugger/RetroCore.Debugger.Dap.Server/tests/PhaseAB/WaitForClientAndPhaseBTests.cs`). Integration test added at `src/CPU/RetroCore.CPU.MC68K/tests/DapIntegration/Cpu68KDapDataBreakpointTests.cs` but currently `[Ignore]` — the canonical `RetroCore.SystemBus.SystemBus.WriteMemory*` paths never invoke `RaiseMemoryAccessed` (only the streamer ring buffer), so `Bus.MemoryAccessed` — which `MachineBase.AttachDebugger` (line 702-707) subscribes the watchpoint manager to — never fires during real CPU writes. Framework gap to close: have `SystemBus.WriteMemory` / `WriteMemory16` / `WriteMemory32` raise the event when `MemoryAccessed` has subscribers (or land a separate watchpoint-aware write path). Un-ignore the integration test once that's done.
- ~~Section 11.5 of the manual plan ("Deep recursion + multiple corrupted returns") is not in the auto suite — adding it would push the suite to 37 tests = full parity with 8080.~~ **Landed** — `Cpu68KDapAdversarialCompositionTests.DeepRecursionWithMultipleCorruptions_TrackerStaysCleanAcrossMixedUnwind` covers 6-deep recursion with TWO corrupted return PCs (2nd-from-outermost → REDIRECT1 sets D0=$AA; 4th-from-outermost → REDIRECT2 sets D2=$BB) interleaved with four clean RTSes. Auto suite now at **37 tests** = full parity with 8080.

## Closed in follow-up

- `--cpu-level <level>` flag in DapMachineHost — landed. Accepts `M68000`/`M68010`/`M68020`/`M68030`/`M68040`/`M68060` (case-insensitive). When the attached machine is `Generic68KMachine`, the host drops the catalogue-built default-M68000 instance and re-attaches a freshly-constructed `Generic68KMachine(CpuLevel)` via a localized `MachineSession._current` reflection swap before `--load` / `--symbols` apply. Section 13 of the manual plan can now be executed end-to-end.

## Open follow-ups

- Aggregator script reports MC68K + MC6809 jobs as exit 1 due to parallel `dotnet test` output collisions when 5 jobs share output paths; reports still aggregate correctly. Could be fixed by `--no-build` after a single warm-up build pass.
- F-line trap (vector 11) doesn't have a dedicated auto-test — covered only by §7.5 of the manual plan.
- 68020+ master-stack frame (Format $1 throwaway) — handled by `ProcessInterrupt` but no dedicated auto-test.

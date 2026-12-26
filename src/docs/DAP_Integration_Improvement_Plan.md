# DAP Integration Test Suite — Improvement Plan

Consolidates two reviews of `DOCS/DAP_Integration_Test_Report.md`:
- **Internal (Claude):** read the rendered report end-to-end against the test source code, focusing on logical inconsistencies and coverage claims vs. actual coverage.
- **External (ChatGPT):** higher-level critique on debugger-model architecture, stack-memory validation, and interrupt-safe behaviour.

Items are categorised by source. Each one is rated by severity and acted on independently.

---

## Reviews compared

### Where the two reviews agree

| Finding | Internal | External |
|---|---|---|
| Frame-name semantic bug — `CallStackFrame.FunctionName` stores call-target, not enclosing function | yes | yes |
| 6502 Step 1 reports "PC follows reset vector to $F000" but shows PC=$0000 | yes | yes |
| stepOut tests don't fully validate the unwind path | yes (notes DAP `stepOut` command isn't actually sent) | yes (notes intermediate-BP and unwind-correctness gaps) |
| Frame-semantic policy needs to be defined | yes (display inconsistency) | yes (formal definition) |

### What the external review adds (legitimate)

- **Tracker bookkeeping ≠ machine-stack correctness.** Tests verify `OnCall` / `OnReturn` push/pop but never check SP value, bytes actually pushed to RAM, or RTS pull semantics. A CPU whose stack handling is broken but whose tracker is correct passes everything.
- **Interrupt flows untested.** IRQ / NMI / BRK / RTI / FIRQ / SWI paths are not exercised. Only the synchronous CALL family.
- **Recursion tests absent.** Duplicate-symbol stack rendering is a common bug class in debuggers.
- **No corrupted / invalid-control-flow tests.** RET-without-CALL, stack underflow, jump-into-middle-of-function.
- **Mid-execution attach is uncovered.** Whether the debugger can be attached after the CPU has been running for a while (no tracker history) is unknown.
- **Source-of-truth architecture question.** Pure tracker vs. hybrid tracker+unwinder vs. real-memory unwinder. Currently we run "pure tracker"; this decision shapes interrupt / context-switch / coroutine support.

### Where the external review is wrong

- **Claim:** "Report generator formatting corruption" with examples like `Assertions: A=\n88\n✅\n,\nP\nC\n=\n88✅`.
- **Reality:** Confirmed by `grep -n Assertions` against the actual file. **Every assertion line is one clean line.** Example from line 81: `**Assertions:** A=$42 ✅, stackFrames.Count=1 ✅`. No fragmentation, no wrapping, no merged words.
- **Conclusion:** The external reviewer either viewed a mis-rendered copy or hallucinated the corruption. **Drop this item from the plan** — it is not a real defect.

---

## Plan — categorised by severity

Severity scale:
- **P0** — actual bug or claim-vs-reality mismatch in the existing artifacts
- **P1** — meaningful coverage gap; should land before the suite is trusted in CI
- **P2** — broader robustness work; lands as the debugger matures
- **P3** — UX / cosmetic; pure quality-of-life

---

### P0 — actual bugs

#### P0-1. Fix `CallStackFrame.FunctionName` semantics

Today `CallStackTracker.OnCall(callerPc, targetPc, returnPc)` stores `FunctionName = TryResolveAddress(targetPc).Name`. The frame's name therefore reflects the **call target**, not the **enclosing function**. Stack-trace UIs conventionally label a frame with the function the code in that frame lives in — i.e., the *caller's* enclosing function.

The reporter's fallback path (the `DapDebugSession` tracker case) resolves the caller-PC nearest-preceding and gets the right answer (`MAIN` at `$F000`, `SUB1` at `$F010`). The rich tracker disagrees, producing `SUB1` and `SUB2` for the same addresses (see lines 262 vs 657 of the report — same callerPc, two different names).

**Fix options:**

1. **Change `OnCall` to resolve `callerPc` nearest-preceding** — store the enclosing function. Existing tests (1+) that assert against `FunctionName` need updating.
2. **Store both** — `EnteredFunctionName` (target) + `CallSiteEnclosingFunctionName` (caller-PC resolve). Reporter / DAP renderer picks the right one for the surface.
3. **Rename + document** — leave the value as-is, rename the field to `TargetFunctionName`, document that the DAP renderer must resolve caller-PC separately for the display name.

**Recommendation: option 1.** It matches how DAP / IDEs render stacks and matches the (correct) fallback path. Net effect: one symbol-provider lookup at OnCall time, no extra storage.

#### P0-2. Fix 6502 "lazy reset" misleading display

The 6502 reset sequence runs during the first `ExecuteOne` (the IRQ-RESET service path fetches the vector). `Generic6502Machine.MountProgram` raises `IrqType.RESET` but `Cpu.Registers.PC` stays at `$0000` until the first instruction executes.

The report's Step 1 says "PC follows reset vector to $F000" then shows `PC = $0000`. The description and value contradict.

**Fix options:**

1. **Pre-tick the CPU once during `MountProgram`** so PC reflects the reset vector before any test step runs. Risk: changes observable post-mount state for unrelated tests.
2. **Change the Step 1 description** in the 6502 tests to "Reset state — PC = $0000 (vector fetch deferred until first ExecuteOne)". Honest but exposes a quirk that every reader has to learn.
3. **Make `Generic6502Machine.MountProgram` eagerly fetch the vector** (write PC directly from `$FFFC/$FFFD` after raising RESET). Mirrors how the MC6809 reset is observable.

**Recommendation: option 3.** Makes the 6502 behave the same way the user expects ("after Reset, PC = vector") without lying in the test description, and aligns Generic6502 with Generic6809's observable contract.

#### P0-3. Implement real DAP `stepOut` in `DapDebugSession`

Today `DapDebugSession.HandleStep` is a stub that clears stopMode and emits a `stopped` event — it doesn't compute a step-out target or install a one-shot breakpoint. The current stepOut tests work around this by directly calling `CallStackTracker.GetStepOutTarget()` and `setInstructionBreakpoints` themselves. The DAP `stepOut` command is **never actually sent** in any test.

**Fix:**

1. Implement `HandleStepOut`:
   - Query `cpu.CallStack` for the step-out target. (Requires `GetStepOutTarget` to be on `ICallStackTracker` — currently only on the concrete `CallStackTracker`. Promote to the interface, default to `null` in `DapCallStackTracker`.)
   - If target is null: respond with success but emit `stopped` immediately (matches current step-in/over behaviour).
   - If target is non-null: install a one-shot breakpoint at that PC, clear stopMode, respond with success. When the BP fires, the existing breakpoint-hit path emits `stopped` and removes the one-shot BP.
2. Wire `HandleStep` (the existing combined handler) to dispatch `StepOut` to `HandleStepOut` instead of the stub.
3. Update the stepOut integration tests to send DAP `stepOut` and assert the resulting `stopped` event arrives with `reason = "step"` at the right PC. Today's tests become "stepOut primitives" tests; the new ones validate the DAP wire path.

---

### P1 — coverage gaps

#### P1-1. Add stack-memory validation to every CALL/RET test (external #4–5)

Currently a CPU whose tracker is correct but whose actual stack memory handling is broken passes every test. Per CALL/RET test, additionally assert:

- SP value before the CALL
- SP value after the CALL (decremented by N for stack-growing-down CPUs)
- Bytes actually written to the stack at `[SP, SP+N)` — verify the return address bytes
- SP value after the RET (back to pre-CALL SP)
- For 6502: prove the `PC-1 / PC+1` JSR/RTS dance (push of `(returnPc-1).hi`, `(returnPc-1).lo`; pop and increment)
- For 6809: prove the full system-stack layout — push order high-byte then low-byte
- For Z80 RETI/RETN: distinguish them by IFF1/IFF2 side-effects, not just PC restoration

#### P1-2. Add DAP `scopes` + `variables` requests per fixture

The register-layout reflection cache (Task 12 in the original plan) is not exercised at the DAP wire level. Add one test per CPU that:

1. Pauses the CPU at a known PC
2. Sends DAP `scopes` — assert a "Registers" scope is returned with a sensible `variablesReference`
3. Sends DAP `variables { variablesReference }` — assert every architectural register appears with its current value and the right hex / decimal formatting

#### P1-3. Add interrupt-flow tests (external #6)

Per CPU:

- **8080:** software TRAP (`RST` already covered) — add HW IRQ if the path is implemented.
- **Z80:** `IM 0` / `IM 1` / `IM 2` entry, `RETI` from a real IRQ entry (not just byte-pattern), nested IRQ.
- **6502:** IRQ entry (via `RaiseInterrupt(IrqType.IRQ)`), NMI, `BRK`, `RTI` unwind.
- **6809:** IRQ, FIRQ (note FIRQ pushes a *short* frame — easy to break), `SWI` / `SWI2` / `SWI3`, `RTI` full + short frame distinction.

For each: a test program that takes the interrupt, runs the handler, and returns. Validate tracker push/pop, SP movement, stack contents.

#### P1-4. Add recursion tests (external #10)

Per CPU, a test program that calls `FACT` (factorial-style) 3–5 times deep. Assert:

- Tracker depth grows to N
- Stack-trace shows the same function name N times in a row
- After all returns, depth = 0
- DAP `stackTrace` response renders N identical-name frames without de-duplication or collapsing

#### P1-5. Honest stepOut DAP roundtrip

Rename current "stepOut" tests to `StepOutPrimitives_TargetResolvesAndBreakpointFires`. Add a new test per CPU that sends real DAP `stepOut` (depends on P0-3 landing) and asserts the resulting `stopped` event.

---

### P2 — robustness

#### P2-1. Source-of-truth architectural decision (external Q1)

Today the call-stack model is **pure tracker** — `CALL → push`, `RET → pop`. This breaks for:

- Operating systems that switch context outside CALL/RET (SINTRAN on ND-100, BIOS on CP/M with custom dispatch).
- Coroutines / fibers / setjmp-longjmp.
- Interrupts that don't pair entry with explicit `RTI`.
- Mid-execution debugger attach (no tracker history).

Choices documented in the external review:

- **A — Pure tracker** (today's model). Simple, correct for synchronous code, broken for everything else.
- **B — Hybrid.** Tracker is the primary source; debugger can fall back to memory unwind when tracker history is empty / inconsistent.
- **C — Real unwinder.** DAP stack is always reconstructed from emulator memory + ABI knowledge. Tracker becomes an audit trail, not a source of truth.

**Decision needed before** ND-100 ports (SINTRAN's MON instruction is a non-CALL context transfer) or any OS-aware machine lands. Recommendation: write a one-page ADR in `DOCS/ADR/` and commit before the next CPU is hooked.

#### P2-2. Mid-execution attach test (external #Q3)

Run the CPU for 1000 instructions through nested calls, *then* attach the DAP session. Assert that:

- `stackTrace` returns at least the current frame
- Subsequent CALL/RET events do update the tracker correctly
- The "missing history" is reported honestly (not silently shown as empty)

Outcome shapes what API surface mid-attach needs — likely a `tracker.SeedFromMemory(...)` helper for the hybrid model.

#### P2-3. Invalid-control-flow tests (external #7)

Per CPU:

- RET without prior CALL — tracker must not crash / underflow
- Recursive nested CALL beyond a sensible depth (~100) — tracker must not OOM
- Jump-into-middle-of-function via `JMP` after computing target — tracker must not invent a frame
- Stack pointer rewritten to garbage by guest code then `RET` — tracker must drift gracefully

#### P2-4. Formal DAP frame semantics document (external #9)

Write `DOCS/ADR/dap-frame-semantics.md` defining:

- What does a DAP frame's `Name` mean? (After P0-1: the enclosing function.)
- What does `InstructionPointerReference` point at? Current PC vs. call site vs. return site?
- What's the relationship between `Source.line` and `instructionPointerReference`?
- How are inlined frames represented? Tail calls?
- How are interrupt entries vs. CALL frames distinguished?

---

### P3 — reporter UX

#### P3-1. Disassembly-aware program listing

The current one-byte-per-line dump (e.g. lines 26–39) is unreadable. Replace with disassembly via each CPU's `DebuggerDisassembler`:

```
$F000  10 CE FF 00       LDS  #$FF00      ; ENTRY
$F004  BD F0 10          JSR  $F010
$F007  20 FE             BRA  *
$F010  86 88             LDA  #$88        ; MAIN
$F012  39                RTS
```

Each CPU package already ships a disassembler; the reporter just needs to call it for every instruction in the program.

#### P3-2. Resolve "shallowest first" vs DAP "innermost first" inconsistency

The tracker view in Step 2 lists frames shallowest-first (MAIN at top). The DAP `stackTrace` table in Step 3 lists frames innermost-first (current PC at top). Same call stack, opposite orderings, same report — confusing.

Pick one and stick with it across both views. Default to **innermost-first** (matches DAP, IDEs, gdb).

#### P3-3. Tighten symbol-name formatting

`MAIN  (0xF000)` — two spaces because the code does `name + "  (0x..."` unconditionally. Compose differently when there's no offset.

```
MAIN              ; no offset
MAIN+0x3 (0xF003) ; with offset
```

Drop the redundant parenthesised address when it equals the symbol's own address.

#### P3-4. Strip double `---` between fixtures

The per-fixture report ends with `---` and the aggregator prepends `---`. Either trim trailing `---` when concatenating or stop prepending.

#### P3-5. Add aggregate header summary

Top of `DAP_Integration_Test_Report.md` should show:

- Total tests run / passed / failed across all fixtures
- Build configuration (Debug/Release)
- Target framework (`net9.0`)
- Run host (Windows / Linux / Mac, .NET version)

Generated alongside the timestamp already present.

#### P3-6. Run aggregator tests in parallel

`Start-Process` per CPU sequentially takes ~30 s. `Start-Job` + `Wait-Job` would cut it to ~10 s. Not urgent; matters once more CPUs are hooked.

---

## Suggested execution order

1. **P0-1** (frame-name semantics) — fixes the user-visible inconsistency that motivated this review.
2. **P0-2** (6502 eager reset) — one-line behavioural change, eliminates the misleading report.
3. **P1-2** (`scopes` + `variables` per fixture) — small effort, closes the most glaring coverage hole.
4. **P0-3** (real DAP `stepOut`) — modest implementation work in `DapDebugSession`; unblocks honest stepOut testing.
5. **P1-1** (stack-memory validation) — touches every existing CALL/RET test but the assertions are mechanical.
6. **P1-4** (recursion) + **P1-3** (interrupt flows) — new programs, new tests; biggest coverage payoff.
7. **P2-1** (source-of-truth ADR) — before the next CPU with OS context-switch semantics lands.
8. **P3-*** in any order; pure reporter polish.
9. **P2-3** (corrupted flow) + **P2-2** (mid-attach) + **P2-4** (frame-semantics ADR) — robustness work as the debugger goes from "demo" to "production".

## Items NOT included

- ChatGPT's "report generator formatting corruption" (its example was `A=\n88\n✅\n,\nP\nC\n=\n88✅`). Verified by direct `grep -n` on the rendered file: every assertion line is one clean line. The claim is hallucinated and is not in the plan.

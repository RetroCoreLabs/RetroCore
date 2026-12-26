# DAP Interface Validation Plan

**Created:** 2026-05-23
**Trigger:** Two latent bugs shipped because existing tests validated the WIRE PROTOCOL (response shape, stopped-event reason) but NOT THE BEHAVIORAL CONTRACT (did the CPU actually advance? did the bytes returned actually represent a real instruction?).

## Post-mortem of the two bugs

### Bug A — `disassemble` returned one row per BYTE
- **Symptom:** GUI shows every byte as a separate "instruction" with operand bytes decoded as standalone garbage.
- **Why tests missed it:** existing fixtures call `DisassemblerBase.Disassemble(start, end)` directly — they bypass the DAP handler. The DAP handler iterated `start + i` and read 1 byte per row.
- **Root cause class:** no end-to-end test that asserts "DAP response addresses advance by `InstructionSize`, `InstructionBytes` contains all operand bytes".

### Bug B — `stepIn` / `next` returned success but CPU didn't move
- **Symptom:** GUI sends `stepIn`, gets a `stopped` event with `reason: "step"`, but PC stays at 0x0000.
- **Why tests missed it:** `ExecutionHandlerTests.Next_ClearsStopMode_EmitsStoppedWithReasonStep` only asserts the wire response (`Reason == Step`). It does NOT assert that PC advanced. The handler in fact only cleared StopMode and emitted the event — no `Run(1)` call. Tests "passed" because the wire was correct.
- **Root cause class:** handler tests pin protocol shape, not observable behavior.

Both bugs share the same failure: **the tests validate that the SERVER REPLIED, not that the SERVER DID WHAT IT CLAIMED**.

---

## Pattern: every handler test must assert observable effect

For every DAP command the server handles, a test must answer two questions:

1. **Wire contract** — does the request return success + the right response shape? (Existing tests cover this.)
2. **Behavioral contract** — did the server actually do the thing? (Mostly NOT covered.)

The disassemble fix added a behavioral test (asserts `InstructionBytes` contains the full opcode + addresses advance by instruction size). Every other handler needs the same treatment.

---

## Inventory of DAP commands the server handles

From `DapDebugSession.HandleRequest` switch, in source order:

### Lifecycle (8 commands)

| Command | Handler | Wire test | Behavioral test | Status |
|---|---|---|---|---|
| `initialize` | `HandleInitialize` | ✅ | ✅ capabilities body | OK |
| `launch` | `HandleLaunch` | ✅ | ⚠️ — RetroCore returns success for launch but does nothing (file-loading not wired). Test should assert this explicit limit. | P1 |
| `attach` | `HandleAttach` | ✅ | ✅ via integration tests | OK |
| `configurationDone` | `HandleConfigurationDone` | ✅ | ⚠️ — does it actually transition state? | P2 |
| `disconnect` | `HandleDisconnect` | ✅ | ⚠️ — does it cleanly close transports? Does host stay alive? | P1 |
| `terminate` | `HandleTerminate` | ✅ | ⚠️ — does it actually terminate? | P1 |
| `restart` | `HandleRestart` | ✅ | ❌ — does it reset CPU state? Clear tracker? Clear one-shot BPs? Untested. | **P0** |
| `cancel` | `HandleCancel` | ✅ | n/a (no observable state) | OK |

### Execution control (8 commands)

| Command | Handler | Wire | Behavioral | Status |
|---|---|---|---|---|
| `continue` | `HandleContinue` | ✅ | ✅ asserts StopMode cleared. Should also assert CPU executes ≥ 1 instruction before next pause. | P2 |
| `pause` | `HandlePause` | ✅ | ⚠️ — asserts StopMode set but not that CPU actually halts mid-execution | P2 |
| `next` | `HandleStep` | ✅ | ❌ **bug B** — fixed today; needs test asserting PC advances | **P0** |
| `stepIn` | `HandleStep` | ✅ | ❌ **bug B** — same | **P0** |
| `stepOut` | `HandleStepOut` | ✅ | ✅ partial (integration tests assert breakpoint lands at returnPc) | OK-ish |
| `stepBack` | `HandleStep` | ✅ | ✅ — fixed today to explicitly return error. Needs test asserting failure. | **P0** |
| `reverseContinue` | `HandleStep` | ✅ | ✅ — same as stepBack | **P0** |
| `goto` | `HandleGoto` | ✅ | ❌ — does it actually move PC? Untested. | **P0** |

### Breakpoints (8 commands)

| Command | Handler | Wire | Behavioral | Status |
|---|---|---|---|---|
| `setInstructionBreakpoints` | `HandleSetInstructionBreakpoints` | ✅ | ✅ — integration tests assert BP fires | OK |
| `setBreakpoints` (source) | `HandleSetBreakpoints` | ✅ | ⚠️ — stub returns empty; no behavioral test that it actually works for source-aware providers | P3 |
| `setFunctionBreakpoints` | `HandleSetFunctionBreakpoints` | ✅ | ❌ — no test that the BP at the resolved symbol fires | **P1** |
| `setDataBreakpoints` | `HandleSetDataBreakpoints` | ✅ | ❌ — no test that the watchpoint fires on read/write | **P1** |
| `dataBreakpointInfo` | `HandleDataBreakpointInfo` | ✅ | ❌ — returns dataId; behavioral test missing | P2 |
| `setExceptionBreakpoints` | `HandleSetExceptionBreakpoints` | ✅ | ❌ — does the `cpu` filter actually stop on illegal opcodes? Untested. | **P1** |
| `breakpointLocations` | `HandleBreakpointLocations` | ✅ | ❌ — does it return valid PC ranges from the source map? | P2 |
| `listInstructionBreakpoints` | (custom) | ⚠️ | ❌ | P2 |
| `listDataBreakpoints` | (custom) | ⚠️ | ❌ | P2 |

### Inspection (10 commands)

| Command | Handler | Wire | Behavioral | Status |
|---|---|---|---|---|
| `threads` | `HandleThreads` | ✅ | ✅ — asserts thread 1 always present | OK |
| `stackTrace` | `HandleStackTrace` | ✅ | ✅ — integration tests assert frame contents + ordering | OK |
| `scopes` | `HandleScopes` | ✅ | ✅ — asserts Registers scope returned | OK |
| `variables` | `HandleVariables` | ✅ | ✅ — asserts register names + widths | OK |
| `setVariable` | `HandleSetVariable` | ✅ | ❌ — does setVariable(A, 0x42) actually update register A? Untested. | **P0** |
| `evaluate` | `HandleEvaluate` | ✅ | ❌ — register read works; arithmetic / memory dereference untested | P2 |
| `readMemory` | `HandleReadMemory` | ✅ | ✅ — returns bytes; format roundtrip tested | OK |
| `writeMemory` | `HandleWriteMemory` | ✅ | ⚠️ — does the write actually land in RAM? Tested in integration but not in handler tests | P2 |
| `disassemble` | `HandleDisassemble` | ✅ | ✅ — **fixed today**, new regression test in `Cpu8080DapDisassembleResponseTests` | OK |
| `symbolList` | `HandleSymbolList` | ✅ | ⚠️ — returns list; sort + filter behavior untested | P3 |

### Auxiliary / spec-stub (8 commands)

| Command | Handler | Wire | Behavioral | Status |
|---|---|---|---|---|
| `restartFrame` | `HandleRestartFrame` | ✅ | n/a (returns not-supported; needs test asserting that) | P2 |
| `setExpression` | `HandleSetExpression` | ✅ | n/a (stub) | P3 |
| `stepInTargets` | `HandleStepInTargets` | ✅ | ⚠️ — returns single target; behavioral test for CALL-class instructions missing | P2 |
| `gotoTargets` | `HandleGotoTargets` | ✅ | ❌ | P2 |
| `completions` | `HandleCompletions` | ✅ | n/a (stub) | P3 |
| `terminateThreads` | `HandleTerminateThreads` | ✅ | n/a (single thread) | P3 |
| `modules` | `HandleModules` | ✅ | n/a (stub) | P3 |
| `loadedSources` | `HandleLoadedSources` | ✅ | n/a (stub) | P3 |
| `source` | `HandleSource` | ✅ | n/a (stub) | P3 |
| `exceptionInfo` | `HandleExceptionInfo` | ✅ | ❌ — does it return the right reason after an illegal opcode? Untested. | **P1** |

### Custom RetroCore commands (2)

| Command | Handler | Wire | Behavioral | Status |
|---|---|---|---|---|
| `setCpuTracing` | `HandleSetCpuTracing` | ⚠️ | ❌ — does enabling tracing actually emit trace events? | P2 |
| `getCpuTraceRing` | `HandleGetCpuTraceRing` | ⚠️ | ❌ — does the ring buffer return recent events? | P2 |

---

## Priority order — what to write next

### P0 — fix the recently-broken stuff + adjacent (this session if possible)

1. `Cpu8080DapStepInBehaviorTests` — `stepIn` must advance PC by the instruction's byte length. Send program, `stepIn`, assert PC=3 (LXI SP was 3 bytes), `stepIn` again, assert PC=6 (CALL was 3 bytes), etc.
2. `Cpu8080DapNextBehaviorTests` — same for `next`. Today both call `Run(1)` so the test is identical, but the test file/name lets us refine step-over later (treating CALL as atomic).
3. `Cpu8080DapStepBackRejectionTests` — `stepBack` and `reverseContinue` must return `success: false` with a clear message. Pin the rejection contract.
4. `Cpu8080DapGotoBehaviorTests` — `goto` should set PC to the requested address. Send `goto $0010`, assert PC moves to $0010.
5. `Cpu8080DapSetVariableBehaviorTests` — `setVariable(A, 0x42)` must actually change register A. Read back via `variables`; assert.
6. `Cpu8080DapRestartBehaviorTests` — `restart` must reset CPU state (PC=0 for 8080), clear tracker, clear one-shot BPs.

### P1 — handlers with no behavioral test + likely future bugs

7. `Cpu8080DapFunctionBreakpointBehaviorTests` — set BP at "MAIN", run, assert stopped at the symbol's address.
8. `Cpu8080DapDataBreakpointBehaviorTests` (where supported) — set watchpoint on $FFFD, run program that STAs there, assert stopped.
9. `Cpu8080DapExceptionFilterBehaviorTests` — enable the `cpu` filter, execute illegal opcode, assert stopped with right reason.
10. `Cpu8080DapDisconnectBehaviorTests` — disconnect, assert host stays alive + transports close cleanly.
11. `Cpu8080DapTerminateBehaviorTests` — terminate, assert CPU halts.
12. `Cpu8080DapLaunchRejectionTests` — `launch` with a program path must return `success: false` (RetroCore doesn't load files via DAP). Pin the limit.
13. `Cpu8080DapExceptionInfoBehaviorTests` — illegal opcode → `exceptionInfo` returns the right description.

### P2 — tighter behavioral assertions on commands that have partial coverage

14. Continue+Pause race — `continue` then immediately `pause`, assert PC advanced at least 1 instruction.
15. `configurationDone` state transition.
16. `dataBreakpointInfo` returned id must work with `setDataBreakpoints`.
17. `breakpointLocations` returns valid lines for known source addresses.
18. `evaluate` for arithmetic and memory dereference expressions.
19. `writeMemory` followed by `readMemory` round-trip.
20. `setCpuTracing` + `getCpuTraceRing` produce trace events.

### P3 — stubs that need explicit "not supported" tests

21. `setBreakpoints` (source) — empty success for now; test pins that.
22. `setExpression` — stub.
23. `completions` — stub.
24. `modules` / `loadedSources` / `source` — empty stubs.
25. `symbolList` — empty when no provider; populated correctly when one is loaded.

---

## Cross-CPU rollout

The plan above lists 8080. Each behavioral test needs to be replicated on Z80, 6502, 6809 — because each CPU has its own instruction lengths, register layouts, and reset semantics that the handler must respect.

Order:
1. Implement all P0 tests on 8080. Get them green.
2. Port P0 tests to Z80, 6502, 6809 (mostly mechanical — change opcodes, addresses).
3. P1 tests on 8080. Port if/when patterns stabilize.
4. P2/P3 on 8080 only initially.

---

## Test file naming convention

`Cpu{CPU}Dap{Concept}BehaviorTests.cs` for the new behavior-focused tests.
`Cpu{CPU}Dap{Concept}Tests.cs` is the existing tracker/integration suite.

The naming makes the gap explicit: an existing fixture without a `Behavior` companion has wire-level coverage but no behavioral assertion. Hunt these down systematically.

---

## What "behavioral" means — definition

A behavioral test for DAP command `X` must:

1. Set up some observable state in the machine (PC, registers, memory, BP table, tracker).
2. Send the DAP request via the in-process `DapClient` (or directly via `session.HandleRequest`).
3. Assert the response shape (wire contract).
4. **Assert the observable state changed in the way the request promised.** PC moved. Register updated. Memory changed. BP installed. Tracker frame popped. Etc.

If step 4 isn't there, it's a wire test, not a behavioral test, and it WILL miss handler bugs.

---

## Coverage tracking

Add to the existing `DOCS/DAP_Integration_Improvement_Plan.md` (or rename — this plan is now the authoritative one). Each completed test ticks a row in §"Inventory of DAP commands the server handles". Re-grep that table monthly to find gaps as new commands ship.

---

## Lessons learned (record in CLAUDE.md or similar)

> When writing a test for a DAP handler, ask: "if the handler is a complete no-op that only fills out the response, does my test still pass?" If yes, the test is wire-only. Add an assertion against the machine's observable state.

---

## Spec-authority cross-reference

This table is the canonical source for what each behavioral test must assert. Pulled from <https://microsoft.github.io/debug-adapter-protocol/specification>. **Whenever the RetroCore server's behavior disagrees with the column "Spec contract", the server is wrong** — the spec wins.

### Lifecycle

| Command | Spec args | Spec response body | Spec events | Spec contract |
|---|---|---|---|---|
| `initialize` | `adapterID` + client capabilities | `Capabilities` | none | MUST be first request; no other messages until response |
| `launch` | `noDebug?`, `__restart?` | empty ack | **`initialized` THEN `stopped`** | Spawns/loads debuggee |
| `attach` | `__restart?` | empty ack | **`initialized` THEN `stopped`** | Attaches; disconnect does NOT terminate by default |
| `configurationDone` | none | empty ack | none | Marks end of config — adapter may release CPU here |
| `disconnect` | `restart?`, `terminateDebuggee?`, `suspendDebuggee?` | empty ack | none | If launched, terminates debuggee; if attached, leaves it (unless `terminateDebuggee:true`) |
| `terminate` | `restart?` | empty ack | none | Graceful shutdown request (not guaranteed) |
| `restart` | optional | empty ack | none | Requires `supportsRestartRequest` cap |
| `cancel` | `requestId?`, `progressId?` | empty ack | none | **Cancelled request MUST still send response with `message: "cancelled"`** |

### Execution control — every step command MUST emit a stopped event

| Command | Spec args | Spec response | Spec events | Spec contract |
|---|---|---|---|---|
| `continue` | `threadId`, `singleThread?` | `{allThreadsContinued?}` | none | — |
| `pause` | `threadId` | empty ack | **`stopped` with `reason: pause`** | Suspends thread |
| `next` | `threadId`, `granularity?`, `singleThread?` | empty ack | **`stopped` with `reason: step`** | Executes one step at granularity |
| `stepIn` | `threadId`, `targetId?`, `granularity?`, `singleThread?` | empty ack | **`stopped` with `reason: step`** | Falls back to `next` if no callee |
| `stepOut` | `threadId`, `granularity?`, `singleThread?` | empty ack | **`stopped` with `reason: step`** | — |
| `stepBack` | `threadId`, `granularity?`, `singleThread?` | empty ack | **`stopped` with `reason: step`** | Requires `supportsStepBack` |
| `reverseContinue` | `threadId`, `singleThread?` | `{allThreadsContinued?}` | none | Requires `supportsStepBack` |
| `goto` | `threadId`, `targetId` | empty ack | **`stopped` with `reason: goto`** (not step!) | Skips between current and target |
| `restartFrame` | `frameId` | empty ack | **`stopped` with `reason: restart`** | Requires `supportsRestartFrame` |

### Breakpoints

| Command | Spec args | Spec response | Spec events | Spec contract |
|---|---|---|---|---|
| `setBreakpoints` | `source`, `breakpoints?`/`lines?` | `Breakpoint[]` | none (but `breakpoint` event when a previously verified BP changes status) | **Clears previous BPs; response order matches input** |
| `setFunctionBreakpoints` | `breakpoints[]` | `Breakpoint[]` | same | Requires `supportsFunctionBreakpoints` |
| `setInstructionBreakpoints` | `breakpoints[]` | `Breakpoint[]` | same | Requires `supportsInstructionBreakpoints` |
| `setDataBreakpoints` | `breakpoints[]` | `Breakpoint[]` | same | Requires `supportsDataBreakpoints` |
| `setExceptionBreakpoints` | `filters`, `filterOptions?`, `exceptionOptions?` | `breakpoints?` | none (but `stopped` when exception fires) | — |
| `dataBreakpointInfo` | `name`, `variablesReference?`, … | `{dataId, description, accessTypes?, canPersist?}` | none | Pair-precondition for `setDataBreakpoints` |
| `breakpointLocations` | `source`, `line`, … | `BreakpointLocation[]` | none | — |

### Inspection

| Command | Spec args | Spec response | Spec events | Spec contract |
|---|---|---|---|---|
| `threads` | none | `Thread[]` | none | — |
| `stackTrace` | `threadId`, `startFrame?`, `levels?`, `format?` | `StackFrame[]`, `totalFrames?` | none | **Supports paging** via startFrame+levels |
| `scopes` | `frameId` | `Scope[]` | none | — |
| `variables` | `variablesReference`, `filter?`, `start?`, `count?` | `Variable[]` | none | **Supports paging** via start+count |
| `setVariable` | `variablesReference`, `name`, `value`, `format?` | `{value, type?, variablesReference?, counts, memoryReference?}` | none | Requires `supportsSetVariable` cap |
| `evaluate` | `expression`, `frameId?`, `context?`, `format?` | `{result, type?, variablesReference, counts, memoryReference?}` | none | Multiple `context` values supported |
| `readMemory` | `memoryReference`, `offset?`, `count` | `{address, data, unreadableBytes?}` | none | `data` is **base64**-encoded |
| `writeMemory` | `memoryReference`, `offset?`, `data`, `allowPartial?` | `{bytesWritten?}` | **`memory` event** | `data` is **base64**; server MUST emit memory event |
| `disassemble` | `memoryReference`, `offset?`, `instructionOffset?`, `instructionCount`, `resolveSymbols?` | `DisassembledInstruction[]` | none | Requires `supportsDisassembleRequest` |

### Targets / completions

| Command | Spec args | Spec response | Spec events | Spec contract |
|---|---|---|---|---|
| `stepInTargets` | `frameId` | `StepInTarget[]` | none | Requires `supportsStepInTargetsRequest` |
| `gotoTargets` | `source`, `line`, `column?` | `GotoTarget[]` | none | Requires `supportsGotoTargetsRequest` |
| `setExpression` | `expression`, `value`, `frameId?`, `format?` | same shape as `setVariable` | none | Requires `supportsSetExpression` |

### Modules / sources / info

| Command | Spec args | Spec response | Spec events | Spec contract |
|---|---|---|---|---|
| `modules` | `startModule?`, `moduleCount?` | `{modules[], totalModules?}` | none | Requires `supportsModulesRequest` |
| `loadedSources` | none | `Source[]` | none | Requires `supportsLoadedSourcesRequest` |
| `source` | `sourceReference`, `source?` | `{content, mimeType?}` | none | — |
| `exceptionInfo` | `threadId` | `{exceptionId, breakMode, description?, details?}` | none | Requires `supportsExceptionInfoRequest` |

---

## Spec-compliance gaps in the current RetroCore server (audit)

Now cross-referencing the spec against what we actually do:

### Definite spec violations

| Item | Current behavior | Spec requires | Status |
|---|---|---|---|
| `attach` does NOT explicitly emit `initialized` before the first `stopped` event | Implicit / unclear | `initialized` THEN `stopped` ordering required | **P0 audit** — verify the existing flow matches |
| `writeMemory` does NOT emit `memory` event | No event emitted | `memory` event REQUIRED | **P0** — add event emission to `HandleWriteMemory` |
| `goto` likely emits `reason: step` (we route through `HandleStep`) | Wrong reason | MUST be `reason: goto` | **P0** — confirmed by reading `HandleGoto`; needs its own emission with `reason: goto` |
| `restartFrame` should emit `reason: restart` if it ever does anything | Stubbed | If supported, MUST emit `reason: restart` | OK while stubbed; pin the rejection |
| `next`/`stepIn` (Bug B today) didn't advance PC | Now fixed — runs `Run(1)` | step semantics REQUIRED | **P0 done today** |
| `disassemble` (Bug A today) returned 1 entry per byte | Now fixed | `DisassembledInstruction[]` advancing by instruction length | **P0 done today** |
| `cancel` for an in-flight request | Untested | MUST send response with `message: "cancelled"` | **P1** |

### Capability flags must match real behavior

| Capability declared | What we actually support | Spec contract |
|---|---|---|
| `supportsSetVariable` (currently **false** per smoke test) | Untested behavioral path | Must be true ONLY if `setVariable` actually mutates state |
| `supportsRestartRequest: true` | Untested whether restart resets CPU | Must reset CPU if true |
| `supportsTerminateRequest: true` | Untested whether terminate halts CPU | Must halt if true |
| `supportsStepBack: false` | We now explicitly reject ✅ | Correct |
| `supportsGotoTargetsRequest: false` | We have `HandleGotoTargets` | If false, IDE won't send `gotoTargets` — but `goto` itself is independent |
| `supportsRestartFrame: false` | Stubbed | Correct (not implemented) |
| `supportsSetExpression: false` | Stubbed | Correct |

The capabilities response is a CONTRACT — declaring a feature MUST mean the implementation honors the spec for it. The audit above flags two declared-true capabilities (`supportsSetVariable` shows as false in smoke output but the spec is set — needs verification; `supportsRestartRequest`) that need behavioral tests.

### Required-event audit (must be emitted somewhere)

| Event | When required by spec | Currently emitted? | Status |
|---|---|---|---|
| `initialized` | After `initialize` response, before further requests | Yes (verify ordering) | Verify with test |
| `stopped` (reason: entry) | After `launch`/`attach` if program paused at entry | Yes (`--wait`) | Verify reason |
| `stopped` (reason: breakpoint) | When a BP fires | Yes | OK |
| `stopped` (reason: step) | After `next`/`stepIn`/`stepOut`/`stepBack` | Yes | OK |
| `stopped` (reason: pause) | After `pause` | Yes | OK |
| `stopped` (reason: goto) | After `goto` | **NO** — we emit `reason: step` (bug) | **P0** |
| `stopped` (reason: restart) | After `restartFrame` if supported | Stubbed | OK |
| `stopped` (reason: exception) | When exception filter matches | Untested | **P1** |
| `continued` | After `continue` | Unknown — verify | **P1** |
| `terminated` | After `terminate` / `disconnect`(terminateDebuggee:true) | Unknown | **P1** |
| `exited` | When debuggee process exits | n/a (CPU doesn't exit on its own) | — |
| `thread` (started/exited) | When a thread is created/destroyed | n/a (single thread) | — |
| `output` | Console / stderr / telemetry messages | Yes (for tracer + diagnostics) | OK |
| `breakpoint` | When BP is added/removed/changed | Untested | **P2** |
| `memory` | After `writeMemory` | **NO** — bug | **P0** |
| `module` | When a module loads/unloads | n/a | — |
| `loadedSource` | When source visibility changes | n/a | — |
| `process` | When debuggee process info is available | Untested | P3 |
| `capabilities` | When capabilities change mid-session | n/a | — |
| `invalidated` | When debugger state invalidates client cache (e.g., after step) | Untested — important for IDE refresh | **P1** |

---

## Revised priority order — spec-driven

Three brand-new bugs surface from this audit:

1. **`goto` emits wrong stopped reason** (`step` instead of `goto`) — P0.
2. **`writeMemory` does not emit the `memory` event** — P0.
3. **`attach` / `launch` event ordering** (`initialized` before `stopped`) — P0 to verify.

Add to the P0 list:

- `Cpu8080DapGotoEventTests` — `goto` must emit `stopped` with `reason: goto`, NOT `step`. AND PC must move.
- `Cpu8080DapWriteMemoryEventTests` — `writeMemory` must emit `memory` event with the right `memoryReference` + `count`.
- `Cpu8080DapAttachEventOrderingTests` — `initialized` event MUST arrive before the first `stopped` event after `attach`.

The plan in §"Priority order" already covers the rest. This spec-authority section adds the missing items that wire-only inspection missed.

---

## How to use this document when writing a test

For each DAP command:

1. Look up the row in **§"Spec-authority cross-reference"** above.
2. Build the request with the exact argument shape.
3. Send via `DapClient` (the in-process transport for unit tests, TCP for integration).
4. Assert the **response body** matches the spec.
5. Assert every **spec-required event** is emitted in the right order.
6. Assert the **behavioral contract** — the observable machine state changed in the way the spec says it must.

If steps 4-6 aren't all present, the test is wire-only and a handler that returns a hollow success will pass it. That's exactly how today's two bugs shipped.


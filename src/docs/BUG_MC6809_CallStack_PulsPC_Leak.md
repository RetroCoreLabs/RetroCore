# BUG: MC6809 call-stack tracker leaks on `PULS …,PC` → DAP `stackTrace` runs away

- **Component:** `RetroCore.CPU.MC6809`
- **Severity:** High (debugger-facing). Not a CPU-correctness bug — execution is correct; the *call-stack tracking* used by the debugger is wrong for all 6809 code.
- **Found:** 2026-06-14, while DAP-debugging a NitrOS-9 boot on the Dragon 64.
- **Reporter:** WD179X / Dragon work.

## Symptom

With a debugger attached (DAP) to a running 6809 machine, requesting a **stack trace**
returns a runaway result. On the Dragon 64 booting NitrOS-9, a single
`stackTrace` request produced **531,220 frames (~9.8 MB / 9,854,350 chars)** — far
more than the 64 KB address space could contain as real frames. The DAP client
truncates/limits the response, and any call-stack-based feature (frame list,
symbol-annotated frames) is meaningless.

```
debug_pause → debug_stack_trace
Error: result (9,854,350 characters across 531,220 lines) exceeds maximum allowed tokens.
```

## Root cause (confirmed)

The call stack is *tracked* (not unwound from memory): concrete CPUs call
`ICallStackTracker.OnCall` from CALL-like handlers and `OnReturn` from RET-like
handlers (`CpuBase.CallStack`).

On the MC6809:

- **`OnCall` is fired** for: `JSR`, `BSR`, `LBSR`
  (`MC6809Instructionset.Misc.cs` / `MC6809Instructionset.Branch.cs`), and
  `SWI`/`SWI2`/`SWI3` + hardware interrupts (`CpuMC6809.Interrupts.cs`).
- **`OnReturn` is fired** for **only `RTS` and `RTI`**
  (`MC6809Instructionset.Misc.cs:137,146`).

But the dominant 6809 / OS-9 subroutine-return idiom is **`PULS …,PC`** — a
subroutine entered with `PSHS a,b,x` returns with `PULS a,b,x,PC` (pulling the
caller's return address into PC). The implementation pulls PC but does **not**
notify the tracker:

`src/CPU/RetroCore.CPU.MC6809/src/MC6809Instructionset.Index.cs`, `DoPull()`:

```csharp
if (BitTest(selector, 7))
    _regs.State.PC = StackPullWord(stack);   // <-- a RETURN, but no CallStack.OnReturn(...)
```

So every subroutine that returns via `PULS …,PC` leaves its matching `OnCall`
frame un-popped. Over a long run (a boot executes thousands of such returns) the
tracked call stack grows without bound → `stackTrace` emits hundreds of
thousands of frames.

NitrOS-9 and the Dragon BASIC ROM use `PULS …,PC` pervasively, which is why the
Dragon 64 boot makes it so visible — but the leak applies to **any** 6809 code
(CoCo, Tiki-100, generic 6809), so all 6809 DAP call-stack output is affected.

## Suggested fix

In `DoPull()`, when pulling PC **from the system stack**, notify the tracker so it
mirrors `RTS`/`RTI`:

```csharp
if (BitTest(selector, 7))
{
    _regs.State.PC = StackPullWord(stack);
    if (stack == Stack.SystemStack)
        _cpu.CallStack?.OnReturn(_regs.State.PC);
}
```

Notes:
- Gate on `Stack.SystemStack` — `PULU …,PC` (user stack) is legal but is not the
  subroutine-return path; mirror only the system-stack case to match `RTS`/`RTI`.
- `ICallStackTracker` implementations are expected to no-op an `OnReturn` that
  underflows (a `PULS PC` that doesn't correspond to a tracked call), so this is
  safe even when PC is pulled without a matching push.

## Status / verification (2026-06-14)

Fix applied to `DoPull()` (notify `OnReturn` on `PULS …,PC` from the system
stack) + regression tests added (`Cpu6809DapPulsPcReturnTests`). Measured on the
Dragon-64 NitrOS-9 boot, paused at the same point:

| | stackTrace frames |
|---|---|
| before fix | **531,220** |
| after `PULS …,PC` fix | **7,172** (74× fewer) |

So `PULS …,PC` was the dominant leak. A **residual** ~7K-frame accumulation
remains — root cause is interrupt handlers that unwind by **dropping the stack
frame manually** (`leas R$Size,s` + fall-through / `rts`) instead of `RTI`. The
canonical example is `boot_d64`'s `NMIService` (NitrOS-9 d64): the WD2797
end-of-read NMI pushes a tracker frame (interrupt `OnCall`), and the handler
returns by `leas`-ing the saved registers off and continuing — there is no `RTI`,
so the interrupt frame is never popped. A push/pop tracker fundamentally cannot
balance this without modelling SP movement, so it needs the defensive cap below
(and/or a heuristic: on `OnReturn`/`leas`, pop any frames whose saved SP is now
below the live S).

## Secondary hardening (DAP server, separate from the CPU fix) — DONE

`Dap.Server`'s `stackTrace` handler now **caps** the frames it serialises at
`MaxStackFrames = 256` and honours the request's `startFrame` / `levels` window,
reporting the honest `TotalFrames` so a client can still page. File:
`src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`
(`HandleStackTrace`).

Live result on the Dragon-64 boot, paused at the same point:

| | `stackTrace` response |
|---|---|
| before any fix | 531,220 frames (9.8 MB, client overrun) |
| after `PULS …,PC` fix | 7,172 frames (131 KB, still overruns) |
| after frame cap | **256 frames, single readable response** |

The capped trace is now diagnostic: it shows a repeating ~67-frame block with
`$FCDE` (boot_d64) repeated ~50× per block — i.e. the per-sector NMI read leak
(`NMIService` unwinds with `leas`+fall-through instead of `RTI`). Fixing that
residual would need the tracker to pop frames whose saved S is below the live S
on a `leas`/return (or modelling the interrupt frame drop); the cap makes the
tool usable in the meantime.

## Suggested regression test

In `CPU.MC6809/tests` (DAP-integration style): execute `JSR sub` where `sub` does
`PSHS A,B` … `PULS A,B,PC`, attach an `ICallStackTracker`, and assert the tracked
depth returns to its pre-call value (currently it stays +1 per call). Add a
nested-`PULS PC` case to confirm it doesn't accumulate.

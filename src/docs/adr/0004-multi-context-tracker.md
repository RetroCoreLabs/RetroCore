# ADR 0004 — Multi-context call-stack tracker (frame ownership)

**Status:** Proposed.
**Date:** 2026-05-22.
**Context:** ChatGPT round-5 critique on the DAP integration report: the current
`CallStackTracker` is fundamentally linear — it assumes one global call stream
owned by one CPU thread. That assumption holds for the simple machines we
ship today (Apple I, Dragon 32, CP/M-80, Generic*Machine test rigs) but
breaks the moment we touch any of these targets:

- **ND-100** with PIL levels (16 nested privilege contexts, each with its own
  link register and call chain).
- **Sun-3/3x/4** SunOS with supervisor/user stack split and kernel preemption.
- **Mac IIci** A-trap dispatch + nested deferred-task queue.
- **Any future SMP target** (RISC-V SMP, MC88110 dual-core variants).
- **Coroutine-heavy guests** (Forth's two-stack model, Lisp continuations).

When one of these targets attaches a debugger, the current tracker either
silently merges multiple call streams into a meaningless interleave or — worse —
drops frames at every context switch.

## Context

The pure-tracker contract from ADR 0001 records `OnCall(callerPc, targetPc,
returnPc)` and `OnReturn(toPc)` per CPU. There is exactly one tracker
attached to `CpuBase.CallStack`. Three concrete problems follow:

1. **Context switch on the same CPU.** ND-100 raises PIL 7 to service a
   clock interrupt; the user-mode call chain (PIL 0) is replaced by the
   handler's chain (PIL 7); when the handler `IRET`s, the PIL 0 chain
   resumes where it left off. The current tracker either (a) pops the
   user-mode frames when the handler pushes its own, or (b) renders both
   streams concatenated as if the handler called the user code.

2. **Supervisor vs user stack split.** 68K supervisor mode reads SSP, user
   mode reads USP. A trap pushes the user-mode return PC onto SSP, the
   handler runs on SSP, returns via RTE which pops back to USP. The single
   tracker has no way to express that the active stack switched.

3. **Cross-CPU traces (future SMP).** Two CPUs executing concurrently each
   own a call chain; the DAP `threads` request returns two threads; each
   needs its own tracker.

## Decision (proposed)

Introduce a **context-tagged tracker** with an opaque `ContextId` discriminator
on every `OnCall` / `OnReturn` / `GetFrames` operation. Concrete shape:

```csharp
public interface IMultiContextCallStackTracker : ICallStackTracker
{
    // Existing single-context API is preserved by treating it as ContextId.Default.

    void OnCall(ContextId context, uint callerPc, uint targetPc, uint returnPc);
    void OnReturn(ContextId context, uint toPc);
    IReadOnlyList<uint> GetFrames(ContextId context);
    uint? GetStepOutTarget(ContextId context);

    // Lifecycle: contexts come and go (PIL transitions, thread spawn/exit).
    void EnterContext(ContextId context, ContextDescriptor descriptor);
    void ExitContext(ContextId context);

    IReadOnlyList<ContextId> ActiveContexts { get; }
}

public readonly record struct ContextId(uint Value)
{
    public static readonly ContextId Default = new(0);
}

public readonly record struct ContextDescriptor(
    string Name,                // "PIL 7 — clock", "supervisor", "thread 3"
    string Category,            // "interrupt", "kernel", "user-thread", "coroutine"
    uint? StackPointerHint,     // helpful for the debugger UI; not authoritative
    uint? ThreadIdForDap);      // populates DAP thread.id
```

### Wiring rules (proposed)

- **CPU side:** every concrete CPU's CALL/RET/IRQ handler decides what
  `ContextId` to pass. For single-context CPUs (8080/Z80/6502/6809) the helper
  `CpuBase.CurrentContext` returns `ContextId.Default` always — zero overhead.
  For multi-context CPUs (ND-100, 68K-with-supervisor, ARM EL0/EL1):
  ```csharp
  ContextId ctx = _regs.PIL == 0 ? ContextId.Default : new ContextId((uint)_regs.PIL);
  CallStack?.OnCall(ctx, callerPc, targetPc, returnPc);
  ```
  - PIL transitions emit `EnterContext` / `ExitContext` from the
    interrupt-service entry / RTE handler.

- **DAP server side:** `HandleThreads` enumerates `ActiveContexts` and
  emits one DAP thread per context; `HandleStackTrace(threadId)` maps back
  to `ContextId` via `ContextDescriptor.ThreadIdForDap`.

- **Default tracker (single-context):** `CallStackTracker` continues to
  exist as today; it implements `IMultiContextCallStackTracker` by ignoring
  the `ContextId` argument and treating everything as Default. No churn
  for 8080/Z80/6502/6809.

### Non-decision

- **SMP coordination.** This ADR does NOT say how two CPU instances share
  a `MachineBase`. Each CPU owns its own tracker; the machine aggregates
  them at the DAP layer. SMP is a separate concern (machine architecture,
  not tracker architecture).

- **Stack-walking unwinder.** The hybrid-mode unwinder from ADR 0001 is
  still deferred. Multi-context is orthogonal — it discriminates *between*
  call streams; the unwinder reconstructs *one* call stream from silicon.
  Both can land in either order.

- **Persistence across detach.** ADR 0002 + the attach/detach tests already
  say the tracker survives session lifecycle. Multi-context inherits this.

## Consequences

- **API surface widens.** `ICallStackTracker` grows context-aware overloads.
  Old single-context callers compile as-is via Default. Migration cost is
  zero for existing CPUs; the new overloads are opt-in for multi-context
  CPUs.

- **DAP `threads` becomes meaningful.** Today every machine reports a
  single thread (id=1, name="CPU"). With multi-context, ND-100 reports 16
  threads (one per PIL); 68K with supervisor active reports 2 ("user",
  "supervisor"). VS Code's call-stack panel renders each separately —
  which is exactly what the user expects when they hit a breakpoint inside
  a PIL 7 handler.

- **Test fixtures need a multi-context variant.** When the first
  multi-context CPU lands (likely ND-100), the DAP test suite gains a
  fixture that asserts: a CALL on PIL 0, an interrupt to PIL 7, the PIL 7
  handler's CALL chain doesn't interleave with PIL 0's, and after IRET
  the PIL 0 chain resumes intact.

- **Memory cost.** One `Dictionary<ContextId, List<CallStackFrame>>`
  replaces one `List<CallStackFrame>`. For Default-only callers the dict
  holds one entry — negligible. For ND-100 the dict holds ≤16 entries
  (one per PIL); each entry's list is typically ≤4 frames deep — also
  negligible.

## Migration plan (when the time comes)

1. Add `IMultiContextCallStackTracker` to `Debugger.Abstractions` extending `ICallStackTracker`.
2. Extend `CallStackTracker` to implement it with single-context delegation.
3. Add `CpuBase.CurrentContext { get; }` returning `ContextId.Default` by default; overridable by multi-context CPUs.
4. Add the context-aware overloads to the CPU CALL/RET hooks (`CallStack?.OnCall(CurrentContext, ...)`). Existing single-arg `OnCall` becomes a `Default` shim.
5. Extend `DapDebugSession.HandleThreads` and `HandleStackTrace` to consume the context list.
6. First consumer: ND-100. Write the multi-context fixture for ND-100 DAP integration.
7. Backfill 68K when supervisor/user stack split DAP becomes a priority.

## Open questions

1. **Context discrimination granularity.** PIL is obvious for ND-100; for
   68K we likely want one context per stack (USP/SSP/ISP/MSP). For threads
   on a future kernel-aware DAP, one context per task. What's the policy?
2. **DAP thread.id stability.** If a PIL 7 handler fires twice, do we emit
   the same thread.id both times (collapsing history) or a new one each
   time (preserving history)? Recommend the former for UX; document as a
   policy.
3. **Cross-context step-out target.** What happens when the user clicks
   "Step out" from a frame in a context that's no longer active? Today
   the question doesn't arise. Recommend a one-shot BP at the parent
   context's resume point; details TBD.

## References

- `ADR 0001` — pure-tracker source of truth (single-context).
- `ADR 0002` — Frame quadruple contract (per-frame — applies within a context).
- `ADR 0003` — corruption robustness (per-context).
- ChatGPT round-5 review (2026-05-22), item #1 "tracker is still fundamentally linear".

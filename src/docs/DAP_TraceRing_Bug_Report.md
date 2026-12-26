> **RESOLVED — 2026-06-08.** Fixed as CPU-agnostic infrastructure, not per-machine.
> Root cause was deeper than first written: `MachineBase.AttachDebugger` bound the DAP
> session itself as `Cpu.Tracer` (a stub `ICpuTracer` that formats nothing), so the ring
> never recorded even though a tracer was non-null.
>
> What landed:
> - `CpuBase.CreateDisassemblyTracer()` returns a single shared `GenericDisassemblyTracer`
>   (CPU.Base) — **no per-CPU tracer class**. It formats `PC : disassembly | regs` using
>   `DebuggerDisassembler` + `CpuRegisters.GetRegisterInfo()`, dumping only registers marked
>   `[Register(ShowInTrace=true, TraceOrder=N)]`. New `RegisterDetail.ShowInTrace/TraceOrder`.
> - DAP `setCpuTracing` now binds the tracer on enable (wiring symbol resolvers) and clears
>   it on disable (zero-cost hot path). The session no longer implements `ICpuTracer`; it
>   subscribes to the new unified `CpuBase.OnTraceLine` event and forwards lines as `output`
>   events.
> - Every CPU brought to one standard: registers tagged for trace; `AccountInstruction`
>   added where missing (MC68K, SPARC, PowerPC); `DebuggerDisassembler` exposed as
>   `<Cpu>Disassembler : DisassemblerBase` for SPARC + PowerPC (static formatters retired
>   from the trace/debug surface); trace hook added to x86 + PowerPC; legacy per-CPU
>   `IsTracing`/`OnTraceLine` trace paths on SPARC + PowerPC deleted and their tests migrated
>   to the unified API.
> - End-to-end DAP regression tests added (`CpuTracingHandlerTests`): enabling tracing binds
>   the tracer and the ring records without manual wiring; disabling clears the tracer.
> - Porting skills updated (`retrocore-cpu-dap-validation` §1.4, `retrocore-cpu-porting`
>   Phases 2/9) so new CPU ports get this for free.

# Bug report — DAP CPU trace ring never records (all production CPUs)

**To:** DAP debugger / CPU.Base maintainers
**From:** Mac IIci porting work
**Date:** 2026-06-08
**Severity:** High — the documented "reverse-execution substitute" is non-functional on every production machine.
**Scope:** CPU-agnostic. Reproduced on MC68030 (Mac IIci); root cause is shared infrastructure, so it affects **all** CPUs driven through the DAP server, not just 68K.

---

## Symptom

With a machine attached and running through the host (`retrocore-cli --dap --mcp --machine <id>`),
enabling the trace ring and reading it back always returns an empty ring with
`totalInstructionsExecuted: 0`, even though the CPU has clearly executed millions of
instructions (PC advances normally).

Reproduced identically through all three entry points (they all funnel to the same
DAP `setCpuTracing` / `getCpuTraceRing` handlers):

- MCP tool `debug_set_cpu_tracing(enabled=true, ring_capacity=8192)` then `debug_get_cpu_trace_ring`
- CLI `trace.on --ring 8192` … `trace`
- DAP `setCpuTracing` … `getCpuTraceRing`

`getCpuTraceRing` response: `{ ringCapacity: 8192, totalInstructionsExecuted: 0, entries: [] }`.

It also fails when **single-stepping** (`stepIn`), so it is not a "bulk Run() bypasses the
tracer" problem — the ring is simply never written.

---

## Root cause #1 — no `Tracer` is ever bound (affects ALL CPUs)

The ring buffer is a **sink**, but writing to it is gated on a non-null `Tracer`:

- `CpuBase.TraceActive => Tracer != null && TracingEnabled;`
  — `RetroCore.CPU.Base/src/CpuBase.cs:186`
- Concrete CPUs read `TraceActive` and skip all trace work when it is false
  (e.g. `MC68KCpu.cs:360` `bool trace = TraceActive;`).
- `CpuBase.TraceInstruction(...)` early-returns when `Tracer == null`, and the ring write
  (`EmitTraceLine`) lives **inside** `TraceInstruction`:
  — `CpuBase.cs:611-612` (`if (t == null || !TracingEnabled) return;`)
  — ring write at `CpuBase.cs:646-665`.

The DAP handler that turns tracing on sets `TracingEnabled` and allocates the ring but
**never assigns `Tracer`**:

- `DapDebugSession.HandleSetCpuTracing` — `RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs:1840-1854`
  sets `m.Cpu.TracingEnabled`, calls `m.Cpu.EnableTraceRingBuffer(cap)`, sets `m.Cpu.TracePcFilter`
  — but there is no `m.Cpu.Tracer = …`.

Result: `Tracer == null` → `TraceActive == false` → the CPU never calls `TraceInstruction`
→ the ring (though allocated) is never written.

### Compounding: there is no production tracer to bind

`DisassemblyTracer` (`CPU.Base/src/DisassemblyTracer.cs`) is **abstract**; each CPU is
expected to ship a concrete subclass that formats its register set + disassembly.
**No production subclass exists for any CPU** — the only subclasses in the tree are
test-only:

- `CpuTracerTests.PcDiffDisassemblyTracer`
- SPARC `TraceTests.CapturingTracer`

`DapDebugSession` itself implements `ICpuTracer` (`DapDebugSession.cs:2240`) but its `Trace`
is an explicit stub: it reads the `output` StringBuilder and emits it as an `output` event,
**without formatting anything into it** — so binding the session as the tracer would still
produce empty lines (and an empty ring).

So even if `HandleSetCpuTracing` tried `m.Cpu.Tracer = this`, nothing useful would be
recorded.

---

## Root cause #2 — MC68K never increments the instruction counter (MC68K-specific)

`CpuBase.AccountInstruction(int)` increments `TotalInstructionsExecuted` + `TotalCycles`
(`CpuBase.cs:396-400`) and is documented as "Concrete CPUs call this from their (non-virtual)
ExecuteOne after dispatch."

- Intel 8080 calls it correctly: `Cpu8080.cs:245` `AccountInstruction(actualCycles);`
- **MC68K never calls it** — `grep AccountInstruction` over
  `CPU.MC68K/src` returns nothing.

So even after #1 is fixed, `TotalInstructionsExecuted` (and `TotalCycles`) will read 0 on
MC68030/68K machines (Mac IIci, Sun-3, Sun-3x). Worth auditing every CPU for the same
omission (8080 is the only one confirmed correct here).

---

## Proposed fix

1. **Tracer factory on `CpuBase`** (CPU-agnostic):
   add `public virtual DisassemblyTracer? CreateDisassemblyTracer() => null;`
   Each concrete CPU overrides it to return its architecture-specific subclass.

2. **Ship a concrete `DisassemblyTracer` per CPU** (start with the ones that have a working
   `DebuggerDisassembler` — 8080/Z80/6502/6809/MC68K all do). `FormatAfter` uses the existing
   disassembler for the mnemonic + appends the register file. The MC68K disassembler is already
   wired and correct (verified — it decodes real ROM over DAP), so the 68K tracer is mostly
   register formatting.

3. **Bind in `HandleSetCpuTracing`** when enabling:
   ```csharp
   if (args.Enabled == true && m.Cpu.Tracer == null)
       m.Cpu.Tracer = m.Cpu.CreateDisassemblyTracer();
   ```
   and wire `tracer.AddressNameLookup = symbolProvider.TryResolveAddressName` so ring lines
   carry symbols. Optionally clear `Tracer` on disable.

4. **Fix #2**: have `MC68KCpu` (and any other CPU missing it) call `AccountInstruction(cycles)`
   after dispatch in `ExecuteOne`.

## Verification

After the fix, on any attached machine:
`setCpuTracing(enabled=true, ring=4096)` → step or run a few instructions →
`getCpuTraceRing` must return non-empty `entries` with formatted `text` and a non-zero
`totalInstructionsExecuted`. Add a DAP-server integration test (a tiny program + a few steps +
assert ring non-empty) so this can't silently regress — the current
`CpuTracingHandlerTests` evidently don't exercise the end-to-end ring write through a real CPU.

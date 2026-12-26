# ADR 0002 — DAP frame semantics

**Status:** Accepted.
**Date:** 2026-05-22.
**Context:** P2-4 of the DAP integration improvement plan. Anticipates ChatGPT's review of the DAP integration report which called out that the report "mixes current-PC frames, caller-site frames, and symbol-entry frames without clearly defining what a DAP frame represents".

## Context

Across the codebase we have **three** related but distinct concepts that all turn up in stack-trace surfaces:

1. **The CPU's current PC** (`cpu.CpuRegisters.PC`).
2. **A caller PC** — the PC of the CALL / JSR / RST / BSR / RTS instruction that pushed a tracker frame.
3. **A symbol entry** — what `ISymbolProvider.TryResolveAddress(pc, ...)` returns for a given PC.

A DAP `StackFrame` has several string-ish fields (`Name`, `InstructionPointerReference`, `Source.line`) that need a consistent mapping to those concepts so an IDE can render the same thing whether the frame came from the rich tracker, the DAP session's internal tracker, or (future) a memory unwinder.

## Decision

### The Frame quadruple

To avoid the cross-talk ChatGPT flagged in its round-3 review, every DAP-renderable frame is formally defined by **four** PC values. Anything we render comes from exactly one of these four — picking the wrong one is how "current-PC frames, caller-site frames, and symbol-entry frames" end up mixed.

```text
Frame {
    callSitePc:  PC of the CALL/JSR/RST/BSR/BL instruction that created
                 this frame's parent-side activation.
                   - Recorded by tracker.OnCall as `callerPc`.
                   - This is what populates Name and InstructionPointerReference
                     for frames i > 0. The IDE source-view cursor lands here.
                   - Undefined for frame 0 (it has no enclosing call site yet).

    returnPc:    PC the silicon will resume at when this frame's RET/RTS executes.
                   - Recorded by tracker.OnCall as `returnPc`.
                   - For 8080/Z80 LE: the byte AFTER the 3-byte CALL.
                   - For 6502: silicon pushes returnPc-1 onto S; the stack-memory
                     view shows pushed value, returnPc is the *logical* resume PC.
                   - For 6809/68K BE: the byte AFTER the JSR.
                   - Used by stepOut (one-shot BP at deepest frame's returnPc).
                   - NEVER populates Name; that would mislabel "where we are"
                     as "where we'll be after RET".

    currentPc:   The CPU's live PC right now.
                   - Only meaningful for frame 0 (the innermost frame).
                   - Populates Name and InstructionPointerReference for frame 0.
                   - For frames i > 0 the CPU has already moved past their
                     instructions; their callSitePc captures where execution
                     left them.

    symbolPc:    The symbol-table address whose name we render.
                   - Derived from callSitePc (frames i > 0) or currentPc (frame 0)
                     via ISymbolProvider.TryResolveAddress, which returns the
                     nearest-PRECEDING entry plus an offset.
                   - Renders as `SYMBOL` (offset = 0), `SYMBOL+0xN`, or `0xPC`
                     (no symbol resolves).
}
```

Reading the four fields tells a maintainer exactly which value to look at for any rendering decision: source-view cursor and frame label use `callSitePc` (or `currentPc` for frame 0); step-out uses `returnPc`; the symbol formatter uses `symbolPc`. Mixing them — e.g., rendering a frame's name from its `returnPc` — is precisely the bug class this ADR rules out.

### Field-by-field semantics

A DAP `StackFrame` in RetroCore's adapter has these field-by-field semantics:

### `Name`

- For **frame 0** (the innermost, currently-executing frame): the live PC's symbol-resolved label. `RenderFrameName(cpu.CpuRegisters.PC, symbols)`. Format:
  - `SYMBOL` when PC lands exactly on the symbol's start address.
  - `SYMBOL+0xN (0xPC)` when PC is inside a known function but not at the entry.
  - `0xPC` when no symbol resolves (provider not attached, or address falls before the first symbol).
- For **all other frames** (older callers): the symbol-resolved label of the **caller PC** (the PC where the call originated, recorded by `OnCall` as `callerPc`). Same format.

This means every frame's `Name` answers the question *"which function does the code at this frame's PC live in?"* — the gdb / IDE convention.

### `InstructionPointerReference`

- For **frame 0**: the hex string for `cpu.CpuRegisters.PC` — the address the CPU would execute next on resume.
- For **all other frames**: the hex string for the caller PC. This is where the IDE's source-view cursor lands when the user clicks the frame in the call stack.

### `Source.line` and the rest of source-line fields

- **Reserved.** Set when (and only when) the attached `ISymbolProvider` returns a `SourceLocation` for the frame's PC via `TryGetSourceLocation`. Today only `ViceLabelProvider` and a future stabs reader can populate it; `MutableSymbolProvider` returns `false` (no source info) and frames omit the field.

### `Id`

- Stable for the lifetime of one paused state. We use `frames.Count - 1 - i` ordering so frame 0 = innermost — matches DAP / gdb / VS Code expectations.

### Frame ordering

- **Innermost first** in every surface where a stack is rendered (DAP `stackTrace` response, `DapTestReporter.RecordStep` frames list, debugger UI). The underlying tracker stores frames shallowest-first (push order); the surface flip happens at the rendering boundary. **No two surfaces in the same report use opposite orderings** — that was a bug before P3-2 fixed the reporter.

### Caller-PC vs target-PC on tracked frames

- The frame's PC (used for `Name` resolution) is the **caller PC** — the address of the CALL/JSR instruction in the enclosing function. That gives the IDE "this frame is inside MAIN" rather than "this frame called SUB1".
- The target PC (the call destination) is available on `CallStackFrame.TargetPc` for tooling that needs it, but it is **not** what populates `Name`. P0-1 fixed `CallStackTracker.OnCall` to follow this rule.

### Caller-PC and return-PC for interrupt-induced frames

Interrupts are not CALL instructions. There is no opcode whose PC defines a `callSitePc` — silicon snapshots the current PC at the instruction boundary, pushes it, and jumps to the vector. The pushed PC IS the PC the CPU would have fetched next had the interrupt not fired.

For interrupt-induced frames, therefore:

```text
callSitePc == returnPc == (PC sampled at instruction boundary when interrupt was serviced)
```

This is consistent across every CPU we ship: 8080 TRAP, Z80 NMI / INT, 6502 IRQ / NMI / BRK, 6809 IRQ / FIRQ / NMI / SWI. A future reviewer who expects `callSitePc + InstructionSize == returnPc` (the CALL-instruction invariant) and sees them equal on an interrupt frame should not flag it as a bug — the equality is the correct semantics for asynchronous entries.

## Non-decision

Inlined frames and tail calls. DAP supports synthetic frames for inlined function bodies (`presentationHint: "inlined"` and `endLine` / `endColumn` ranges). RetroCore's symbol providers don't carry inlining info yet — `GetInlineFrames` returns empty everywhere. When a future DWARF reader exposes inlining, we extend `HandleStackTrace` to emit one DAP frame per inline level; this ADR will get an addendum at that point.

## Consequences

- **Compile-time safety:** none — these are conventions.
- **Test coverage:** the existing 23 DAP integration tests already pin every assertion against these semantics (the report shows `SUB2+0x3 (0x23)` for a PC inside SUB2 — matches Rule 1; the report shows `MAIN+0x3 (0x3)` for a frame whose CALL originated inside MAIN — matches Rule 2).
- **IDE compatibility:** an IDE that expects gdb-style "frame Name = enclosing function" gets exactly that. An IDE that expects "frame Name = next-to-execute function" — none we know of — would render slightly different labels; we accept this divergence since the gdb convention is universal.
- **Symbol-name formatting:** P3-3 tightened the formatter (drop double-space; drop redundant parenthesised PC when name resolves exactly at its own address). Pre-P3-3 reports show `MAIN  (0xF000)` with double-space; post-P3-3 show `MAIN`. This ADR is authoritative — the formatter must follow it.

## Quick reference (for IDE implementers)

```
Frame quadruple: { callSitePc, returnPc, currentPc, symbolPc }

Frame 0 (innermost):
  Name = symbol-resolution of currentPc  (== cpu.CpuRegisters.PC)
  InstructionPointerReference = currentPc

Frame i > 0 (older callers; oldest at the bottom):
  Name = symbol-resolution of callSitePc  (== CallStackFrame.CallerPc)
  InstructionPointerReference = callSitePc

Step-out target: deepest frame's returnPc (never callSitePc, never currentPc).
Frame ordering: innermost-first everywhere.
Source.line: populated only when ISymbolProvider has source info.
```

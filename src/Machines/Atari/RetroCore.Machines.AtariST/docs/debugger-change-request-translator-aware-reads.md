# Debugger change request — route DAP `readMemory` + disasm BYTES through the active translator

**Requested by:** Atari ST port (first NuGet machine on the Option-E
`IAddressTranslator` path; all RAM/ROM/chips live in `MemorySpace` 0, reached
only via the translator → `SystemBus.ReadPhysical`).
**Target packages:** `RetroCore.Debugger.Dap.Server` (call sites)
and `RetroCore.CPU.Base` (one new virtual hook); the MC68K
override reuses the already-shipped `MC68KCpu.TryTranslateLogicalToPhysical`.
**Status:** proposed — for evaluation. NOT implemented. The machine carries a
workaround in the meantime (see §5).
**Date:** 2026-06-12.

## 0. One-line summary

The CPU's **execution** reads, its **reset-vector** read, and the disassembler
**decode** all already go through `cpu.State.Translator → PhysicalBus.ReadPhysical`
(the prior CPU change request, now landed). Three **debugger inspection** reads
are still inconsistent — they read the **flat** `machine.Bus.ReadMemory(addr)`
directly: DAP `readMemory`, DAP `writeMemory`'s read-back, and the disassembler
**BYTES** column. On a translator-only machine (everything in `MemorySpace` 0)
the flat bus is unpopulated, so every debug read returns `0xFF`. This request
routes those cold-path reads through the active translator, exactly like the
execution path the CPU already owns.

## 1. Background — what already works

- **Execution + reset + disasm decode**: `MemoryAccess.cs` and `MC68KCpu.Reset()`
  translate through `cpu.State.Translator`; `Mc68kCodeReader` decodes through it
  too (landed from `cpu-change-request-mmu-translator-reads.md`).
- **The renderer proves the physical path is correct**: the Atari ST Shifter
  reads video RAM via `bus.ReadPhysical(addr, space 0)` and renders real screen
  content. So `ReadPhysical` returns true RAM; only the *debugger* read path is
  wrong.
- **The cold-path verb already exists**: `IAddressTranslator.TranslateAtContext`
  is specified precisely for "DAP readMemory / writeMemory / disassemble" and
  "MUST NOT update ref/mod bits, MUST NOT throw." And `MC68KCpu` already ships
  `TryTranslateLogicalToPhysical` (commit `157fab12d`) for MMU-translated reads.

## 2. The inconsistency — three debugger reads bypass the translator

All in `RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`:

- **`readMemory`** — `HandleReadMemory`, line 1571:
  ```csharp
  data[i] = m.Bus.ReadMemory(start + (uint)i);   // FLAT — bypasses the translator
  ```
- **disassemble BYTES column** — lines ~1696 and ~1726:
  ```csharp
  byte b = _machine!.Bus.ReadMemory((uint)(a + k));   // FLAT
  byte b = _machine != null ? _machine.Bus.ReadMemory(a) : (byte)0;   // FLAT
  ```
- **`writeMemory`** read-back / verify path (`HandleWriteMemory`, same pattern).

On the Atari ST every device is installed via `.Space(0, "ST")`, so the
non-physical `Bus.ReadMemory(addr)` resolves against the (empty) default/flat
map and returns the unmapped default `0xFF`.

### Observed symptom

```
cli> mem.dump 0x44E 4         # _v_bas_ad screen-base pointer (normal low RAM)
0x0000044E  FF FF FF FF ...    # should be the screen base, not 0xFF
cli> mem.dump 0xE02EE0 0x10    # live TOS ROM the CPU is executing
0x00E02EE0  FF FF FF FF ...    # should be real ROM opcodes
cli> cpu.disasm 0xE02F00       # DECODE is correct, but BYTES column shows FF FF
```

The instruction **decode** is right (it goes through `Mc68kCodeReader` →
translator); only the **BYTES** bytes and the raw `mem.*` reads are flat.

## 3. Why it belongs in the debugger / CPU base, not the machine

The read inspection is generic debugger plumbing shared by every machine. The
machine must not special-case it, and the DAP server must not learn MMU mapping.
The mapping already lives in the machine's translator; the debugger just needs
to *ask* the translator, the same way the execution path does. No machine /
MMU knowledge enters the debugger.

## 4. Proposed fix

Add one cold-path, non-throwing, ref/mod-preserving debug-read hook to the CPU
base, defaulting to the flat bus, overridden by translator-aware CPUs:

```csharp
// CpuBase (RetroCore.CPU.Base)
/// <summary>Cold-path debugger read: honours the active translator if one is
/// installed, else reads the flat bus. Never throws, never updates ref/mod.</summary>
public virtual byte ReadByteForDebugger(uint address)
    => Bus.ReadMemory(address);        // default: flat (unchanged for non-MMU CPUs)
```

```csharp
// MC68KCpu override — uses the COLD IAddressTranslator verb (see §4a for why
// this, and NOT TryTranslateLogicalToPhysical or the hot Translate).
// Actual signatures (verified):
//   bool IAddressTranslator.TranslateAtContext(uint va, AccessKind kind,
//        int sideChannel, int contextOverride,
//        out uint pa, out int space, out TranslationFault fault)
//   byte SystemBus.ReadPhysical(uint address, int space)
public override byte ReadByteForDebugger(uint address)
{
    IAddressTranslator? t = State.Translator;
    if (t != null
        && t.TranslateAtContext(address, AccessKind.Read,
                                sideChannel: 0, contextOverride: -1,
                                out uint pa, out int space, out _))
    {
        return State.PhysicalBus!.ReadPhysical(pa, space);   // cold; no ref/mod; has out space
    }
    return State.Bus.ReadMemory(address);   // no translator → flat
}
```

Then the three DAP call sites change from `m.Bus.ReadMemory(addr)` to
`m.Cpu.ReadByteForDebugger(addr)` (readMemory, writeMemory read-back, disasm
BYTES).

### 4a. Why `TranslateAtContext`, not the existing helpers

Two translator-aware reads already exist, and BOTH are the wrong tool here —
this is the crux of the request:

- **`MC68KCpu.TryTranslateLogicalToPhysical(logical, isRead, out physical)`** is
  cold-safe (it walks a COPY of `CpuState`, catches the trap), BUT it routes
  through the **legacy `MmuTranslator`** — the 68030 on-chip PMMU path — NOT the
  Option-E `IAddressTranslator` the Atari ST installs in `cpu.State.Translator`.
  It works by identity for the ST but BYPASSES the ST translator's `$0-$7`→ROM
  redirect and its bus-error / I-O decode (reads through the wrong translator),
  and it has no `out space`, so it cannot serve a multi-space machine
  (Sun OBMEM/OBIO, ND-100 I/D space).
- **The disassembler's `Mc68kCodeReader`** IS `IAddressTranslator`-aware, BUT it
  calls the **hot** `Translate(addr, InstructionFetch, …)` on the LIVE state — so
  on a real MMU it updates ref/mod bits during disassembly (latent bug; harmless
  only for the ST identity translator).

`IAddressTranslator.TranslateAtContext` is the contract's purpose-built cold verb
("Used by DAP readMemory / writeMemory / disassemble … MUST NOT update ref/mod
bits … MUST NOT throw"), returns `out int space` for multi-space buses, and takes
a `contextOverride` for reads at a chosen context. It is the single correct
primitive for ALL cold inspection reads.

### Notes / guardrails
- Use the **cold** verb `TranslateAtContext` — never the hot `Translate` (ref/mod
  mutation), and never the execution `ReadByte`/`FetchWord`: those mutate
  `cpu.FunctionCode`, throw on fault / odd-address, are locked to the live
  supervisor-or-FC context, and fire watchpoint events — a debug read must do
  NONE of these. (This is the direct answer to "why not just a normal read?")
- Must NOT throw on an unmapped/faulting address — return a sentinel (e.g. `0xFF`)
  or surface "unmapped" to DAP, matching current non-crashing behaviour.
- **Recommended companion fix:** switch `Mc68kCodeReader` from the hot `Translate`
  to `TranslateAtContext` too, so disassembly and DAP reads share ONE cold path
  and disassembly stops touching ref/mod on real MMUs.
- `writeMemory` should translate symmetrically (cold) before writing physical.

## 5. Workaround in the meantime (so this is not blocking)

Atari ST debugging currently uses:
- The **CPU trace ring** (`trace.on` / `trace` / MCP `cpu_trace_*`) — records
  actually-executed instructions, unaffected by the flat-read bug.
- **In-process diagnostics** in the test project (e.g.
  `AtariSTColorDesktopDiagnostic`, `[Explicit]`) that read chip + RAM state via
  the machine's own objects and `bus.ReadPhysical`, bypassing DAP entirely.

These are enough to keep porting, but they are not a substitute for working
`mem.dump` / `cpu.disasm` BYTES — fixing the read path would unblock normal
interactive debugging for the Atari ST and every future translator-based machine
(Sun-2/3/4, Mac SE-30 / IIci, ND-100, SPARC).

## 6. Scope / non-goals

- No change to the hot execution path.
- No machine logic moves into the debugger or CPU base — only "read through the
  installed translator."
- The flat default is preserved verbatim for non-MMU CPUs (8080/6502/Z80/6809/
  8086), so their debugger reads are byte-for-byte unchanged.

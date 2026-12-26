# Implemented — translator-aware debugger reads (DAP readMemory / writeMemory / disasm BYTES)

**Resolves:** `debugger-change-request-translator-aware-reads.md`
**Date:** 2026-06-12
**Packages touched:** `CPU.Base` (new hooks), `CPU.MC68K` (override), `Debugger.Dap.Server` (call sites).

## What was requested vs. what shipped

The request was **correct in intent and seam** — add a cold-path debugger read hook on the
CPU base, default it to the flat bus, override it on translator CPUs, and point the DAP
inspection sites at it. That is exactly what shipped, with **one deliberate correction** to
the proposed implementation:

> The request proposed building the MC68K override on `TryTranslateLogicalToPhysical` and
> hardcoding `ReadPhysical(pa, 0)`. **That was not used.** `TryTranslateLogicalToPhysical`
> walks the **legacy 68030 PMMU** (`MmuTranslator`), NOT the active Option-E
> `cpu.State.Translator` that the ST (and the execution/reset/disasm paths) install — it
> only appears to work on the ST by accident (identity mapping + space 0). The override
> instead routes through the **same translator everything else uses**, via its cold verb,
> and uses the **`space` the translator returns** (never a hardcoded 0).

## The implementation

### 1. `CPU.Base` — two cold debugger hooks (default flat)

`CpuBase` gains, next to `DebuggerDisassembler`:

```csharp
public virtual byte ReadByteForDebugger(uint address) => Bus.ReadMemory(address);
public virtual void WriteByteForDebugger(uint address, byte value) => Bus.WriteMemory(address, value);
```

Non-MMU CPUs (8080 / 6502 / Z80 / 6809 / 8086) inherit the flat default → **byte-for-byte unchanged**.

### 2. `CPU.MC68K` — override through the active Option-E translator

`MC68KCpu` overrides both, using `IAddressTranslator.TranslateAtContext` — the **cold** verb,
spec'd to never update ref/mod bits and never throw:

```csharp
public override byte ReadByteForDebugger(uint address)
{
    IAddressTranslator? t = _state.Translator;
    if (t != null)
    {
        int fc = _state.SupervisorFlag != 0 ? 5 : 1;            // supervisor / user DATA space
        if (t.TranslateAtContext(address, AccessKind.Read, fc, -1, out uint pa, out int space, out _))
            return _state.PhysicalBus!.ReadPhysical(pa, space); // returned space, NOT 0
        return 0xFF;                                            // unmapped → sentinel, never throw
    }
    return _state.Bus.ReadMemory(address);                     // no translator → flat
}
// WriteByteForDebugger is the symmetric counterpart (AccessKind.Write → WritePhysical).
```

Why this and not a normal CPU read: the execution read (`MemoryAccess.ReadByte/ReadWord`)
**throws on unmapped**, **mutates `FunctionCode`**, and uses the **hot** translate verb (which
updates page-table ref/mod + ATC on real MMUs). A debugger is a pure observer reading between
instructions — it must do none of those. Hence a distinct cold, non-throwing read.

### 3. `Debugger.Dap.Server` — four call sites routed

`DapDebugSession.cs`: `HandleReadMemory`, `HandleWriteMemory`, and both disassemble-BYTES
loops now call `m.Cpu.ReadByteForDebugger(addr)` / `WriteByteForDebugger(addr, b)` instead of
`m.Bus.ReadMemory(addr)` / `m.Bus.WriteMemory(addr, b)`.

## Verification

- New ST test `AtariSTBootProgressTests.ReadByteForDebugger_ReadsRomThroughTranslator` —
  reads the TOS ROM entry via `ReadByteForDebugger` and asserts it (a) equals the
  translator-aware disassembler's BYTES and (b) is not `0xFFFF` off the empty flat bus.
- Suites green: `Debugger.Dap.Server` (154), `Machines.AtariST` (63), full `CPU.MC68K`
  (1580). All builds 0 warnings.
- Behaviourally: `mem.dump 0x44E` and `mem.dump 0xE02EE0` now return real low RAM / live
  ROM instead of `FF FF …`; `cpu.disasm` BYTES column shows real opcodes.

## Generalises to

Every translator machine, not just the ST — Sun-2/3/4, Mac SE-30 / IIci, ND-100, SPARC —
inherits working `mem.*` / disasm BYTES as soon as it installs a `cpu.State.Translator`,
because the override uses the generic Option-E contract. No machine logic enters the
debugger; the mapping stays in the translator.

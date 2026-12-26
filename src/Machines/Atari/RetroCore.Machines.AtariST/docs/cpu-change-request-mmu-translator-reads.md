# CPU change request — route `Reset` + disassembler reads through the active translator (MC68K)

**Requested by:** Atari ST port (first NuGet machine on the Option-E
`IAddressTranslator` path).
**Target package:** `RetroCore.CPU.MC68K`.
**Status:** proposed — for evaluation. NOT implemented (the machine carries a
workaround in the meantime; see §4).
**Date:** 2026-06-12.

## 0. One-line summary

The MC68K already routes **execution** memory accesses through
`cpu.State.Translator → PhysicalBus.ReadPhysical` (the Option-E MMU path in
`MemoryAccess.cs`). Two reads are inconsistent with it — they read the **flat**
`Bus.ReadMemory*` directly: the **reset-vector read** and the **disassembler**.
This request is to make those two consistent with the translator path the CPU
already owns. It is a CPU-internal consistency fix, not machine logic moved into
the CPU — no machine/MMU mapping knowledge enters the CPU; it only calls the
translator the machine plugged in.

## 1. Background — what the CPU already does (correctly)

`MemoryAccess.cs` (`FetchWord`, `FetchLong`, `Read{Byte,Word,Long}`,
`Write{Byte,Word,Long}`) already has, for every access:

```csharp
IAddressTranslator? t = cpu.Translator;
if (t != null)
{
    if (!t.Translate(addr, kind, cpu.FunctionCode, out uint pa, out int space, out var fault))
        throw new Cpu68KTrapException(FaultToTrap(fault), ...);
    return cpu.PhysicalBus!.ReadPhysical16(pa, space);
}
return cpu.Bus.ReadMemory16(addr);   // flat fallback when no translator
```

So when a machine sets `cpu.State.Translator` + `cpu.State.PhysicalBus`, the CPU's
running code already gets translated values from the bus. This is correct and
belongs in the CPU (the CPU reads through whatever translator is installed; the
mapping itself stays in the machine's translator).

## 2. The inconsistency — two reads bypass the translator

### 2a. Reset-vector read — `MC68KCpu.Reset()`

```csharp
_state.FunctionCode = 6;                          // supervisor program space
_state.SSP = _state.Bus.ReadMemory32(0);          // FLAT — bypasses the translator
_state.PC  = _state.Bus.ReadMemory32(4);          // FLAT — bypasses the translator
```

The 68000 reset sequence reads SSP from `$0` and PC from `$4` over the bus — this
is CPU reset behaviour (Motorola spec). But it uses the flat bus directly, so a
machine whose memory lives in a physical space (translator + `ReadPhysical`) gets
garbage SSP/PC and the CPU starts executing from a bad PC.

**Why it belongs in the CPU:** the reset-vector read is one of the CPU's own bus
reads; it should honour the active translator exactly like `FetchWord` does. The
mapping (e.g. the Atari ST GLUE redirecting `$0-$7` to the ROM header at reset)
stays entirely in the machine's translator — the CPU just asks the translator
where the bytes are.

### 2b. Disassembler — `MC68KDisassembler` / `InstructionFormatter`

`DebuggerDisassembler` returns an `MC68KDisassembler` constructed with the flat
`ISystemBus`; `InstructionFormatter` reads opcode + extension words via
`bus.ReadMemory16/32`. On a translator/space machine the flat bus is empty, so
`cpu.disasm` / DAP `disassemble` render `0xFFFF` (ILLEGAL) for real code.

**Why it (arguably) belongs in the CPU:** the disassembler is the CPU's own
instruction decoder; to disassemble code on an MMU machine it must read the CPU's
**logical** memory view — i.e. the same translated read the execution path uses.
This is more debatable than reset (see §3 for the recommended minimal shape that
does NOT bloat the CPU with a full-bus wrapper).

## 3. Proposed minimal changes (for evaluation — pick per item)

### Reset (recommended: accept)

Route the two reset-vector reads through the translator when one is present,
falling back to the flat bus when it is null (so every existing machine is
byte-for-byte unchanged):

```csharp
_state.SSP = ReadResetVectorLong(0);
_state.PC  = ReadResetVectorLong(4);

private uint ReadResetVectorLong(uint address)
{
    IAddressTranslator? t = _state.Translator;
    if (t == null) return _state.Bus.ReadMemory32(address);          // unchanged for flat machines
    if (!t.Translate(address, AccessKind.Read, _state.FunctionCode,
                     out uint pa, out int space, out _)) return 0xFFFFFFFF;
    return _state.PhysicalBus!.ReadPhysical32(pa, space);
}
```

- Backward-compatible: `null` translator → identical to today.
- No machine knowledge in the CPU — only `Translate` + `ReadPhysical`.
- Regression gate: full MC68K suite (currently 1425 pass / 3 **pre-existing**
  fails unrelated to this) must stay unchanged.

### Disassembler (recommended shape — do NOT use a full ISystemBus wrapper)

The earlier attempt wrapped `ISystemBus` (~50 delegating members) — rejected as
bloat in the CPU package. A clean version decouples the formatter from the full
bus: have `InstructionFormatter` + `MC68KDisassembler` read through a tiny
read primitive (e.g. `ushort ReadWord(uint)` / `uint ReadLong(uint)`) instead of
`ISystemBus`, and have the CPU supply a translator-aware reader for
`DebuggerDisassembler` when a translator is present (flat reader otherwise). This
is a CPU-internal cleanup (the disassembler only ever needed to read words, not a
whole bus) and keeps the mapping in the translator. Blast radius: `InstructionFormatter.cs`
(~15 method signatures, all internal to the CPU package) + `MC68KDisassembler.cs`.

## 4. Workaround in place until this is evaluated

So nothing is blocked while this is reviewed, the **machine** currently does the
reset-vector fixup itself (`AtariSTMachine.ApplyResetVectorsFromTranslator` —
reads `$0/$4` via the translator after `cpu.Reset()` and sets `cpu.State.PC/SSP`).
That workaround is deleted the moment the CPU reset fix lands. There is **no**
disassembler workaround — `cpu.disasm` simply does not work on the ST yet
(boot diagnosis falls back to ROM-file decoding + PC sampling from unit tests);
that is the concrete pain motivating the disassembler half of this request.

## 5. Decision needed

1. Reset → translator-aware in the CPU? (recommended: yes — pure consistency fix.)
2. Disassembler → translator-aware in the CPU via the read-primitive decouple? Or
   should disassembly for MMU machines be provided at the machine layer instead
   (machine builds its own translator-aware disassembler), leaving the CPU's
   `DebuggerDisassembler` flat-only?

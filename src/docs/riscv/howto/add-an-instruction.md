# How to add an instruction

For the RISC-V CPU in `RetroCore.CPU.RiscV`. No table to edit: the decode
table is built from attributes when the CPU is created.

## 1. Find the pattern

Take the instruction's line from the spec's opcode listing. Every bit the listing fixes goes
into `Mask`; the value of those bits goes into `Match`. An instruction word matches when
`(word AND Mask) == Match`. The low 7 bits (the major opcode) are always fixed, and a 32-bit
instruction always ends in binary `11`; the table builder throws on a pattern that breaks
either rule.

## 2. Write the handler

Add a static method to the `Instructions` partial class, in the file for its group under
`src/Instructions/` (`Integer.cs`, `MulDiv.cs`, `Atomic.cs`, `Bitmanip.cs`, ...):

```csharp
/// <summary>
/// MUL rd, rs1, rs2: the lower XLEN bits of rs1 times rs2.
/// </summary>
[Opcode(Mask = 0xFE00707F, Match = 0x02000033, Mnemonic = "mul", Ext = IsaExtensions.M, Format = OpcodeFormat.R)]
internal static void OpMUL<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
{
    WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) * ReadX(ref cpu, Rs2(ir))));
}
```

- Name it `Op` plus the mnemonic in capitals.
- `Ext` is the extension that adds it; leave it out for the base set. The instruction is in
  the table only when the CPU is built with that extension, so a disabled extension costs
  nothing and its encodings are illegal.
- `Xlen` limits it to RV32 or RV64 when it exists in one width only.
- `Format` tells the disassembler how to print the operands.
- Make the handler generic over `X` (`IXlen`) when RV32 and RV64 differ only in width; the
  builder makes the copy for the CPU's width.
- Read fields with `FieldExtract` (`Rd`, `Rs1`, `Rs2`, the immediates) and registers with
  `RegisterAccess` (`ReadX`, `WriteX`). No allocation, no LINQ, no `foreach`.
- Raise a trap with `TrapHandling.RaiseException`; loads and stores go through
  `MemoryAccess`, which does translation, PMP and the triggers.

## 3. A 16-bit form

A compressed instruction is not a handler but an expander in the `Compressed` class: it
carries `[Compressed(Mask, Match, ...)]` and returns the 32-bit instruction it stands for.

## 4. Test it

- A unit test in the CPU's `tests/` project, on `CpuRiscVTestFixture` (`EncR`, `EncI` and the
  other encoders build the word). Take the expected values from the spec, not from another
  emulator.
- If `riscv-tests` has a suite for it, add the suite's prefix to `RiscVOfficialTests`.

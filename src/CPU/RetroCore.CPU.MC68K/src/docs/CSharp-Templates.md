# How the instruction templates work, and how they differ from Musashi's

`RetroCore.CPU.MC68K` is based on a port to C# of
[Musashi](https://github.com/kstenerud/Musashi), the Motorola 680x0 emulator written in C by
**Karl Stenerud** (Copyright © 1998-2001 Karl Stenerud, MIT licence). The way flags are kept, the
flag formulas, the shift tables, the instruction handlers and the idea of generating handlers from
templates come from there. The full licence text is in `THIRD-PARTY-NOTICES.txt` in the package folder.

This page describes both template systems and what we changed.

## The short version

| | Musashi (C) | RetroCore.CPU.MC68K (C#) |
|---|---|---|
| Template source | One file, `m68k_in.c` | 63 files, `src/Templates/*.template.cs` |
| Generator | `m68kmake`, a C program run before the compiler | `MC68KInstructionGenerator`, a Roslyn source generator run inside the compiler |
| Opcode patterns | A text table in `m68k_in.c` (`1101...000......`) | `[Opcode(Mask, Match, ...)]` attributes on each handler |
| What is multiplied | Addressing modes and condition codes | Operand size and count source, for the 8 shift and rotate instructions only |
| Addressing mode | Chosen when the code is generated: one function per mode | Chosen when the instruction runs: one function handles all its modes |
| Handlers | 1,967 generated from 518 primitives | 200 generated from 63 templates, plus one written by hand for illegal opcodes |
| Allowed addressing modes | A column in the table (`A+-DXWLdxI`) | `SourceEA` and `DestEA` on the attribute |
| CPU model | Checked inside the handler | Checked while the table is built: one table per CPU object |
| Jump table | 65,536 function pointers, filled at start-up from a generated list | 65,536 function pointers, filled when the first CPU of a model is made, by reading the attributes |
| Cycles | A table per CPU type, indexed by opcode | Added by the handler, compiled in with `CYCLE_ACCURATE` |
| CPU state | One global, `m68ki_cpu` | A `CpuState` struct passed by `ref`; any number of CPUs at once |

The Musashi numbers are from commit `313ebf1`, by running its `m68kmake`.

## How Musashi does it

`m68k_in.c` is not compiled as it stands. It is the input to `m68kmake`. It holds a table with one
line for each primitive:

```text
name    size  proc   ea   bit pattern       A+-DXWLdxI  0 1 2 3 4  000 010 020 030 040
add        8  er    d     1101...000000...  ..........  U U U U U   4   4   2   2   2
add        8  er    .     1101...000......  A+-DXWLdxI  U U U U U   4   4   2   2   2
```

and a body for each of them:

```c
M68KMAKE_OP(add, 8, er, .)
{
	uint* r_dst = &DX;
	uint src = M68KMAKE_GET_OPER_AY_8;
	uint dst = MASK_OUT_ABOVE_8(*r_dst);
	uint res = src + dst;

	FLAG_N = NFLAG_8(res);
	FLAG_V = VFLAG_ADD_8(src, dst, res);
	FLAG_X = FLAG_C = CFLAG_8(res);
	FLAG_Z = MASK_OUT_ABOVE_8(res);

	*r_dst = MASK_OUT_BELOW_8(*r_dst) | FLAG_Z;
}
```

`m68kmake` writes one C function for each addressing mode the table allows. In each it replaces
`M68KMAKE_GET_OPER_AY_8` with the macro or function for that mode, for example `OPER_AY_AI_8()` for `(An)`. The two
lines above become 13 functions: `m68k_op_add_8_er_d`, `_ai`, `_pi`, `_pi7`, `_pd`, `_pd7`, `_di`,
`_ix`, `_aw`, `_al`, `_pcdi`, `_pcix` and `_i`. Conditional instructions are multiplied the same way
over 14 condition codes, with `M68KMAKE_CC` and `M68KMAKE_NOT_CC`.

The size is not multiplied: `add` 8, 16 and 32 are three primitives with three bodies.

The result is `m68kops.c`: the functions, and a list of handler, mask, match and cycles for each CPU
type. The list is sorted by the number of set bits in the mask, so when the 65,536-entry jump table
is filled at start-up the more exact patterns are written last and win.

The gain is speed: a handler never asks which addressing mode it has. The cost is a large generated
file (over 36,000 lines), a separate build step, and an input file that is neither C nor
checked by a C compiler until it has been expanded.

## How the C# version does it

### 1. The template files

Each file in `src/Templates` covers one instruction or a small group. It has a header and one or more
sections. The files are C# with a few extra marks:

```text
// @MNEMONIC: ASL
// @BASE_MATCH: E100
// @TYPE: Arithmetic
// @DIRECTION: Left

// @SECTION: HEADER
...
// @SECTION: REGISTER_IMM
...
```

| Header line | Meaning |
|---|---|
| `@MNEMONIC` | Names the generated file, `Instructions.Op<MNEMONIC>.g.cs`. A file without it is skipped. |
| `@TYPE` | `Direct` (also when the line is missing) copies the body. Any other value expands a shift or rotate. |
| `@BASE_MATCH` | Shifts only: the opcode bits, in hex, that the size and count bits are added to. |
| `@DIRECTION` | For the reader. The generator takes the direction from `@BASE_MATCH`. |

There are two kinds.

**Direct templates (55 files).** The `BODY` section goes into the generated class unchanged. Nothing
is replaced. The ADD handler, shortened:

```csharp
[Opcode(Mask = 0xF1C0, Match = 0xD000, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
[Opcode(Mask = 0xF1C0, Match = 0xD040, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All)]
// ... four more: long, and the three register-to-memory sizes
internal static void OpADD(ref CpuState cpu, ushort opcode)
{
    int opmode = (opcode >> 6) & 7;
    OperationSize size = (OperationSize)(opmode & 3);
    AddressingMode eaMode = EADecoder.GetMode(opcode);
    int eaReg = EADecoder.GetRegister(opcode);
    // ...
    src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);
    dst = RegisterAccess.ReadD(ref cpu, regNum) & mask;
    res = src + dst;

    FlagHelpers.SetFlagsAdd(ref cpu, src, dst, res, size);
    RegisterAccess.WriteD(ref cpu, regNum, res, size);
    // ...
}
```

One method does the work of all the generated `add` functions in Musashi, by reading the size and the
addressing mode from the opcode as it runs.

**Shift and rotate templates (8 files):** ASL, ASR, LSL, LSR, ROL, ROR, ROXL and ROXR. Each makes seven
methods:

| Section | Methods |
|---|---|
| `HEADER` | Comments, copied once |
| `REGISTER_IMM` | Byte, Word and Long with the count in the opcode (1 to 8) |
| `REGISTER_REG` | Byte, Word and Long with the count in a data register |
| `MEMORY` | One: a word in memory, shifted by one |

A single `REGISTER` section can stand in for both `REGISTER_IMM` and `REGISTER_REG`.

### 2. The marks that are replaced

Marks look like `{{THIS}}` and are replaced in shift and rotate templates only.

| Mark | Byte | Word | Long |
|---|---|---|---|
| `{{SIZE}}` | `Byte` | `Word` | `Long` |
| `{{SIZE_LOWER}}` | `byte` | `word` | `long` |
| `{{SIZEBITS}}` | `0` | `1` | `2` |
| `{{SIZEMASK}}` | `0xFF` | `0xFFFF` | `0xFFFFFFFF` |
| `{{SIZEMAX}}` | `8` | `16` | `32` |
| `{{SIZEMASK_ARRAY}}` | `ShiftMask8` | `ShiftMask16` | `ShiftMask32` |
| `{{CYCLES}}` | `6` | `6` | `8` |

| Mark | Value |
|---|---|
| `{{MNEMONIC}}` | From the header |
| `{{SUFFIX}}` | `Imm` or `Reg` |
| `{{IS_REG_COUNT}}` | `false` or `true` |
| `{{MASK}}` | `0xF1F8` for registers, `0xFFC0` for memory |
| `{{MATCH}}` | Worked out, see below |

In a `MEMORY` section only `{{MNEMONIC}}`, `{{MASK}}`, `{{MATCH}}` and `{{CYCLES}}` (8) are replaced.

The match value of a register form is `BASE_MATCH | size << 6 | register-count << 5`. For ASL
(`E100`) that gives `0xE100`, `0xE140` and `0xE180` for the counts in the opcode, and `0xE120`,
`0xE160` and `0xE1A0` for the counts in a register. The memory form keeps the shift type in other
bits, so it is `0xE0C0 | type << 9 | direction << 8`: `0xE1C0` for ASL.

This template text:

```csharp
[Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
{
    // ...
    uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
```

becomes, for a byte:

```csharp
[Opcode(Mask = 0xF1F8, Match = 0xE100, Mnemonic = "ASL", Cpu = CpuLevel.M68000, BaseCycles = 6)]
internal static void OpASL_Byte_Imm(ref CpuState cpu, ushort opcode)
{
    // ...
    uint src = RegisterAccess.ReadD(ref cpu, dy) & 0xFF;
```

This is the opposite choice from Musashi. Musashi writes `asl` once per size and lets the generator
multiply the addressing modes. We write it once and let the generator multiply the sizes.

### 3. The generator runs inside the compiler

`generators/MC68KInstructionGenerator.cs` implements Roslyn's `ISourceGenerator`. The project file
connects it:

```xml
<ProjectReference Include="..\generators\RetroCore.CPU.MC68K.Generators.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />

<Compile Remove="Templates\*.template.cs" />
<AdditionalFiles Include="Templates\*.template.cs" />
```

- `OutputItemType="Analyzer"` loads the generator into the compiler. It is not a dependency of the
  finished package.
- `Compile Remove` keeps the templates from being compiled directly; `{{SIZE}}` is not C#.
- `AdditionalFiles` hands them to the generator.

For each template the generator reads the header, splits the sections, expands them if needed and adds
one file to the compilation. All the files are parts of one class,
`internal static partial class Instructions`. A plain `dotnet build` does everything; there is no
step to run first and no generated file to check in.

The generator targets `netstandard2.0` because Roslyn requires it.

`tools/M68KMake` is a separate console program that expands the shift templates to files on disk. The
build does not use it.

### 4. The jump table is built from the attributes

The generator writes methods, not the table. `DispatchTableBuilder` builds the table when the first
`MC68KCpu` of a model is made:

1. All 65,536 entries are set to the illegal-opcode handler.
2. Reflection finds each method in `Instructions` that has `[Opcode]` attributes. There can be several
   on one method.
3. An attribute for a later CPU than the one being made is skipped.
4. Each opcode where `(opcode & Mask) == Match` is visited. If `SourceEA` or `DestEA` is set and the
   opcode's addressing mode is not in it, the entry is left alone.
5. If two handlers want the same entry, the mask with more set bits wins. With equal masks the later
   CPU model wins.
6. For the 68060, the instructions it dropped (MOVEP, CAS2, CHK2 and CMP2) are pointed at its
   "unimplemented integer instruction" handler.

Step 5 is the same rule as Musashi's sorted list. Step 4 does the work of its `A+-DXWLdxI` column.

`RoutineTable` keeps the addresses of the methods, one table for all CPUs of a model. Running an
instruction is then one table read and one call:

```csharp
ushort opcode = MemoryAccess.FetchWord(ref _state);
_routines[opcode](ref _state, opcode);
```

### 5. Flags: the same method as Musashi

Flags are not packed into the status register after each instruction. Each has a field of its own and
holds a raw value; the flag is one bit of it:

| Field | Meaning | Musashi |
|---|---|---|
| `NFlag` | Bit 7 is N | `n_flag` |
| `NotZFlag` | Zero means Z is set | `not_z_flag` |
| `VFlag` | Bit 7 is V | `v_flag` |
| `CFlag`, `XFlag` | Bit 8 is the flag | `c_flag`, `x_flag` |

Musashi's macros (`NFLAG_8`, `VFLAG_ADD_16`, `CFLAG_SUB_32` and the rest) are small inlined methods in
`FlagHelpers`. The status register is put together only when a program reads it.

### 6. Cycles

Musashi's generator works out the cycles for each generated function and puts them in a table for each
CPU type. Here the handler adds its own cycles and `EACycles` adds the cost of the addressing mode,
inside `#if CYCLE_ACCURATE`. The normal build has this on. A build with `-p:FastMode=true` leaves the
code out, and every instruction then counts as 1. `BaseCycles` on the attribute describes the
instruction; it is not what the CPU counts.

## Why the design differs

- **Fewer, larger handlers.** The addressing mode is looked up as the instruction runs, which costs
  some work per instruction that Musashi avoids. In return there are 201 methods to read and debug
  instead of 1,967.
- **The pattern sits on the code.** In Musashi the opcode pattern and the handler body are in two
  places, joined by name. Here the attribute is on the method.
- **No separate build step.** The compiler runs the generator, on every system.
- **More than one CPU.** Musashi keeps its state in a global and switches with
  `m68k_set_context`. Here each `MC68KCpu` has its own state and its own table.

## Seeing the generated code

The project sets `EmitCompilerGeneratedFiles`, so each build writes the files under:

```text
src/obj/<Configuration>/<framework>/generated/RetroCore.CPU.MC68K.Generators/
    RetroCore.CPU.MC68K.Generators.MC68KInstructionGenerator/Instructions.OpASL.g.cs
```

Edit the template, never these files: the next build writes them again.

## Adding an instruction

1. Add `src/Templates/NAME.template.cs` with `@MNEMONIC` and `@TYPE: Direct`.
2. Under `// @SECTION: BODY`, write an `internal static void` method that takes
   `(ref CpuState cpu, ushort opcode)`.
3. Add one `[Opcode]` for each pattern. Set `Cpu` to the first model that has the instruction, and
   `SourceEA` to the addressing modes it allows.
4. Put cycle counting inside `#if CYCLE_ACCURATE`.
5. Build, and run the tests. `OpcodeMapValidationTests` compares the whole 68000 table with the
   official opcode map.

Common mistakes:

- **A `[Opcode]` method with the wrong parameters** builds, and then throws when the first CPU is made.
- **A misspelled `{{MARK}}`** is left in the output and normally gives a compile error in the `.g.cs` file.
- **A missing `@MNEMONIC`** drops the whole file without a message.

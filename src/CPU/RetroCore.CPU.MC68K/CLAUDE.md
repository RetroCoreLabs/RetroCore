# MC68K CPU Emulator — Development Instructions

## Architecture

- **CpuState**: Mutable struct with public fields. Individual flag fields (Musashi-style). `ISystemBus Bus` is single documented exception to no-heap rule.
- **Instructions**: `internal static partial class Instructions`, one file per instruction. `OpADD`, `OpMOVE` naming.
- **[Opcode] attribute**: Mask/Match/Mnemonic/CpuLevel. Source generator builds dispatch table.
- **Dispatch**: `delegate void OpHandler(ref CpuState cpu, ushort opcode)` → 65536-entry `OpHandler[]` table per CpuLevel.
- **EA**: 3 layers — EADecoder (pure structural), EAExecute (reads/writes/pre-post inc), EAFormat (disassembly).
- **Register indexing**: `Unsafe.As<uint, uint>(ref cpu.D0)` to create `Span<uint>` over D0-D7. Same for A0-A6. A7 access checks SupervisorFlag → USP/SSP/MSP.

## Coding Standards (Mandatory)

- **NO LINQ** — ever
- **NO foreach** — use `for` loops only
- **NO FluentAssertions** — NUnit `Assert.That` only
- **NO property accessors in hot path** — use direct public fields
- **NO closures, NO boxing, NO dynamic, NO reflection in hot path**
- **Use `Span<T>`, `ArrayPool<T>`, `for` loops** for performance
- Block-scoped namespaces (not file-scoped)
- Explicit types (no `var` in hot-path code)
- Always validate builds compile before reporting success
- **ZERO errors AND ZERO warnings** — mandatory quality gate before moving to next step
- All NuGet package code must compile with zero warnings (TreatWarningsAsErrors=true)

## Flag Storage (Musashi-style individual fields)

```csharp
// Setting flags (branch-free):
cpu.NFlag = (int)result;          // Bit 7 (byte), bit 15 (word), bit 31 (long) encodes N
cpu.NotZFlag = (int)result;       // Any non-zero value = NOT zero (Z flag inverted for speed)
cpu.VFlag = (int)overflow;        // Bit 7 encodes V
cpu.CFlag = (int)carry;           // Bit 8 encodes C
cpu.XFlag = (int)carry;           // Same as C for arithmetic ops

// Testing flags:
bool isNegative = (cpu.NFlag & 0x80) != 0;     // For byte-size result
bool isZero = cpu.NotZFlag == 0;                 // Inverted!
bool hasOverflow = (cpu.VFlag & 0x80) != 0;
bool hasCarry = (cpu.CFlag & 0x100) != 0;

// SR reconstruction (on demand only):
ushort sr = SRHelpers.GetSR(ref cpu);
```

## Flag Calculation Patterns (from Musashi)

```csharp
// ADD flags:
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = (int)(((src ^ result) & (dst ^ result)) >> shift);  // shift=0(byte),8(word),24(long)
cpu.CFlag = cpu.XFlag = (int)carry;  // carry = (result >> bits) for 8/16, special formula for 32

// SUB flags:
cpu.VFlag = (int)(((src ^ dst) & (result ^ dst)) >> shift);

// Logic flags (AND/OR/EOR/NOT):
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = 0;
cpu.CFlag = 0;
// X unchanged
```

## Handler Creation Workflow

1. Read Musashi `m68k_in.c` handler(s) — understand semantics, flag computation, EA handling
2. Cross-reference `Instructionset.cs` for ValidEAMask, CpuType, ExtendedInfo
3. Create `src\docs\instructions\{MNEMONIC}.md` documenting all variants (use `_TEMPLATE.md`)
4. Create `src\Instructions.Op{NAME}.cs` with `[Opcode]` attributes (include SourceEA/DestEA)
5. Implement using shared helpers (RegisterAccess, EAExecute, FlagHelpers, MemoryAccess)
6. **MANDATORY: Add disassembly formatting** in `src\InstructionFormatter.cs` for the new mnemonic
7. **MANDATORY: Add disassembly tests** in `tests\DisassemblyTests.cs` — verify mnemonic table lookup AND formatted output
8. Build: `dotnet build RetroCore.CPU.MC68K.sln` — **must be 0 errors, 0 warnings**
9. Unit tests: `dotnet test RetroCore.CPU.MC68K.sln` — **all must pass**
10. **MANDATORY: Run single-step tests and validate 0 failures before moving on:**
    ```
    dotnet test RetroCore.CPU.MC68K.sln --filter "FullyQualifiedName~SingleStep"
    ```
    If single-step tests FAIL → fix the handler → re-run. Do NOT proceed until 0 failures.
11. **Update `tests\SingleStep\opcode-test-mapping.json`** — add the new instruction entry
12. **Update `src\docs\instructions\{MNEMONIC}.md`** — addressing modes, test files, CPU differences
13. Only after steps 1-12 are ALL done: commit

## Single-Step Test Quick Reference

```
REM All single-step tests:
dotnet test F:\AI-DEV\RetroCore\src\CPU\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.sln --filter "FullyQualifiedName~SingleStep"

REM Specific instruction (e.g., ADD):
dotnet test F:\AI-DEV\RetroCore\src\CPU\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.sln --filter "FullyQualifiedName~SingleStep.SingleStepTests.Test_ADD"
```

Test data: `F:\AI-DEV\RetroCore\Emulated.Tests\test_data\68000\v1\{MNEMONIC}.{size}.json.gz`
Mapping: `tests\SingleStep\opcode-test-mapping.json`
Missing test data files cause SKIPs (not failures) — that is OK.

## File Naming

- Instructions: `src\Instructions\Instructions.Op{MNEMONIC}.cs` (e.g., `Instructions\Instructions.OpADD.cs`)
- Instruction docs: `src\docs\instructions\{MNEMONIC}.md` (e.g., `ADD.md`)
- One file per instruction (or per instruction group if tightly related)

## [Opcode] Attribute Pattern

```csharp
[Opcode(Mask = 0xF1C0, Match = 0xD000, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
[Opcode(Mask = 0xF1C0, Match = 0xD040, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All)]
internal static void OpADD(ref CpuState cpu, ushort opcode)
{
    // Single handler covers multiple mask/match variants
    // Opcode bits encode size, direction, register, EA mode
}
```

## ValidEA System — Compile-Time EA Filtering

The `ValidEA` enum declares which addressing modes are valid for each instruction variant. The source generator uses this at compile time to filter the 65536-entry dispatch table — invalid EA combinations dispatch to `OpILLEGAL` automatically, with zero runtime cost.

### ValidEA Enum (`src/ValidEA.cs`)

```
Individual bits (12 standard 68K EA modes):
  DataReg(0), AddrReg(1), AddrInd(2), PostInc(3), PreDec(4),
  Displacement(5), Index(6), AbsShort(7), AbsLong(8),
  PCDisp(9), PCIndex(10), Immediate(11)

Composed masks (M68K Programmer's Reference terminology):
  All, Data, Memory, Alterable, DataAlterable, MemoryAlterable, Control, ControlAlterable
```

### OpcodeAttribute Properties

- **SourceEA**: Filters source EA bits (opcode[5:0]). Default `None` = no filtering.
- **DestEA**: Filters destination EA bits (opcode[11:6], reversed encoding). Used by MOVE only. Default `None` = no filtering.

### Common SourceEA by Instruction Category

| Category | SourceEA | Examples |
|----------|----------|----------|
| Byte source (ea→Dn) | `Data` | ADD.B, SUB.B, CMP.B |
| Word/Long source (ea→Dn) | `All` | ADD.W, ADD.L, SUB.W |
| Register to memory | `MemoryAlterable` | ADD Dn→ea, SUB Dn→ea |
| Immediate to EA | `DataAlterable` | ADDI, SUBI, CMPI |
| Quick to EA | `Alterable` | ADDQ, SUBQ |
| Address source | `All` | ADDA, SUBA, CMPA |
| Unary operations | `DataAlterable` | CLR, NEG, NEGX |
| Control flow | `Control` | LEA, PEA, JSR, JMP |
| Multiply/Divide | `Data` | MULU, MULS, DIVU, DIVS |

### CPU-Dependent Addressing Modes

Use multiple `[Opcode]` attributes with different `Cpu` + `SourceEA` for CPU-level-specific modes:

```csharp
// 68000: standard modes
[Opcode(Mask = 0xFFC0, Match = 0x4200, Mnemonic = "CLR", Cpu = CpuLevel.M68000,
        BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
// 68020+: if additional modes were valid (hypothetical)
[Opcode(Mask = 0xFFC0, Match = 0x4200, Mnemonic = "CLR", Cpu = CpuLevel.M68020,
        BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
internal static void OpCLR(ref CpuState cpu, ushort opcode) { ... }
```

### When SourceEA Is NOT Needed

Instructions with fully-specified masks (0xFFF8, 0xFFFF) have no EA don't-care bits, so no filtering is possible: EXG, EXT, SWAP, LINK, UNLK, MOVEP, MOVEQ, NOP, CMPM, ADDX, SUBX, MOVE USP.

### MOVE DestEA Encoding (Reversed)

MOVE destination EA uses reversed bit positions: mode in bits 8:6, register in bits 11:9. The `DestEA` property filters these positions. MOVE is split into 3 per-size attributes for proper filtering:

```csharp
[Opcode(Mask = 0xF000, Match = 0x1000, ..., SourceEA = ValidEA.Data, DestEA = ValidEA.DataAlterable)]    // Byte
[Opcode(Mask = 0xF000, Match = 0x2000, ..., SourceEA = ValidEA.All, DestEA = ValidEA.Alterable)]         // Long
[Opcode(Mask = 0xF000, Match = 0x3000, ..., SourceEA = ValidEA.All, DestEA = ValidEA.Alterable)]         // Word
```

## Mask/Match Reference

Primary source: Musashi `E:\Dev\Emulators\68k\Musashi\m68k_in.c`
Cross-reference: `F:\AI-DEV\RetroCore\Emulated.HW\Motorola\CPU\MC68K\Instructionset.cs`

## Build & Test Commands

```
dotnet build F:\AI-DEV\RetroCore\src\CPU\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.sln
dotnet test F:\AI-DEV\RetroCore\src\CPU\RetroCore.CPU.MC68K\RetroCore.CPU.MC68K.sln
dotnet build F:\AI-DEV\RetroCore\RetroCore.sln
```

## Reference Files

| File | Purpose |
|------|---------|
| `E:\Dev\Emulators\68k\Musashi\m68k_in.c` | Instruction table, handler implementations |
| `E:\Dev\Emulators\68k\Musashi\m68kcpu.h` | Flag macros, CPU struct, EA macros |
| `Emulated.HW\Motorola\CPU\MC68K\Instructionset.cs` | Mask/match, ValidEAMask, CpuType |
| `Emulated.HW\Motorola\CPU\MC68K\HelperEnums.cs` | AddressMode flags, OperationSize, TrapVector |
| `Emulated.HW\Motorola\CPU\MC68K\Instructionset.Helpers.cs` | Flag calculation patterns |
| `DOCS\CpuEmulation_CodingStandards.md` | Architecture spec |

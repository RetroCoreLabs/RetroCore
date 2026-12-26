# MOVES — Move Address Space

## Summary
Moves a byte, word, or long between a general register (Dn/An) and a memory location in an alternate address space. The Source Function Code (SFC) register controls reads, and the Destination Function Code (DFC) register controls writes. Privileged instruction (68010+).

## Syntax
```
MOVES.B <ea>,Rn    ; Read from memory using SFC → general register
MOVES.W <ea>,Rn
MOVES.L <ea>,Rn
MOVES.B Rn,<ea>    ; General register → write to memory using DFC
MOVES.W Rn,<ea>
MOVES.L Rn,<ea>
```

## Operation
```
If Supervisor State Then
  If dr = 0: Rn <- <ea> using SFC as function code
  If dr = 1: <ea> <- Rn using DFC as function code
Else TRAP (Privilege Violation)
```

## Function Code Semantics

MOVES places the SFC (for reads) or DFC (for writes) value on the FC2:FC0 bus pins during the memory access. This allows supervisor code to access any address space:

| FC2:FC0 | Value | Address Space | Typical Use |
|---------|-------|---------------|-------------|
| 000 | 0 | Reserved | — |
| 001 | 1 | User Data Space | OS accessing user memory |
| 010 | 2 | User Program Space | OS patching user code |
| 011 | 3 | Reserved/IO Data Space | Sun-2 CPU-layer device access |
| 100 | 4 | Reserved | — |
| 101 | 5 | Supervisor Data Space | Supervisor self-access |
| 110 | 6 | Supervisor Program Space | Supervisor code access |
| 111 | 7 | CPU Space | Interrupt/breakpoint acknowledge |

The `CpuState.FunctionCode` field is set to SFC/DFC before the bus access and reset to 0 after. The bus implementation uses this to distinguish MOVES accesses from normal ones.

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 0 | 0 | 0 | 1 | 1 | 1 | 0 |  SIZE |  EA MODE  | EA REG  |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
|A/D|  Register   | dr| 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| SIZE | 7:6 | 00=byte, 01=word, 10=long | Operation size |
| EA MODE | 5:3 | addressing mode | Effective address mode |
| EA REG | 2:0 | register | Effective address register |
| A/D | 15 (ext) | 0=Dn, 1=An | General register type |
| Register | 14:12 (ext) | 0-7 | General register number |
| dr | 11 (ext) | 0=ea->Rn, 1=Rn->ea | Direction |

## Variants (mask/match table)
| Mask | Match | Size | CPU | Base Cycles | SourceEA |
|------|-------|------|-----|-------------|----------|
| 0xFFC0 | 0x0E00 | Byte | M68010+ | 4 | MemoryAlterable |
| 0xFFC0 | 0x0E40 | Word | M68010+ | 4 | MemoryAlterable |
| 0xFFC0 | 0x0E80 | Long | M68010+ | 4 | MemoryAlterable |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | - | - | - |

Not affected.

## Privilege Level
Supervisor only. Privilege violation trap if executed in user mode.

## Addressing Modes
Only memory-alterable modes are valid:
- Address Register Indirect: (An)
- Post-increment: (An)+
- Pre-decrement: -(An)
- Displacement: (d16,An)
- Index: (d8,An,Xn)
- Absolute Short: (xxx).W
- Absolute Long: (xxx).L

## SingleStep Test Files
No SingleStep test data (68010+ instruction).

## Disassembly
Handler: `InstructionFormatter.FormatMOVES`
Tests: `DisassemblyTests.Disasm_MOVES_*`

## Edge Cases
- Address register destination: byte/word values are sign-extended to 32 bits
- Data register destination: only low byte/word replaced (upper bits preserved)
- FunctionCode is reset to 0 after the access completes (even if exception occurs via bus error)
- The extension word reserved bits (10:0) should be 0; non-zero values have undefined behavior

## Implementation File
`src/Templates/MOVES.template.cs`

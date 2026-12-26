# BKPT — Breakpoint

## Summary
Breakpoint instruction for debugging. On 68010, always generates an illegal instruction exception. On 68020+, initiates a breakpoint acknowledge bus cycle. 68010+ only.

## Syntax
```
BKPT #<vector>    ; vector = 0-7
```

## Operation
```
68010: TRAP (Illegal Instruction)
68020+: Run breakpoint acknowledge bus cycle, then execute returned opcode
        If no acknowledge: TRAP (Illegal Instruction)
```

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 1 |  vector |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| vector | 2:0 | 0-7 | Breakpoint vector number |

## Variants (mask/match table)
| Mask | Match | CPU | Base Cycles |
|------|-------|-----|-------------|
| 0xFFF8 | 0x4848 | M68010+ | 4 |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | - | - | - |

Not affected (exception processing sets new SR).

## Privilege Level
Unprivileged (but triggers exception).

## SingleStep Test Files
No SingleStep test data (68010+ instruction).

## Disassembly
Handler: `InstructionFormatter` BKPT case (inline formatting)
Tests: `DisassemblyTests.Disasm_BKPT_*`

## Edge Cases
- On 68010: always generates illegal instruction exception (no bus cycle)
- On 68020+: breakpoint acknowledge cycle uses FC=7 (CPU space)
- Current implementation: always throws IllegalInstruction (no bus cycle emulation)

## Implementation File
`src/Templates/BKPT.template.cs`

# RTD — Return and Deallocate

## Summary
Pulls the return address from the stack and adds a displacement to the stack pointer, deallocating local storage. 68010+ only.

## Syntax
```
RTD #<displacement>
```

## Operation
```
PC <- (SP); SP <- SP + 4
SP <- SP + d (sign-extended 16-bit displacement)
```

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 1 | 0 | 0 |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
|                    16-bit Displacement                         |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

## Variants (mask/match table)
| Mask | Match | CPU | Base Cycles |
|------|-------|-----|-------------|
| 0xFFFF | 0x4E74 | M68010+ | 16 |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | - | - | - |

Not affected.

## Privilege Level
Unprivileged.

## SingleStep Test Files
No SingleStep test data (68010+ instruction).

## Disassembly
Handler: `InstructionFormatter` RTD case (inline formatting)
Tests: `DisassemblyTests.Disasm_RTD_*`

## Edge Cases
- Displacement is sign-extended from 16 to 32 bits before adding to SP
- Negative displacement reduces SP (unusual but valid)
- This is the counterpart to LINK — RTD deallocates the stack frame that LINK allocated

## Implementation File
`src/Templates/RTD.template.cs`

# TRAP -- Trap

## Summary
Initiates exception processing with vector number = 32 + immediate vector (0-15).

## Syntax
```
TRAP #<vector>
```
Where vector is 0-15.

## Operation
`SSP - 4 -> SSP; PC -> (SSP); SSP - 2 -> SSP; SR -> (SSP); Vector Address -> PC`

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 0 | 0 |   Vector  |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode | 15:4 | 0x4E4 | TRAP instruction identifier |
| Vector | 3:0 | 0-15 | Trap vector number (added to 32 for exception vector) |

## Variants (mask/match table)
| Mask | Match | CPU | Base Cycles |
|------|-------|-----|-------------|
| 0xFFF0 | 0x4E40 | 000/010/020 | 34/34/20 |

## Addressing Modes
No EA -- vector is encoded in opcode bits 3:0.

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| -- | -- | -- | -- | -- |
All flags unchanged (saved in stacked SR).

## Privilege Level
User mode -- not privileged.

## Cycle Counts
| Variant | 68000 | 68010 | 68020 |
|---------|-------|-------|-------|
| TRAP #n | 34 | 34 | 20 |

## Edge Cases & Notes
- Exception vector = 32 + vector field (vectors 32-47)
- Pushes SR then PC onto supervisor stack
- Enters supervisor mode
- Commonly used for OS system calls (e.g., TRAP #15 for AmigaOS, TRAP #0-#14 for TOS/MiNT)

## SingleStep Test Files
- `TRAP.json.gz`

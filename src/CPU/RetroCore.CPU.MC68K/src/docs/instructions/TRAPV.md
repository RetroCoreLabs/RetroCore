# TRAPV -- Trap on Overflow

## Summary
If the overflow condition code (V) is set, initiates exception processing (vector 7). Otherwise does nothing.

## Syntax
```
TRAPV
```

## Operation
`If V then TRAP (vector 7)`

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 1 | 1 | 0 |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

## Variants (mask/match table)
| Mask | Match | CPU | Base Cycles |
|------|-------|-----|-------------|
| 0xFFFF | 0x4E76 | 000/010/020 | 4/4/4 (no trap) or 34/34/20 (trap taken) |

## Addressing Modes
None -- implied operation.

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| -- | -- | -- | -- | -- |
All flags unchanged.

## Privilege Level
User mode -- not privileged.

## Cycle Counts
| Condition | 68000 | 68010 | 68020 |
|-----------|-------|-------|-------|
| V clear (no trap) | 4 | 4 | 4 |
| V set (trap taken) | 34 | 34 | 20 |

## Edge Cases & Notes
- Tests the V flag and conditionally traps
- Exception vector 7 (TRAPV instruction vector)
- Used after arithmetic to detect overflow conditions

## SingleStep Test Files
- `TRAPV.json.gz`

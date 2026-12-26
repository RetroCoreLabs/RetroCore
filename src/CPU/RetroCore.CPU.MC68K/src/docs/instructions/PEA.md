# PEA — Push Effective Address

Source: `Instructions.OpPEA.cs`

## Summary
Effective address -> -(SP). Pushes the computed address (not the value) onto the stack.

## Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x4840 | Long | 6 | Control | OpPEA |

## Addressing Modes
Control only: (An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn)

## Mask Overlap
SWAP (0x4840/0xFFF8) has higher specificity and wins for DataRegDirect mode (bits 5:3 = 000). So `PEA D0` is actually `SWAP D0`.

## Condition Codes
No flags affected.

## Single-Step Test Files
- `PEA.json.gz`

## CPU Differences
- **68020+**: Extended index word format available.

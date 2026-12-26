# UNLK — Unlink

Source: `Instructions.OpUNLK.cs`

## Summary
Reverse of LINK: restore SP from An, pop An from stack.

Operation: SP <- An; An <- (SP)+

## Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xFFF8 | 0x4E58 | Long | 12 | OpUNLK |

## Addressing Modes
Fully specified mask. Register in bits 2:0.

## Condition Codes
No flags affected.

## Single-Step Test Files
- `UNLK.json.gz`

## CPU Differences
None across 68000/010/020/030.

# EXG — Exchange Registers

Source: `Instructions.OpEXG.cs`

## Summary
Exchange contents of two registers (Rx <-> Ry). Always 32-bit.

## Opcode Variants

| Mask | Match | Type | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xF1F8 | 0xC140 | Dx <-> Dy | 6 | OpEXG_DD |
| 0xF1F8 | 0xC148 | Ax <-> Ay | 6 | OpEXG_AA |
| 0xF1F8 | 0xC188 | Dx <-> Ay | 6 | OpEXG_DA |

## Addressing Modes
Fully specified mask. Registers encoded directly in opcode bits.

## Condition Codes
No flags affected.

## Single-Step Test Files
- `EXG.json.gz`

## CPU Differences
None across 68000/010/020/030.

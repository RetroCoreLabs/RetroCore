# MOVEQ — Move Quick

Source: `Instructions.OpMOVEQ.cs`

## Summary
Sign-extend 8-bit immediate (from opcode bits 7:0) to 32 bits -> Dn.

## Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xF100 | 0x7000 | Long | 4 | OpMOVEQ |

Encoding: `0111 rrr 0 dddddddd` where rrr=register, dddddddd=signed 8-bit data (-128..+127).

## Addressing Modes
Fully encoded in opcode — no EA field. Destination is always Dn.

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `MOVEQ.json.gz`

## CPU Differences
None across 68000/010/020/030.

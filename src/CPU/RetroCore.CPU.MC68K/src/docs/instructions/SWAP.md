# SWAP — Swap Register Halves

Source: `Instructions.OpSWAP.cs`

## Summary
Exchange upper and lower 16-bit halves of a data register: Dn[31:16] <-> Dn[15:0].

## Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xFFF8 | 0x4840 | Word | 4 | OpSWAP |

## Addressing Modes
Fully specified mask. Destination always Dn (bits 2:0).

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

N and Z set from 32-bit result after swap.

## Single-Step Test Files
- `SWAP.json.gz`

## CPU Differences
None across 68000/010/020/030.

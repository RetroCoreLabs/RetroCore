# EXT — Sign Extend

Source: `Instructions.OpEXT.cs`

## Summary
Sign-extend a data register: byte->word or word->long.

## Opcode Variants

| Mask | Match | Operation | Base Cycles | Handler |
|------|-------|-----------|-------------|---------|
| 0xFFF8 | 0x4880 | Byte -> Word (EXT.W) | 4 | OpEXT_Word |
| 0xFFF8 | 0x48C0 | Word -> Long (EXT.L) | 4 | OpEXT_Long |

## Addressing Modes
Fully specified mask. Destination always Dn (bits 2:0).

## Mask Overlap
Shares upper bits with MOVEM register-to-memory (0x4880/0xFFC0 and 0x48C0/0xFFC0). EXT's more specific mask (0xFFF8) wins when bits 5:3 = 000 (DataRegDirect).

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `EXT.w.json.gz`
- `EXT.l.json.gz`

## CPU Differences
- **68020+**: EXTB.L (0x49C0/0xFFF8) added — sign-extend byte directly to long (skipping word).

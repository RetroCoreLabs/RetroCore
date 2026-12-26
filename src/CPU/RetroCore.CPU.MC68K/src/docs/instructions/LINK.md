# LINK — Link and Allocate

Source: `Instructions.OpLINK.cs`

## Summary
Push An onto stack, copy SP to An, add signed displacement to SP.
Creates a stack frame for subroutine local variables.

Operation: -(SP) <- An; An <- SP; SP <- SP + displacement

## Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xFFF8 | 0x4E50 | Word | 16 | OpLINK |

## Addressing Modes
Fully specified mask. Register in bits 2:0. 16-bit signed displacement follows as extension word.

## Condition Codes
No flags affected.

## Single-Step Test Files
- `LINK.json.gz`

## CPU Differences
- **68020+**: LINK.L (0x4808/0xFFF8) added — 32-bit displacement (2 extension words).

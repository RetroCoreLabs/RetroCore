# NOP — No Operation

Source: `Instructions.OpNOP.cs`

## Summary
No operation. Advances PC by 2. Used for timing, alignment, and pipeline synchronization.

## Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xFFFF | 0x4E71 | - | 4 | OpNOP |

## Addressing Modes
None (single fully-specified opcode).

## Condition Codes
No flags affected.

## Single-Step Test Files
- `NOP.json.gz`

## CPU Differences
- **68020+**: NOP forces pipeline synchronization — all pending writes complete before next instruction fetches.

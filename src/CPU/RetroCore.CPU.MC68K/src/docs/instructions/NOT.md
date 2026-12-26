# NOT — Logical Complement (One's Complement)

Source: `Instructions/Instructions.OpNOT.cs`

## Summary
Inverts all bits of the destination operand: ~destination -> destination.

## Opcode Variants

| Mask | Match | Mnemonic | Handler | SourceEA | Base Cycles |
|------|-------|----------|---------|----------|-------------|
| 0xFFC0 | 0x4600 | NOT.B | OpNOT | DataAlterable | 4 |
| 0xFFC0 | 0x4640 | NOT.W | OpNOT | DataAlterable | 4 |
| 0xFFC0 | 0x4680 | NOT.L | OpNOT | DataAlterable | 6 |

## Addressing Modes
DataAlterable: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L.
No An, no PC-relative, no immediate.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `NOT.b.json.gz`, `NOT.w.json.gz`, `NOT.l.json.gz`

## CPU Differences
- **68000**: Standard implementation.
- **68020+**: Additional index scaling modes available.

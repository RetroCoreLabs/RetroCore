# CLR — Clear

Source: `Instructions.OpCLR.cs`

## Summary
0 -> destination. Sets Z, clears N/V/C.

## Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x4200 | Byte | 4 | DataAlterable | OpCLR_Byte |
| 0xFFC0 | 0x4240 | Word | 4 | DataAlterable | OpCLR_Word |
| 0xFFC0 | 0x4280 | Long | 6 | DataAlterable | OpCLR_Long |

## Addressing Modes
DataAlterable: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L

**NOT allowed**: An, (d16,PC), (d8,PC,Xn), #imm

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | 0 | 1 | 0 | 0 |

Always: N=0, Z=1, V=0, C=0. X unchanged.

## Single-Step Test Files
- `CLR.b.json.gz`
- `CLR.w.json.gz`
- `CLR.l.json.gz`

## CPU Differences
- **68000**: CLR reads the destination before writing zero. This means CLR on a read-only memory location will cause a bus error on the read, even though it's about to write zero. This is a known hardware quirk.
- **68010+**: CLR performs write-only (no read). Fixes the 68000 quirk.

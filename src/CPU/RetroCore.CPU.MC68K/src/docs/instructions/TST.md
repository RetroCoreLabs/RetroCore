# TST — Test an Operand

## Summary
Compares operand against zero: sets N and Z, clears V and C. X unchanged. Read-only (does not modify operand).

## Syntax
```
TST.B <ea>
TST.W <ea>
TST.L <ea>
```

## Operation
`Operand - 0` (result discarded, flags set from operand value)

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 0 | 1 | 0 |  Size |   EA Mode |  EA Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode | 15:8 | 0x4A | TST identifier |
| Size | 7:6 | 00=byte, 01=word, 10=long | Operation size |
| EA Mode | 5:3 | 0-7 | Effective address mode |
| EA Reg | 2:0 | 0-7 | Effective address register |

## Variants (mask/match table)
| Mask | Match | Size | CPU | Base Cycles |
|------|-------|------|-----|-------------|
| 0xFFC0 | 0x4A00 | Byte | M68000 | 4 |
| 0xFFC0 | 0x4A40 | Word | M68000 | 4 |
| 0xFFC0 | 0x4A80 | Long | M68000 | 4 |

## Addressing Modes

### Source EA (bits 5:0) — 68000: DataAlterable
| Mode | Notation | 68000 | 68020+ |
|------|----------|-------|--------|
| 000 reg | Dn | Yes | Yes |
| 001 reg | An | No | Yes (word/long only) |
| 010 reg | (An) | Yes | Yes |
| 011 reg | (An)+ | Yes | Yes |
| 100 reg | -(An) | Yes | Yes |
| 101 reg | (d16,An) | Yes | Yes |
| 110 reg | (d8,An,Xn) | Yes | Yes |
| 111 000 | (xxx).W | Yes | Yes |
| 111 001 | (xxx).L | Yes | Yes |
| 111 010 | (d16,PC) | No | Yes |
| 111 011 | (d8,PC,Xn) | No | Yes |
| 111 100 | #imm | No | Yes |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

- **X**: Unchanged
- **N**: Set if MSB of operand is set. Cleared otherwise.
- **Z**: Set if operand is zero. Cleared otherwise.
- **V**: Always cleared.
- **C**: Always cleared.

### Flag Computation
```csharp
FlagHelpers.SetFlagsLogic(ref cpu, value, size);
// Sets N and Z from value, clears V and C, X unchanged
```

## Privilege Level
User mode (unprivileged)

## Cycle Counts (68000)
| EA Mode | Byte | Word | Long |
|---------|------|------|------|
| Dn | 4 | 4 | 4 |
| (An) | 4+4 | 4+4 | 4+8 |
| (An)+ | 4+4 | 4+4 | 4+8 |
| -(An) | 4+6 | 4+6 | 4+10 |
| (d16,An) | 4+8 | 4+8 | 4+12 |
| (d8,An,Xn) | 4+10 | 4+10 | 4+14 |
| (xxx).W | 4+8 | 4+8 | 4+12 |
| (xxx).L | 4+12 | 4+12 | 4+16 |

## Single-Step Test Files
- `TST.b.json.gz`
- `TST.w.json.gz`
- `TST.l.json.gz`

## Edge Cases & Notes
- TST is read-only: it reads the operand but does not write back
- On 68020+, An is allowed for word/long, and PC-relative/immediate modes are added
- The 68000 manual says "Alterable Data" which is the DataAlterable composed mask

## Musashi Reference
```
tst 8  .  .  0100101000......  A+-DXWL...  U U U   4  4  2
tst 16 .  .  0100101001......  A+-DXWL...  U U U   4  4  2
tst 32 .  .  0100101010......  A+-DXWL...  U U U   4  4  2
```

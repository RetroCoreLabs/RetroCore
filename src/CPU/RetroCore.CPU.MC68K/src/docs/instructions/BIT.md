# BTST / BCHG / BCLR / BSET — Bit Manipulation Instructions

## Summary
Test, change, clear, or set a single bit in a data register or memory byte. All four instructions test the specified bit first (setting Z flag) before any modification.

- **BTST**: Test only (no modification)
- **BCHG**: Test, then toggle (invert) the bit
- **BCLR**: Test, then clear the bit to 0
- **BSET**: Test, then set the bit to 1

## Syntax

### Dynamic (bit number in Dn)
```
BTST Dn,<ea>
BCHG Dn,<ea>
BCLR Dn,<ea>
BSET Dn,<ea>
```

### Static (bit number as immediate)
```
BTST #<data>,<ea>
BCHG #<data>,<ea>
BCLR #<data>,<ea>
BSET #<data>,<ea>
```

## Operation
```
Z = ~(bit <bit number> of Destination)

BTST: (no further action)
BCHG: Toggle bit <bit number> of Destination
BCLR: Clear bit <bit number> of Destination to 0
BSET: Set bit <bit number> of Destination to 1
```

The Z flag reflects the **original** bit value before any modification:
- Bit was 0 → Z = 1
- Bit was 1 → Z = 0

## Opcode Encoding

### Dynamic Form (bit number from Dn register)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 0 | 0 | 0 |  Dn Reg   |  Op   |   EA Mode |  EA Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

| Op (bits 8:6) | Instruction |
|---------------|-------------|
| 100 | BTST |
| 101 | BCHG |
| 110 | BCLR |
| 111 | BSET |

### Static Form (bit number from immediate extension word)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |  Op |   EA Mode |  EA Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |     Bit Number (0-255)      |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

| Op (bits 7:6) | Instruction |
|---------------|-------------|
| 00 | BTST |
| 01 | BCHG |
| 10 | BCLR |
| 11 | BSET |

## Variants (mask/match table)

### Dynamic Form
| Mask | Match | Instruction | Base Cycles (Dn/mem) |
|------|-------|-------------|---------------------|
| 0xF1C0 | 0x0100 | BTST | 6 / 4+EA |
| 0xF1C0 | 0x0140 | BCHG | 8 / 8+EA |
| 0xF1C0 | 0x0180 | BCLR | 10 / 8+EA |
| 0xF1C0 | 0x01C0 | BSET | 8 / 8+EA |

### Static Form
| Mask | Match | Instruction | Base Cycles (Dn/mem) |
|------|-------|-------------|---------------------|
| 0xFFC0 | 0x0800 | BTST | 10 / 8+EA |
| 0xFFC0 | 0x0840 | BCHG | 12 / 12+EA |
| 0xFFC0 | 0x0880 | BCLR | 14 / 12+EA |
| 0xFFC0 | 0x08C0 | BSET | 12 / 12+EA |

## Addressing Modes

### Target EA
| Instruction | Dynamic EA | Static EA |
|-------------|-----------|-----------|
| BTST | Data (all except An) | Data minus Immediate |
| BCHG | DataAlterable | DataAlterable |
| BCLR | DataAlterable | DataAlterable |
| BSET | DataAlterable | DataAlterable |

### Operand Size by EA Mode
| EA Target | Bit Modulo | Operation Size |
|-----------|-----------|----------------|
| Dn (Data Register) | modulo 32 | Long (32-bit) |
| Memory (all others) | modulo 8 | Byte (8-bit) |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | * | - | - |

- **X**: Unchanged
- **N**: Unchanged
- **Z**: Set if the tested bit is zero. Cleared if the tested bit is one.
- **V**: Unchanged
- **C**: Unchanged

### Flag Computation
```csharp
// Z flag from original bit value (before any modification)
cpu.NotZFlag = (int)(value & (1u << bitNum));
```

## Privilege Level
User mode (unprivileged)

## Single-Step Test Files
- `BTST.json.gz`
- `BCHG.json.gz`
- `BCLR.json.gz`
- `BSET.json.gz`

## Edge Cases & Notes
- For register targets, the bit number is taken modulo 32 (bits 0-31 of the 32-bit register)
- For memory targets, the bit number is taken modulo 8 (bits 0-7 of the byte)
- The dynamic form allows #imm as source EA for BTST (test a bit of an immediate value) but not for BCHG/BCLR/BSET (can't modify an immediate)
- The static bit number word can be 0-255, but the modulo is always applied
- BCLR on a data register takes 10 cycles (dynamic) or 14 cycles (static), which is 2 more than BCHG/BSET — likely due to the internal clear operation timing
- For memory read-modify-write operations (BCHG/BCLR/BSET), the EA is calculated once and used for both read and write

## Musashi Reference
```
btst  8  .  .  0000...100......  A+-DXWLdxI  U U U U U   4  4  4  4  4   (dynamic, memory)
btst  32 .  .  0000...100000...  ..........  U U U U U   6  6  4  4  4   (dynamic, Dn)
btst  8  .  .  0000100000......  A+-DXWLdx.  U U U U U   8  8  4  4  4   (static, memory)
btst  32 .  .  0000100000000...  ..........  U U U U U  10 10  4  4  4   (static, Dn)
bchg  8  .  .  0000...101......  A+-DXWL...  U U U U U   8  8  4  4  4   (dynamic)
bchg  32 .  .  0000...101000...  ..........  U U U U U   8  8  4  4  4
bclr  8  .  .  0000...110......  A+-DXWL...  U U U U U   8 10  4  4  4   (dynamic)
bclr  32 .  .  0000...110000...  ..........  U U U U U  10 10  4  4  4
bset  8  .  .  0000...111......  A+-DXWL...  U U U U U   8  8  4  4  4   (dynamic)
bset  32 .  .  0000...111000...  ..........  U U U U U   8  8  4  4  4
```

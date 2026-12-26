# ROXR — Rotate with Extend Right

## Summary
Rotates all bits of the operand to the right by a specified count, with the Extend flag (X) included in the rotation. The least significant bit is rotated into X and C, while the previous X value is rotated into the most significant bit. Overflow is always cleared. The shift count may be specified as an immediate value (1-8) or in a data register (0-63 modulo 64).

## Syntax
```
ROXR.B #<count>,Dy      ; Immediate count (1-8), byte
ROXR.W #<count>,Dy      ; Immediate count (1-8), word
ROXR.L #<count>,Dy      ; Immediate count (1-8), long
ROXR.B Dx,Dy            ; Register count (Dx & 0x3F), byte
ROXR.W Dx,Dy            ; Register count (Dx & 0x3F), word
ROXR.L Dx,Dy            ; Register count (Dx & 0x3F), long
ROXR.W <ea>             ; Memory rotate by 1, word only
```

## Operation
```
Destination rotated right by count with X → Destination
LSB → X, C
old X → MSB
V ← 0 (always cleared)
```

## Opcode Encoding

### Binary Layout (Register)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 1   1   1   0 |  Count/Dx   |0 | Size  | i/r | 1   0 |  Dy   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Binary Layout (Memory)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 1   1   1   0 | 0   1   0 |0 | 1   1 |   EA Mode |  EA Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions (Register)
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode | 15:12 | 1110 | Shift/rotate instruction group |
| Count/Dx | 11:9 | 0-7 | Immediate count (0=8) or Dx register number |
| Direction | 8 | 0 | 0=right, 1=left |
| Size | 7:6 | 00=byte, 01=word, 10=long | Operation size |
| i/r | 5 | 0=immediate, 1=register | Count source |
| Type | 4:3 | 10 | 00=ASx, 01=LSx, 10=ROXx, 11=ROx |
| Dy | 2:0 | 0-7 | Destination data register |

### Field Descriptions (Memory)
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode | 15:12 | 1110 | Shift/rotate instruction group |
| Type | 11:9 | 010 | 000=ASx, 001=LSx, 010=ROXx, 011=ROx |
| Direction | 8 | 0 | 0=right, 1=left |
| Size | 7:6 | 11 | Always word for memory |
| EA Mode | 5:3 | 010-111 | Effective address mode |
| EA Reg | 2:0 | 0-7 | Effective address register |

## Variants (mask/match table)
| Mask | Match | Size | Count Source | CPU | Base Cycles (000/010/020/030/040) |
|------|-------|------|--------------|-----|----------------------------------|
| 0xF1F8 | 0xE010 | Byte | Immediate | All | 6/6/12/12/12 |
| 0xF1F8 | 0xE050 | Word | Immediate | All | 6/6/12/12/12 |
| 0xF1F8 | 0xE090 | Long | Immediate | All | 8/8/12/12/12 |
| 0xF1F8 | 0xE030 | Byte | Register | All | 6/6/12/12/12 |
| 0xF1F8 | 0xE070 | Word | Register | All | 6/6/12/12/12 |
| 0xF1F8 | 0xE0B0 | Long | Register | All | 8/8/12/12/12 |
| 0xFFC0 | 0xE4C0 | Word | 1 (memory) | All | 8/8/5/5/5 |

## Addressing Modes

### Register Modes (bits 2:0 = Dy)
Only data register direct (Dn).

### Memory Mode (bits 5:0 = EA)
| Mode Value | Mode Name | Notation | Allowed | Extension Words |
|------------|-----------|----------|---------|-----------------|
| 000 reg | Data Register Direct | Dn | ✗ | 0 |
| 001 reg | Address Register Direct | An | ✗ | 0 |
| 010 reg | Address Register Indirect | (An) | ✓ | 0 |
| 011 reg | Post-increment | (An)+ | ✓ | 0 |
| 100 reg | Pre-decrement | -(An) | ✓ | 0 |
| 101 reg | Displacement | (d16,An) | ✓ | 1 |
| 110 reg | Index | (d8,An,Xn) | ✓ | 1+ |
| 111 000 | Absolute Short | (xxx).W | ✓ | 1 |
| 111 001 | Absolute Long | (xxx).L | ✓ | 2 |
| 111 010 | PC Displacement | (d16,PC) | ✗ | 1 |
| 111 011 | PC Index | (d8,PC,Xn) | ✗ | 1+ |
| 111 100 | Immediate | #imm | ✗ | 1-2 |

**ValidEA for memory variant:** `MemoryAlterable` (all memory modes except PC-relative)

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| ✓ | ✓ | ✓ | 0 | ✓ |

- **X**: Set to the last bit rotated out of the operand. Cleared for zero rotate count.
- **N**: Set if MSB of result is set. Cleared otherwise.
- **Z**: Set if result is zero. Cleared otherwise.
- **V**: Always cleared.
- **C**: Set to the same value as X.

### Flag Computation (Musashi-style)
```csharp
// For non-zero rotate count:
cpu.XFlag = cpu.CFlag = last_bit_out << 8;  // Bit 8 encodes X and C
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = 0;  // ROXR never sets overflow

// For zero rotate count:
cpu.CFlag = cpu.XFlag;  // C gets current X value, X unchanged
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = 0;
```

## Size Variants
| Size | Suffix | Operand Width | Count Range | Notes |
|------|--------|---------------|-------------|-------|
| Byte | .B | 8 bits | 1-8 (imm), 0-63 (reg) | Count modulo 9 (8 bits + X) |
| Word | .W | 16 bits | 1-8 (imm), 0-63 (reg) | Count modulo 17 (16 bits + X), default for memory |
| Long | .L | 32 bits | 1-8 (imm), 0-63 (reg) | Count modulo 33 (32 bits + X) |

## Privilege Level
User

## Cycle Counts (Register — base + 2*shift_count)
| Size | Count Source | 68000 | 68010 | 68020/030/040 |
|------|--------------|-------|-------|---------------|
| Byte | Immediate | 6+2n | 6+2n | 12 |
| Word | Immediate | 6+2n | 6+2n | 12 |
| Long | Immediate | 8+2n | 8+2n | 12 |
| Byte | Register | 6+2n | 6+2n | 12 |
| Word | Register | 6+2n | 6+2n | 12 |
| Long | Register | 8+2n | 8+2n | 12 |

**n** = rotate count (0-63 for register, 1-8 for immediate, where immediate 0 means 8)

## Cycle Counts (Memory)
| EA Mode | 68000 | 68010 | 68020 | 68030 | 68040 |
|---------|-------|-------|-------|-------|-------|
| (An) | 8 | 8 | 5 | 5 | 5 |
| (An)+ | 8 | 8 | 5 | 5 | 5 |
| -(An) | 8 | 8 | 5 | 5 | 5 |
| (d16,An) | 12 | 12 | 6 | 6 | 6 |
| (d8,An,Xn) | 14 | 14 | 8 | 8 | 8 |
| (xxx).W | 12 | 12 | 5 | 5 | 5 |
| (xxx).L | 16 | 16 | 5 | 5 | 5 |

## Assembler Notes
- Immediate count is encoded as 0-7 in bits 11:9, where 0 represents a count of 8
- Register count uses the full 6-bit value from Dx (bits 5:0), so counts 0-63 are possible
- Effective rotation is count modulo (operand width + 1) due to X being part of rotation
- Memory rotates always rotate by exactly 1
- Memory rotates operate on word size only

## Edge Cases & Notes
- **Rotate count 0 (register)**: No rotation occurs, C flag gets current X value, X unchanged, result unchanged
- **Rotate count modulo (width+1)**: count 9 on byte = count 0, count 17 on word = count 0, count 33 on long = count 0
- **X flag included in rotation**: Unlike ROR, ROXR includes the X flag in the rotation path (9/17/33-bit rotation)
- **Difference from ROR**: ROXR includes X in the rotation; ROR does not affect X

## Musashi Reference
From m68k_in.c:
```
roxr  8  s  .  1110...000010...  ..........  U U U U U   6   6  12  12  12
roxr 16  s  .  1110...001010...  ..........  U U U U U   6   6  12  12  12
roxr 32  s  .  1110...010010...  ..........  U U U U U   8   8  12  12  12
roxr  8  r  .  1110...000110...  ..........  U U U U U   6   6  12  12  12
roxr 16  r  .  1110...001110...  ..........  U U U U U   6   6  12  12  12
roxr 32  r  .  1110...010110...  ..........  U U U U U   8   8  12  12  12
roxr 16  .  .  1110010011......  A+-DXWL...  U U U U U   8   8   5   5   5
```

## C# Metadata Cross-Reference
From `Instructionset.cs`:
- Match: 0b0100_1100_0000 (0x4C0), Mask: 0b1111_1100_0000 (0xFC0) — Memory
- Match: 0b0000_0001_0000 (0x010), Mask: 0b0001_1101_1000 (0x1D8) — Register byte
- Match: 0b0000_0101_0000 (0x050), Mask: 0b0001_1101_1000 (0x1D8) — Register word
- Match: 0b0000_1001_0000 (0x090), Mask: 0b0001_1101_1000 (0x1D8) — Register long
- ValidEA (memory): MemoryAlterable
- EAFlag: `OpSizeBits6_7` (register), `HasDestEA` (memory)
- ExtendedInfo: `ROTATION`

## Single-Step Test Files
- `ROXR.b.json.gz` — Byte operations
- `ROXR.w.json.gz` — Word operations
- `ROXR.l.json.gz` — Long operations

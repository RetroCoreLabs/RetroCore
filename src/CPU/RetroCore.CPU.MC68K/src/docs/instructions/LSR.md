# LSR — Logical Shift Right

## Summary
Shifts all bits of the operand to the right by a specified count. The least significant bit is shifted into both the Carry flag and the Extend flag. Zeroes are shifted into the most significant bit. Overflow (V flag) is always cleared. The shift count may be specified as an immediate value (1-8) or in a data register (0-63 modulo 64).

## Syntax
```
LSR.B #<count>,Dy      ; Immediate count (1-8), byte
LSR.W #<count>,Dy      ; Immediate count (1-8), word
LSR.L #<count>,Dy      ; Immediate count (1-8), long
LSR.B Dx,Dy            ; Register count (Dx & 0x3F), byte
LSR.W Dx,Dy            ; Register count (Dx & 0x3F), word
LSR.L Dx,Dy            ; Register count (Dx & 0x3F), long
LSR.W <ea>             ; Memory shift by 1, word only
```

## Operation
```
Destination >> count → Destination
LSB → C, X
0 → MSB
V ← 0 (always cleared)
```

## Opcode Encoding

### Binary Layout (Register)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 1   1   1   0 |  Count/Dx   |0 | Size  | i/r | 0   1 |  Dy   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Binary Layout (Memory)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 1   1   1   0 | 0   0   1 |0 | 1   1 |   EA Mode |  EA Reg   |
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
| Type | 4:3 | 01 | 00=ASx, 01=LSx, 10=ROXx, 11=ROx |
| Dy | 2:0 | 0-7 | Destination data register |

### Field Descriptions (Memory)
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode | 15:12 | 1110 | Shift/rotate instruction group |
| Type | 11:9 | 001 | 000=ASx, 001=LSx, 010=ROXx, 011=ROx |
| Direction | 8 | 0 | 0=right, 1=left |
| Size | 7:6 | 11 | Always word for memory |
| EA Mode | 5:3 | 010-111 | Effective address mode |
| EA Reg | 2:0 | 0-7 | Effective address register |

## Variants (mask/match table)
| Mask | Match | Size | Count Source | CPU | Base Cycles (000/010/020/030/040) |
|------|-------|------|--------------|-----|----------------------------------|
| 0xF1F8 | 0xE008 | Byte | Immediate | All | 6/6/8/8/8 |
| 0xF1F8 | 0xE048 | Word | Immediate | All | 6/6/8/8/8 |
| 0xF1F8 | 0xE088 | Long | Immediate | All | 8/8/8/8/8 |
| 0xF1F8 | 0xE028 | Byte | Register | All | 6/6/8/8/8 |
| 0xF1F8 | 0xE068 | Word | Register | All | 6/6/8/8/8 |
| 0xF1F8 | 0xE0A8 | Long | Register | All | 8/8/8/8/8 |
| 0xFFC0 | 0xE2C0 | Word | 1 (memory) | All | 8/8/6/6/6 |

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

- **X**: Set to the last bit shifted out of the operand. Unaffected for zero shift count.
- **N**: Set if MSB of result is set. Cleared otherwise.
- **Z**: Set if result is zero. Cleared otherwise.
- **V**: Always cleared (logical shift has no overflow).
- **C**: Set to the last bit shifted out of the operand. Cleared for zero shift count.

### Flag Computation (Musashi-style)
```csharp
// For non-zero shift count:
cpu.XFlag = cpu.CFlag = last_bit_out << 8;  // Bit 8 encodes C/X
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = 0;  // LSR never sets overflow

// For zero shift count:
cpu.CFlag = 0;  // C cleared, X unchanged
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = 0;
```

## Size Variants
| Size | Suffix | Operand Width | Count Range | Notes |
|------|--------|---------------|-------------|-------|
| Byte | .B | 8 bits | 1-8 (imm), 0-63 (reg) | |
| Word | .W | 16 bits | 1-8 (imm), 0-63 (reg) | Default for memory |
| Long | .L | 32 bits | 1-8 (imm), 0-63 (reg) | |

## Privilege Level
User

## Cycle Counts (Register — base + 2*shift_count)
| Size | Count Source | 68000 | 68010 | 68020/030/040 |
|------|--------------|-------|-------|--------------|
| Byte | Immediate | 6+2n | 6+2n | 8 |
| Word | Immediate | 6+2n | 6+2n | 8 |
| Long | Immediate | 8+2n | 8+2n | 8 |
| Byte | Register | 6+2n | 6+2n | 8 |
| Word | Register | 6+2n | 6+2n | 8 |
| Long | Register | 8+2n | 8+2n | 8 |

**n** = shift count (0-63 for register, 1-8 for immediate, where immediate 0 means 8)

## Cycle Counts (Memory)
| EA Mode | 68000 | 68010 | 68020 | 68030 | 68040 |
|---------|-------|-------|-------|-------|-------|
| (An) | 8 | 8 | 6 | 6 | 6 |
| (An)+ | 8 | 8 | 6 | 6 | 6 |
| -(An) | 8 | 8 | 6 | 6 | 6 |
| (d16,An) | 12 | 12 | 7 | 7 | 7 |
| (d8,An,Xn) | 14 | 14 | 9 | 9 | 9 |
| (xxx).W | 12 | 12 | 6 | 6 | 6 |
| (xxx).L | 16 | 16 | 6 | 6 | 6 |

## Assembler Notes
- Immediate count is encoded as 0-7 in bits 11:9, where 0 represents a count of 8
- Register count uses the full 6-bit value from Dx (bits 5:0), so counts 0-63 are possible
- Memory shifts always shift by exactly 1
- Memory shifts operate on word size only
- LSR is identical to ASR except zeroes (not sign bit) are shifted in from the left

## Edge Cases & Notes
- **Shift count 0 (register)**: No shift occurs, C flag is cleared, X flag unchanged
- **Shift count > operand width**: All bits shift out; result is 0
- **Difference from ASR**: Zero fill instead of sign extension
- **Common use**: Dividing unsigned values by powers of 2

## Musashi Reference
From m68k_in.c:
```
lsr  8  s  .  1110...000001...  ..........  U U U U U   6   6   4   4   4
lsr 16  s  .  1110...001001...  ..........  U U U U U   6   6   4   4   4
lsr 32  s  .  1110...010001...  ..........  U U U U U   8   8   4   4   4
lsr  8  r  .  1110...000101...  ..........  U U U U U   6   6   6   6   6
lsr 16  r  .  1110...001101...  ..........  U U U U U   6   6   6   6   6
lsr 32  r  .  1110...010101...  ..........  U U U U U   8   8   6   6   6
lsr 16  .  .  1110001011......  A+-DXWL...  U U U U U   8   8   5   5   5
```

## C# Metadata Cross-Reference
From `Instructionset.cs`:
- Match: 0b0010_1100_0000 (0x2C0), Mask: 0b1111_1100_0000 (0xFC0) — Memory
- Match: 0b0000_0000_1000 (0x008), Mask: 0b0001_1101_1000 (0x1D8) — Register byte
- Match: 0b0000_0100_1000 (0x048), Mask: 0b0001_1101_1000 (0x1D8) — Register word
- Match: 0b0000_1000_1000 (0x088), Mask: 0b0001_1101_1000 (0x1D8) — Register long
- ValidEA (memory): MemoryAlterable
- EAFlag: `OpSizeBits6_7` (register), `HasDestEA` (memory)
- ExtendedInfo: `ROTATION`

## Single-Step Test Files
- `LSR.b.json.gz` — Byte operations
- `LSR.w.json.gz` — Word operations
- `LSR.l.json.gz` — Long operations

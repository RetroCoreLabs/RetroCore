# {MNEMONIC} — {Full Name}

## Summary
One-line description of what the instruction does.

## Syntax
All valid assembly syntax forms, one per line:
```
{MNEMONIC}.B <ea>,Dn
{MNEMONIC}.W <ea>,Dn
{MNEMONIC}.L <ea>,Dn
{MNEMONIC}.B Dn,<ea>
{MNEMONIC}.W Dn,<ea>
{MNEMONIC}.L Dn,<ea>
```

## Operation
Pseudocode of the operation (e.g., `Destination + Source → Destination`)

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| . | . | . | . | Register  | Opmode  |   EA Mode |  EA Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode | 15:12 | ... | Instruction identifier |
| Register | 11:9 | 0-7 | Data/Address register number |
| Opmode | 8:6 | ... | Size and direction encoding |
| EA Mode | 5:3 | 0-7 | Effective address mode |
| EA Reg | 2:0 | 0-7 | Effective address register |

### Opmode Encoding (if applicable)
| Opmode | Size | Direction |
|--------|------|-----------|
| 000 | Byte | EA → Dn |
| 001 | Word | EA → Dn |
| 010 | Long | EA → Dn |
| 100 | Byte | Dn → EA |
| 101 | Word | Dn → EA |
| 110 | Long | Dn → EA |

### Extension Words
Number and format of extension words following the opcode, per addressing mode.

## Variants (mask/match table)
| Mask | Match | Size | Direction | CPU | Base Cycles (000/010/020) |
|------|-------|------|-----------|-----|--------------------------|
| 0x.... | 0x.... | B/W/L | ... | 000/010/020 | .../.../ ... |

## Addressing Modes

### Source EA (bits 5:0)
| Mode Value | Mode Name | Notation | Allowed | Extension Words |
|------------|-----------|----------|---------|-----------------|
| 000 reg | Data Register Direct | Dn | | 0 |
| 001 reg | Address Register Direct | An | | 0 |
| 010 reg | Address Register Indirect | (An) | | 0 |
| 011 reg | Post-increment | (An)+ | | 0 |
| 100 reg | Pre-decrement | -(An) | | 0 |
| 101 reg | Displacement | (d16,An) | | 1 |
| 110 reg | Index | (d8,An,Xn) | | 1+ |
| 111 000 | Absolute Short | (xxx).W | | 1 |
| 111 001 | Absolute Long | (xxx).L | | 2 |
| 111 010 | PC Displacement | (d16,PC) | | 1 |
| 111 011 | PC Index | (d8,PC,Xn) | | 1+ |
| 111 100 | Immediate | #imm | | 1-2 |

### Destination EA (if different from source)
| Mode Value | Mode Name | Notation | Allowed | Extension Words |
|------------|-----------|----------|---------|-----------------|
| (Same structure as above) | | | | |

### EA Encoding Examples (for assembler)
How each addressing mode encodes into the 6-bit EA field and extension words:
```
Dn        → mode=000 reg=n, no extension
An        → mode=001 reg=n, no extension
(An)      → mode=010 reg=n, no extension
(An)+     → mode=011 reg=n, no extension
-(An)     → mode=100 reg=n, no extension
(d16,An)  → mode=101 reg=n, ext: sign-extended d16
(d8,An,Xn)→ mode=110 reg=n, ext: D/A|reg|W/L|scale|0|d8
(xxx).W   → mode=111 reg=000, ext: sign-extended address
(xxx).L   → mode=111 reg=001, ext: 32-bit address (2 words)
(d16,PC)  → mode=111 reg=010, ext: sign-extended d16
(d8,PC,Xn)→ mode=111 reg=011, ext: D/A|reg|W/L|scale|0|d8
#imm      → mode=111 reg=100, ext: byte→1 word, word→1 word, long→2 words
```

### Brief Extension Word Format (68000/010)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
|D/A|  Register |W/L| 0 | 0 | 0 |       Displacement (8-bit)    |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
D/A: 0=Dn, 1=An  |  W/L: 0=sign-extended word, 1=long
```

### Full Extension Word Format (68020+)
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
|D/A|  Register |W/L| Scale |1|BS|IS|BD Size|0| I/IS              |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| ... | ... | ... | ... | ... |

Description of how each flag is computed:
- **X**: (unchanged / set as C / cleared / etc.)
- **N**: Set if MSB of result is set. Cleared otherwise.
- **Z**: Set if result is zero. Cleared otherwise.
- **V**: (formula or description)
- **C**: (formula or description)

### Flag Computation (Musashi-style)
```csharp
// How flags are computed in the emulator (for reference/verification)
cpu.NFlag = cpu.NotZFlag = (int)result;
cpu.VFlag = ...;
cpu.CFlag = cpu.XFlag = ...;
```

## Size Variants
| Size | Suffix | Operand Width | Immediate Width | Notes |
|------|--------|---------------|-----------------|-------|
| Byte | .B | 8 bits | 16-bit word (low byte used) | |
| Word | .W | 16 bits | 16-bit word | Default if no suffix |
| Long | .L | 32 bits | 32-bit long (2 words) | |

## Privilege Level
User / Supervisor / both

## Cycle Counts
| Variant | EA Mode | 68000 | 68010 | 68020 |
|---------|---------|-------|-------|-------|
| ... | Dn | ... | ... | ... |
| ... | (An) | ... | ... | ... |
| ... | (An)+ | ... | ... | ... |
| ... | -(An) | ... | ... | ... |
| ... | (d16,An) | ... | ... | ... |
| ... | (d8,An,Xn) | ... | ... | ... |
| ... | (xxx).W | ... | ... | ... |
| ... | (xxx).L | ... | ... | ... |
| ... | (d16,PC) | ... | ... | ... |
| ... | (d8,PC,Xn) | ... | ... | ... |
| ... | #imm | ... | ... | ... |

## Assembler Notes
- Size suffix determination rules
- Default size if omitted
- Special parsing rules (e.g., MOVEQ only accepts byte immediate -128..127)
- Addressing mode restrictions per variant
- Encoding ambiguity resolution (e.g., when both Abs.W and Abs.L could encode an address)

## Edge Cases & Notes
- A7 byte pre-dec/post-inc adjusts by 2
- Special behavior per CPU variant
- Known test failures or deferred edge cases
- Address error conditions

## Musashi Reference
Handler names from m68k_in.c:
```
{name} {size} {spec_proc} {spec_ea}  mask={mask} match={match}  ea_allowed={ea}  cpus={cpus}  cycles={c000},{c010},{c020}
```

## C# Metadata Cross-Reference
From `Instructionset.cs`:
- ValidEAMask: `AddressMode.XXX | ...`
- ValidEADestMask: `AddressMode.XXX | ...`
- EAFlags: `EAFlag.XXX | ...`
- CpuType: `CpuType.XXX`
- ExtendedInfo: `ExtendedInfo.XXX`

# Scc — Set According to Condition

## Summary
Tests the specified condition code. If true, sets the destination byte to 0xFF; if false, sets it to 0x00. No flags affected.

## Syntax
```
Scc <ea>
```
Where `cc` is one of: T, F, HI, LS, CC, CS, NE, EQ, VC, VS, PL, MI, GE, LT, GT, LE

Examples: `ST D0`, `SF D3`, `SNE (A0)`, `SEQ D2`

## Operation
```
If condition TRUE:  1s → Destination (0xFF)
If condition FALSE: 0s → Destination (0x00)
```

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 1 |  Condition    | 1 | 1 |   EA Mode |  EA Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode prefix | 15:12 | 0101 | Scc/DBcc/ADDQ/SUBQ group |
| Condition | 11:8 | 0-15 | Condition code (T,F,HI,LS,CC,CS,NE,EQ,VC,VS,PL,MI,GE,LT,GT,LE) |
| Size indicator | 7:6 | 11 | Distinguishes Scc from ADDQ/SUBQ (which use 00/01/10) |
| EA Mode | 5:3 | 0-7 | Effective address mode |
| EA Reg | 2:0 | 0-7 | Effective address register |

### Condition Code Table
| Code | Mnemonic | Condition |
|------|----------|-----------|
| 0000 | T | True (always) |
| 0001 | F | False (never) |
| 0010 | HI | Higher (C=0 AND Z=0) |
| 0011 | LS | Lower or Same (C=1 OR Z=1) |
| 0100 | CC | Carry Clear (C=0) |
| 0101 | CS | Carry Set (C=1) |
| 0110 | NE | Not Equal (Z=0) |
| 0111 | EQ | Equal (Z=1) |
| 1000 | VC | Overflow Clear (V=0) |
| 1001 | VS | Overflow Set (V=1) |
| 1010 | PL | Plus (N=0) |
| 1011 | MI | Minus (N=1) |
| 1100 | GE | Greater or Equal (N=V) |
| 1101 | LT | Less Than (N!=V) |
| 1110 | GT | Greater Than (N=V AND Z=0) |
| 1111 | LE | Less or Equal (N!=V OR Z=1) |

## Variants (mask/match table)
| Mask | Match | Size | CPU | Base Cycles |
|------|-------|------|-----|-------------|
| 0xF0C0 | 0x50C0 | Byte | M68000 | 4 |

Note: DBcc (mask 0xF0F8, match 0x50C8) has higher specificity and takes priority for mode=001 (address register encodings).

## Addressing Modes

### Source EA (bits 5:0) — DataAlterable
| Mode | Notation | Allowed |
|------|----------|---------|
| 000 reg | Dn | Yes |
| 001 reg | An | No (captured by DBcc) |
| 010 reg | (An) | Yes |
| 011 reg | (An)+ | Yes |
| 100 reg | -(An) | Yes |
| 101 reg | (d16,An) | Yes |
| 110 reg | (d8,An,Xn) | Yes |
| 111 000 | (xxx).W | Yes |
| 111 001 | (xxx).L | Yes |
| 111 010 | (d16,PC) | No |
| 111 011 | (d8,PC,Xn) | No |
| 111 100 | #imm | No |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | - | - | - |

No flags affected.

## Privilege Level
User mode (unprivileged)

## Cycle Counts (68000)
| EA Mode | Condition True | Condition False |
|---------|----------------|-----------------|
| Dn | 6 | 4 |
| (An) | 8+4 | 8+4 |
| (An)+ | 8+4 | 8+4 |
| -(An) | 8+6 | 8+6 |
| (d16,An) | 8+8 | 8+8 |
| (d8,An,Xn) | 8+10 | 8+10 |
| (xxx).W | 8+8 | 8+8 |
| (xxx).L | 8+12 | 8+12 |

Note: For Dn destination, true costs 2 extra cycles (6 vs 4). For memory destinations, both cases cost 8 + EA cycles.

## Single-Step Test Files
- `Scc.json.gz`

## Edge Cases & Notes
- Scc always writes a full byte: 0xFF for true, 0x00 for false
- ST (condition T) always writes 0xFF; SF (condition F) always writes 0x00
- DBcc captures mode=001 (An) encodings via higher mask specificity, so Scc never sees An destinations

## Musashi Reference
```
scc 8  .  .  0101....11......  A+-DXWL...  U U U   4  4  2
```

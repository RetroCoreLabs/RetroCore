# CHK -- Check Register Against Bounds

## Encoding

```
0100 rrr 110 mmmmmm
```

Where rrr is the data register to check and mmmmmm is the effective address of the upper bound.

| Mask   | Match  |
|--------|--------|
| 0xF1C0 | 0x4180 |

## Operation

Compares the value in data register Dn against zero and the upper bound operand. If Dn < 0 or Dn > upper bound, a CHK exception (vector 6) is generated. Word size only on 68000.

```
If Dn < 0 or Dn > Source -> CHK Exception
```

## Flags

| Flag | Effect |
|------|--------|
| X    | Not affected |
| N    | Set if Dn < 0; cleared if Dn > upper bound; undefined otherwise |
| Z    | Undefined |
| V    | Undefined |
| C    | Undefined |

## Addressing Modes

Data addressing modes for the upper bound operand:

- Dn (data register direct)
- (An) (address register indirect)
- (An)+ (postincrement)
- -(An) (predecrement)
- (d16, An) (displacement)
- (d8, An, Xn) (indexed)
- (xxx).W (absolute short)
- (xxx).L (absolute long)
- (d16, PC) (PC with displacement)
- (d8, PC, Xn) (PC indexed)
- #imm (immediate)

## Test Files

- `CHK.json.gz`

## CPU Differences

- **68000**: Word operand size only (opcode bits 8-6 = 110).
- **68020+**: Adds long operand size (opcode bits 8-6 = 100, mask 0xF1C0 / match 0x4100).

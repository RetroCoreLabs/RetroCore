# NBCD -- Negate Decimal with Extend

## Encoding

```
0100 1000 00 mmmmmm
```

Where mmmmmm is the effective address field (mode + register).

| Mask   | Match  |
|--------|--------|
| 0xFFC0 | 0x4800 |

## Operation

Subtracts the destination operand and the extend bit (X) from zero as BCD (Binary Coded Decimal), storing the result in the destination. Byte size only. Effectively computes the ten's complement (BCD negate).

`0 - Destination - X -> Destination`

## Flags

| Flag | Effect |
|------|--------|
| X    | Set to borrow out of BCD negation |
| N    | Undefined |
| Z    | Cleared if result is nonzero; unchanged otherwise (OR'd across multi-precision) |
| V    | Undefined |
| C    | Set to borrow out of BCD negation (same as X) |

## Addressing Modes

Data alterable addressing modes:

- Dn (data register direct)
- (An) (address register indirect)
- (An)+ (postincrement)
- -(An) (predecrement)
- (d16, An) (displacement)
- (d8, An, Xn) (indexed)
- (xxx).W (absolute short)
- (xxx).L (absolute long)

## Test Files

- `NBCD.json.gz`

## Known Limitations

All known MC68000 emulators (Moira, MAME/Musashi, BlastEm, Flamewing) produce incorrect carry/result values for **invalid BCD inputs** (nibble values $A-$F). This is the same industry-wide unsolved problem as ABCD/SBCD. Valid BCD inputs ($0-$9) are correct: all SingleStep test vectors pass 100%. See `KNOWN-ISSUES.md` in the package root for details.

## CPU Differences

None. Identical behavior across 68000, 68010, and 68020+.

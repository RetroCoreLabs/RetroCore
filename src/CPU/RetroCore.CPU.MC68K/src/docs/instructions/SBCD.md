# SBCD -- Subtract Decimal with Extend

## Encoding

```
1000 rrr 1 0000 R yyy
```

- R=0 (register): Dx - Dy - X -> Dx
- R=1 (memory): -(Ax) - -(Ay) - X -> -(Ax)

| Variant  | Mask   | Match  |
|----------|--------|--------|
| Register | 0xF1F8 | 0x8100 |
| Memory   | 0xF1F8 | 0x8108 |

## Operation

Subtracts the source and extend bit (X) from the destination as BCD (Binary Coded Decimal) values, storing the result in the destination. Byte size only.

`Destination - Source - X -> Destination`

## Flags

| Flag | Effect |
|------|--------|
| X    | Set to borrow out of BCD subtraction |
| N    | Undefined |
| Z    | Cleared if result is nonzero; unchanged otherwise (OR'd across multi-precision) |
| V    | Undefined |
| C    | Set to borrow out of BCD subtraction (same as X) |

## Addressing Modes

Only two forms are valid:

- **Data register direct**: `SBCD Dy, Dx`
- **Address register indirect with predecrement**: `SBCD -(Ay), -(Ax)`

No other EA modes are permitted.

## Test Files

- `SBCD.json.gz`

## Known Limitations

All known MC68000 emulators (Moira, MAME/Musashi, BlastEm, Flamewing) produce incorrect borrow counts for **invalid BCD inputs** (nibble values $A-$F). This is the same industry-wide unsolved problem as ABCD — approximately 135 input pairs out of 65,536 diverge from real silicon. Valid BCD inputs ($0-$9) are correct: all 8,065 SingleStep test vectors pass 100%. See `KNOWN-ISSUES.md` in the package root for details.

## CPU Differences

None. Identical behavior across 68000, 68010, and 68020+.

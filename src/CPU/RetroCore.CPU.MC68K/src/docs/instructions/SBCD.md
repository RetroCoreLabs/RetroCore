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

For **invalid BCD inputs** (nibble values $A-$F) the borrow is not always the one of the chip. This emulator corrects each digit with the rule for valid BCD, as for ABCD; approximately 135 input pairs out of 65,536 differ from the real chip. The M68000 Family Programmer's Reference Manual (page 4-170) gives no rule for such digits, and no other document that does was found. Valid BCD inputs ($0-$9) are correct: all 8,065 SingleStep test vectors pass. See `KNOWN-ISSUES.md` in the package root for details.

## CPU Differences

None. Identical behavior across 68000, 68010, and 68020+.

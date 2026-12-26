# ABCD -- Add Decimal with Extend

## Encoding

```
1100 rrr 1 0000 R yyy
```

- R=0 (register): Dy + Dx + X -> Dx
- R=1 (memory): -(Ay) + -(Ax) + X -> -(Ax)

| Variant  | Mask   | Match  |
|----------|--------|--------|
| Register | 0xF1F8 | 0xC100 |
| Memory   | 0xF1F8 | 0xC108 |

## Operation

Adds the source and destination operands as BCD (Binary Coded Decimal) values along with the extend bit (X), storing the result in the destination. Byte size only.

`Destination + Source + X -> Destination`

## Flags

| Flag | Effect |
|------|--------|
| X    | Set to carry out of BCD addition |
| N    | Undefined |
| Z    | Cleared if result is nonzero; unchanged otherwise (OR'd across multi-precision) |
| V    | Undefined |
| C    | Set to carry out of BCD addition (same as X) |

## Addressing Modes

Only two forms are valid:

- **Data register direct**: `ABCD Dy, Dx`
- **Address register indirect with predecrement**: `ABCD -(Ay), -(Ax)`

No other EA modes are permitted.

## Test Files

- `ABCD.json.gz`

## Known Limitations

All known MC68000 emulators (Moira, MAME/Musashi, BlastEm, Flamewing) produce incorrect carry counts for **invalid BCD inputs** (nibble values $A-$F). For ABCD with X=0, real hardware reports $5AFC (23,292) carries across all 256x256 inputs, but all emulators produce $5C0A (23,562) — a difference of 270 (135 input pairs x2 for register+memory). Valid BCD inputs ($0-$9) are correct: all 8,065 SingleStep test vectors pass 100%. See `KNOWN-ISSUES.md` in the package root for details.

## CPU Differences

None. Identical behavior across 68000, 68010, and 68020+.

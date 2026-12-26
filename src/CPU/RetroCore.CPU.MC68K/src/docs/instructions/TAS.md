# TAS -- Test and Set

## Encoding

```
0100 1010 11 mmmmmm
```

Where mmmmmm is the effective address field (mode + register).

| Mask   | Match  |
|--------|--------|
| 0xFFC0 | 0x4AC0 |

## Operation

Tests the byte operand and sets the condition codes accordingly, then sets bit 7 of the operand. The entire operation is performed as an indivisible read-modify-write bus cycle, making it useful for multiprocessor synchronization. Byte size only.

```
Destination tested -> condition codes
1 -> bit 7 of Destination
```

## Flags

| Flag | Effect |
|------|--------|
| X    | Not affected |
| N    | Set if bit 7 of operand is set before modification; cleared otherwise |
| Z    | Set if operand is zero before modification; cleared otherwise |
| V    | Always cleared |
| C    | Always cleared |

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

- `TAS.json.gz`

## CPU Differences

None in encoding or flag behavior. However, the indivisible read-modify-write cycle behavior can differ based on the bus implementation. On some systems (notably the Sega Mega Drive/Genesis), the TAS memory write may not complete correctly due to bus arbitration quirks.

# RESET -- Reset External Devices

## Encoding

```
0100 1110 0111 0000
```

Fixed encoding: 0x4E70.

| Mask   | Match  |
|--------|--------|
| 0xFFFF | 0x4E70 |

## Operation

Asserts the RESET line on the processor bus for 124 clock cycles, resetting all external devices. The processor state is not affected. This is a privileged instruction; executing it in user mode causes a privilege violation exception.

## Flags

| Flag | Effect |
|------|--------|
| X    | Not affected |
| N    | Not affected |
| Z    | Not affected |
| V    | Not affected |
| C    | Not affected |

## Addressing Modes

None. This is an inherent (no operand) instruction.

## Test Files

- `RESET.json.gz`

## CPU Differences

None. Identical behavior across 68000, 68010, and 68020+. Always requires supervisor privilege.

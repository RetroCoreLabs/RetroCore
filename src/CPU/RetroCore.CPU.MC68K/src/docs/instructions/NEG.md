# NEG Family — Negate

Covers: NEG, NEGX
Source: `Instructions.OpNEG.cs`

## NEG — Negate

### Summary
0 - destination -> destination (two's complement negation).

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x4400 | Byte | 4 | DataAlterable | OpNEG |
| 0xFFC0 | 0x4440 | Word | 4 | DataAlterable | OpNEG |
| 0xFFC0 | 0x4480 | Long | 6 | DataAlterable | OpNEG |

### Addressing Modes
DataAlterable: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

C and X: set if result is non-zero, cleared if zero.

### Single-Step Test Files
- `NEG.b.json.gz`
- `NEG.w.json.gz`
- `NEG.l.json.gz`

### CPU Differences
None across 68000/010/020/030.

---

## NEGX — Negate with Extend

### Summary
0 - destination - X -> destination.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x4000 | Byte | 4 | DataAlterable | OpNEGX |
| 0xFFC0 | 0x4040 | Word | 4 | DataAlterable | OpNEGX |
| 0xFFC0 | 0x4080 | Long | 6 | DataAlterable | OpNEGX |

### Addressing Modes
DataAlterable: same as NEG.

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | *(special) | * | * |

Z flag: cleared if non-zero, **unchanged** if zero (multi-precision support).

### Single-Step Test Files
- `NEGX.b.json.gz`
- `NEGX.w.json.gz`
- `NEGX.l.json.gz`

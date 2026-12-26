# MUL — Multiply

Covers: MULU, MULS
Source: `Instructions.OpMUL.cs`

## MULU — Unsigned Multiply

### Summary
Source(16-bit unsigned) x Dn(16-bit unsigned) -> Dn(32-bit result).

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0xC0C0 | Word | 54 | Data | OpMULU |

### Addressing Modes
Data: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn), #imm
**NOT allowed**: An

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

N and Z set from 32-bit result.

### Single-Step Test Files
- `MULU.w.json.gz`

### CPU Differences
- **68000/010**: Word multiply only (16x16->32). Cycle count varies based on source value (38 base + 2 per set bit).
- **68020+**: MULU.L added — 32x32->32 or 32x32->64 (result in Dh:Dl register pair).

---

## MULS — Signed Multiply

### Summary
Source(16-bit signed) x Dn(16-bit signed) -> Dn(32-bit signed result).

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0xC1C0 | Word | 54 | Data | OpMULS |

### Addressing Modes
Same as MULU: Data (all except An).

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

### Single-Step Test Files
- `MULS.w.json.gz`

### CPU Differences
- **68020+**: MULS.L added — 32x32->32 or 32x32->64.

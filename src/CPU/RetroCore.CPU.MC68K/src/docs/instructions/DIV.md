# DIV — Divide

Covers: DIVU, DIVS
Source: `Instructions.OpDIV.cs`

## DIVU — Unsigned Divide

### Summary
Dn(32-bit) / Source(16-bit) -> Dn (low word = quotient, high word = remainder).
Division by zero triggers trap. Overflow (quotient > 16 bits) sets V, Dn unchanged.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0x80C0 | Word | 140 | Data | OpDIVU |

### Addressing Modes
Data: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn), #imm
**NOT allowed**: An

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | 0 |

On overflow: V set, N and Z undefined, register unchanged.

### Single-Step Test Files
- `DIVU.w.json.gz`

### CPU Differences
- **68000/010**: Word divide only (32/16->16r16). 140 cycles max.
- **68020+**: DIVU.L added — 32/32->32 or 64/32->32r32 (quotient:remainder in Dq:Dr).

---

## DIVS — Signed Divide

### Summary
Dn(32-bit signed) / Source(16-bit signed) -> Dn (low word = quotient, high word = remainder).

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0x81C0 | Word | 158 | Data | OpDIVS |

### Addressing Modes
Same as DIVU: Data (all except An).

### Condition Codes
Same as DIVU.

### Special Cases
- **0x80000000 / -1 = 0**: Musashi-compatible behavior. Result is 0, all flags cleared.
- **Overflow**: quotient outside signed 16-bit range (-32768..32767) -> V set, register unchanged.

### Single-Step Test Files
- `DIVS.w.json.gz`

### CPU Differences
- **68020+**: DIVS.L added — 32/32->32 or 64/32->32r32.

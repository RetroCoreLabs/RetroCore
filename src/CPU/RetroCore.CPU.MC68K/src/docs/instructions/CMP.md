# CMP Family — Compare

Covers: CMP, CMPA, CMPI, CMPM
Source: `Instructions.OpCMP.cs`

## CMP — Compare

### Summary
Dn - source -> cc (flags only, result discarded). X flag NOT affected.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0xB000 | Byte | 4 | Data | OpCMP |
| 0xF1C0 | 0xB040 | Word | 4 | All | OpCMP |
| 0xF1C0 | 0xB080 | Long | 6 | All | OpCMP |

### Addressing Modes
- **Byte**: Data (all except An)
- **Word/Long**: All 12 modes

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | * |

### Single-Step Test Files
- `CMP.b.json.gz`
- `CMP.w.json.gz`
- `CMP.l.json.gz`

### CPU Differences
- **68000**: Byte disallows An source.
- **68020+**: Same rules. Extended index word format available.

---

## CMPA — Compare Address

### Summary
An - source -> cc. Word sources sign-extended. Always 32-bit comparison.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0xB0C0 | Word | 6 | All | OpCMPA |
| 0xF1C0 | 0xB1C0 | Long | 6 | All | OpCMPA |

### Addressing Modes
All 12 EA modes valid for both sizes.

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | * |

### Single-Step Test Files
- `CMPA.w.json.gz`
- `CMPA.l.json.gz`

---

## CMPI — Compare Immediate

### Summary
Destination - #imm -> cc.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x0C00 | Byte | 8 | DataAlterable | OpCMPI |
| 0xFFC0 | 0x0C40 | Word | 8 | DataAlterable | OpCMPI |
| 0xFFC0 | 0x0C80 | Long | 14 | DataAlterable | OpCMPI |

### Addressing Modes
DataAlterable: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | * |

### Single-Step Test Files
- `CMPI.b.json.gz`
- `CMPI.w.json.gz`
- `CMPI.l.json.gz`

### CPU Differences
- **68020+**: CMPI also allows PC-relative modes (PCDisp, PCIndex added to valid EA).

---

## CMPM — Compare Memory

### Summary
(Ay)+ - (Ax)+ -> cc. Post-increments both address registers.

### Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xF1F8 | 0xB108 | Byte | 12 | OpCMPM |
| 0xF1F8 | 0xB148 | Word | 12 | OpCMPM |
| 0xF1F8 | 0xB188 | Long | 20 | OpCMPM |

### Addressing Modes
Fully specified mask. Only post-increment mode: (Ay)+, (Ax)+.

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | * | * |

### Single-Step Test Files
- `CMPM.b.json.gz`
- `CMPM.w.json.gz`
- `CMPM.l.json.gz`

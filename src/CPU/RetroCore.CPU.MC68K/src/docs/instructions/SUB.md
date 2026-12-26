# SUB Family — Subtract Binary

Covers: SUB, SUBA, SUBI, SUBQ, SUBX
Source: `Instructions.OpSUB.cs`

## SUB — Subtract Binary

### Summary
EA-to-register: Dn - source -> Dn. Register-to-EA: destination - Dn -> destination.

### Opcode Variants

| Mask | Match | Size | Direction | Base Cycles | SourceEA | Handler |
|------|-------|------|-----------|-------------|----------|---------|
| 0xF1C0 | 0x9000 | Byte | ea -> Dn | 4 | Data | OpSUB |
| 0xF1C0 | 0x9040 | Word | ea -> Dn | 4 | All | OpSUB |
| 0xF1C0 | 0x9080 | Long | ea -> Dn | 6 | All | OpSUB |
| 0xF1C0 | 0x9100 | Byte | Dn -> ea | 8 | MemoryAlterable | OpSUB |
| 0xF1C0 | 0x9140 | Word | Dn -> ea | 8 | MemoryAlterable | OpSUB |
| 0xF1C0 | 0x9180 | Long | Dn -> ea | 12 | MemoryAlterable | OpSUB |

### Addressing Modes
Same as ADD: Byte source disallows An. Word/Long allow all. Register-to-EA direction: MemoryAlterable only.

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

### Single-Step Test Files
- `SUB.b.json.gz`
- `SUB.w.json.gz`
- `SUB.l.json.gz`

### CPU Differences
Same as ADD across all CPU levels.

---

## SUBA — Subtract Address

### Summary
An - Source -> An. Word sources sign-extended. No flags affected.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0x90C0 | Word | 8 | All | OpSUBA |
| 0xF1C0 | 0x91C0 | Long | 6 | All | OpSUBA |

### Addressing Modes
All 12 EA modes valid.

### Condition Codes
No flags affected.

### Single-Step Test Files
- `SUBA.w.json.gz`
- `SUBA.l.json.gz`

---

## SUBI — Subtract Immediate

### Summary
Destination - #imm -> destination.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x0400 | Byte | 8 | DataAlterable | OpSUBI |
| 0xFFC0 | 0x0440 | Word | 8 | DataAlterable | OpSUBI |
| 0xFFC0 | 0x0480 | Long | 16 | DataAlterable | OpSUBI |

### Addressing Modes
DataAlterable: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

### Single-Step Test Files
- `SUBI.b.json.gz`
- `SUBI.w.json.gz`
- `SUBI.l.json.gz`

---

## SUBQ — Subtract Quick

### Summary
Destination - #data(1-8) -> destination. An destination: no flags, always long.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0x5100 | Byte | 4 | Alterable | OpSUBQ |
| 0xF1C0 | 0x5140 | Word | 4 | Alterable | OpSUBQ |
| 0xF1C0 | 0x5180 | Long | 8 | Alterable | OpSUBQ |

### Addressing Modes
All alterable modes (includes An).

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

Exception: An destination -> no flags affected.

### Single-Step Test Files
- `SUBQ.b.json.gz`
- `SUBQ.w.json.gz`
- `SUBQ.l.json.gz`

---

## SUBX — Subtract Extended

### Summary
Destination - Source - X -> Destination. Register or memory pre-decrement.

### Opcode Variants

| Mask | Match | Size | Base Cycles | Handler |
|------|-------|------|-------------|---------|
| 0xF1F0 | 0x9100 | Byte | 4 | OpSUBX |
| 0xF1F0 | 0x9140 | Word | 4 | OpSUBX |
| 0xF1F0 | 0x9180 | Long | 8 | OpSUBX |

### Addressing Modes
Fully specified mask. Two forms only: Dy,Dx or -(Ay),-(Ax) (selected by bit 3).

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | *(special) | * | * |

Z flag: cleared if non-zero, unchanged if zero (multi-precision support).

### Single-Step Test Files
- `SUBX.b.json.gz`
- `SUBX.w.json.gz`
- `SUBX.l.json.gz`

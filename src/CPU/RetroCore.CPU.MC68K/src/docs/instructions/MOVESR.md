# MOVE SR/CCR/USP — Status Register Moves

Covers: MOVE to CCR, MOVE from SR, MOVE to SR, MOVE to/from USP
Source: `Instructions.OpMOVESR.cs`

## MOVE to CCR

### Summary
Source (low byte) -> CCR (lower 5 bits of SR).

### Opcode Variants
| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x44C0 | Word | 12 | Data | OpMOVE_ToCCR |

### Addressing Modes (source)
Data: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn), #imm

### Condition Codes
All flags set from source operand.

### Single-Step Test Files
- `MOVEtoCCR.json.gz`

---

## MOVE from SR

### Summary
SR -> Destination (word).

### Opcode Variants
| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x40C0 | Word | 6 | DataAlterable | OpMOVE_FromSR |

### Addressing Modes (destination)
DataAlterable: Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L

### Condition Codes
No flags affected (reads current SR).

### Single-Step Test Files
- `MOVEfromSR.json.gz`

### CPU Differences
- **68000**: UNPRIVILEGED — can be executed in user mode.
- **68010+**: PRIVILEGED — user mode causes privilege violation trap. Use MOVE from CCR (0x42C0) for unprivileged access to condition codes.

---

## MOVE to SR

### Summary
Source -> SR. Privileged instruction.

### Opcode Variants
| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x46C0 | Word | 12 | Data | OpMOVE_ToSR |

### Addressing Modes (source)
Data: all modes except An.

### Condition Codes
Entire SR replaced from source operand (all flags set from source).

### Single-Step Test Files
- `MOVEtoSR.json.gz`

### CPU Differences
- **All CPUs**: Always privileged. User mode -> privilege violation trap.

---

## MOVE to/from USP

### Summary
Transfer between An and User Stack Pointer. Privileged.

### Opcode Variants
| Mask | Match | Direction | Base Cycles | Handler |
|------|-------|-----------|-------------|---------|
| 0xFFF8 | 0x4E60 | An -> USP | 4 | OpMOVE_ToUSP |
| 0xFFF8 | 0x4E68 | USP -> An | 4 | OpMOVE_FromUSP |

### Addressing Modes
Fully specified mask. Register encoded in bits 2:0.

### Condition Codes
No flags affected.

### Single-Step Test Files
- `MOVEtoUSP.json.gz`
- `MOVEfromUSP.json.gz`

### CPU Differences
- **All CPUs**: Always privileged.

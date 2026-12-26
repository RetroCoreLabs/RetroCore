# ADD Family — Add Binary

Covers: ADD, ADDA, ADDI, ADDQ, ADDX
Source: `Instructions.OpADD.cs`

## ADD — Add Binary

### Summary
EA-to-register: Dn + source -> Dn. Register-to-EA: destination + Dn -> destination.

### Opcode Variants

| Mask | Match | Size | Direction | Base Cycles | SourceEA | Handler |
|------|-------|------|-----------|-------------|----------|---------|
| 0xF1C0 | 0xD000 | Byte | ea -> Dn | 4 | Data | OpADD |
| 0xF1C0 | 0xD040 | Word | ea -> Dn | 4 | All | OpADD |
| 0xF1C0 | 0xD080 | Long | ea -> Dn | 6 | All | OpADD |
| 0xF1C0 | 0xD100 | Byte | Dn -> ea | 8 | MemoryAlterable | OpADD |
| 0xF1C0 | 0xD140 | Word | Dn -> ea | 8 | MemoryAlterable | OpADD |
| 0xF1C0 | 0xD180 | Long | Dn -> ea | 12 | MemoryAlterable | OpADD |

### Addressing Modes

**EA-to-register (source):**
| Mode | Byte | Word | Long |
|------|------|------|------|
| Dn | Y | Y | Y |
| An | - | Y | Y |
| (An) | Y | Y | Y |
| (An)+ | Y | Y | Y |
| -(An) | Y | Y | Y |
| (d16,An) | Y | Y | Y |
| (d8,An,Xn) | Y | Y | Y |
| (xxx).W | Y | Y | Y |
| (xxx).L | Y | Y | Y |
| (d16,PC) | Y | Y | Y |
| (d8,PC,Xn) | Y | Y | Y |
| #imm | Y | Y | Y |

**Register-to-EA (destination):**
| Mode | Byte | Word | Long |
|------|------|------|------|
| (An) | Y | Y | Y |
| (An)+ | Y | Y | Y |
| -(An) | Y | Y | Y |
| (d16,An) | Y | Y | Y |
| (d8,An,Xn) | Y | Y | Y |
| (xxx).W | Y | Y | Y |
| (xxx).L | Y | Y | Y |

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

### Single-Step Test Files
- `ADD.b.json.gz` — byte variants
- `ADD.w.json.gz` — word variants
- `ADD.l.json.gz` — long variants

### CPU Differences
- **68000**: Byte source disallows An (address register direct). Word/Long allow all.
- **68010**: Same as 68000.
- **68020+**: Same EA rules. Additional index scaling modes available via extended index word format.

---

## ADDA — Add Address

### Summary
Source + An -> An. Word sources sign-extended to 32-bit. No flags affected.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0xD0C0 | Word | 8 | All | OpADDA |
| 0xF1C0 | 0xD1C0 | Long | 6 | All | OpADDA |

### Addressing Modes
All 12 EA modes valid for both word and long.

### Condition Codes
No flags affected (X, N, Z, V, C all unchanged).

### Single-Step Test Files
- `ADDA.w.json.gz`
- `ADDA.l.json.gz`

### CPU Differences
None across 68000/010/020/030.

---

## ADDI — Add Immediate

### Summary
#imm + destination -> destination.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xFFC0 | 0x0600 | Byte | 8 | DataAlterable | OpADDI |
| 0xFFC0 | 0x0640 | Word | 8 | DataAlterable | OpADDI |
| 0xFFC0 | 0x0680 | Long | 16 | DataAlterable | OpADDI |

### Addressing Modes (destination)
| Mode | Allowed |
|------|---------|
| Dn | Y |
| An | - |
| (An) | Y |
| (An)+ | Y |
| -(An) | Y |
| (d16,An) | Y |
| (d8,An,Xn) | Y |
| (xxx).W | Y |
| (xxx).L | Y |
| (d16,PC) | - |
| (d8,PC,Xn) | - |
| #imm | - |

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

### Single-Step Test Files
- `ADDI.b.json.gz`
- `ADDI.w.json.gz`
- `ADDI.l.json.gz`

### CPU Differences
- **68020+**: ADDI to CCR/SR also available.

---

## ADDQ — Add Quick

### Summary
#data(1-8) + destination -> destination. When dest is An: no flags affected, always operates as long.

### Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0x5000 | Byte | 4 | Alterable | OpADDQ |
| 0xF1C0 | 0x5040 | Word | 4 | Alterable | OpADDQ |
| 0xF1C0 | 0x5080 | Long | 8 | Alterable | OpADDQ |

### Addressing Modes (destination)
All alterable modes: Dn, An, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |

Exception: An destination -> no flags affected.

### Single-Step Test Files
- `ADDQ.b.json.gz`
- `ADDQ.w.json.gz`
- `ADDQ.l.json.gz`

### CPU Differences
None across 68000/010/020/030.

---

## ADDX — Add Extended

### Summary
Destination + Source + X -> Destination. Supports register-to-register (Dy,Dx) or memory-to-memory (-(Ay),-(Ax)).

### Opcode Variants

| Mask | Match | Size | Base Cycles | Handler | Note |
|------|-------|------|-------------|---------|------|
| 0xF1F0 | 0xD100 | Byte | 4 | OpADDX | Bit 3: 0=Dn,Dn 1=-(An),-(An) |
| 0xF1F0 | 0xD140 | Word | 4 | OpADDX | |
| 0xF1F0 | 0xD180 | Long | 8 | OpADDX | |

### Addressing Modes
No EA don't-care bits (mask 0xF1F0 is fully specified). Only two forms:
- Data register to data register: Dy, Dx
- Memory pre-decrement: -(Ay), -(Ax)

### Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | *(special) | * | * |

**Z flag special**: Cleared if result is non-zero, **unchanged** if result is zero. This supports multi-precision arithmetic — Z remains set only if ALL parts are zero.

### Single-Step Test Files
- `ADDX.b.json.gz`
- `ADDX.w.json.gz`
- `ADDX.l.json.gz`

### CPU Differences
None across 68000/010/020/030.

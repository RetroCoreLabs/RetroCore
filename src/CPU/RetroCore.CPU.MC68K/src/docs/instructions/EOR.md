# EOR — Exclusive OR / EORI — Exclusive OR Immediate

Source: `Instructions/Instructions.OpEOR.cs`

## Summary
- **EOR**: Exclusive OR between data register source and destination EA.
- **EORI**: Exclusive OR between immediate value and destination.
- **EORI to CCR**: XOR immediate byte with CCR (not privileged).
- **EORI to SR**: XOR immediate word with SR (privileged).

Unlike AND/OR, EOR only has register-to-EA direction (Dn is always the source).

## Opcode Variants

| Mask | Match | Mnemonic | Handler | SourceEA | Direction | Base Cycles |
|------|-------|----------|---------|----------|-----------|-------------|
| 0xF1C0 | 0xB100 | EOR.B | OpEOR | DataAlterable | reg-to-ea | 4 |
| 0xF1C0 | 0xB140 | EOR.W | OpEOR | DataAlterable | reg-to-ea | 4 |
| 0xF1C0 | 0xB180 | EOR.L | OpEOR | DataAlterable | reg-to-ea | 8 |
| 0xFFC0 | 0x0A00 | EORI.B | OpEORI | DataAlterable | imm-to-ea | 8 |
| 0xFFC0 | 0x0A40 | EORI.W | OpEORI | DataAlterable | imm-to-ea | 8 |
| 0xFFC0 | 0x0A80 | EORI.L | OpEORI | DataAlterable | imm-to-ea | 16 |
| 0xFFFF | 0x0A3C | EORI CCR | OpEORI_CCR | — | imm-to-CCR | 20 |
| 0xFFFF | 0x0A7C | EORI SR | OpEORI_SR | — | imm-to-SR | 20 |

## Addressing Modes

**EOR Dn,ea:** Destination = DataAlterable (Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L).
**EORI:** Destination = DataAlterable.

Note: EOR shares opcode space 0xB with CMP/CMPM. Bit 8 of the opmode field distinguishes: opmode 0xx = CMP, opmode 1xx = EOR.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `EOR.b.json.gz`, `EOR.w.json.gz`, `EOR.l.json.gz`
- `EORI.b.json.gz`, `EORI.w.json.gz`, `EORI.l.json.gz`
- `EORItoCCR.json.gz`, `EORItoSR.json.gz`

## CPU Differences
- **68000**: Standard implementation.
- **68020+**: Additional index scaling modes available.

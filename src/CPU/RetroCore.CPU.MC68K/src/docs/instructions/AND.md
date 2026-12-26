# AND — Logical AND / ANDI — AND Immediate

Source: `Instructions/Instructions.OpAND.cs`

## Summary
- **AND**: Logical AND between EA source and data register, or between data register and EA destination.
- **ANDI**: Logical AND between immediate value and destination.
- **ANDI to CCR**: AND immediate byte with CCR (not privileged).
- **ANDI to SR**: AND immediate word with SR (privileged).

## Opcode Variants

| Mask | Match | Mnemonic | Handler | SourceEA | Direction | Base Cycles |
|------|-------|----------|---------|----------|-----------|-------------|
| 0xF1C0 | 0xC000 | AND.B | OpAND | Data | ea-to-reg | 4 |
| 0xF1C0 | 0xC040 | AND.W | OpAND | Data | ea-to-reg | 4 |
| 0xF1C0 | 0xC080 | AND.L | OpAND | Data | ea-to-reg | 6 |
| 0xF1C0 | 0xC100 | AND.B | OpAND | MemoryAlterable | reg-to-ea | 8 |
| 0xF1C0 | 0xC140 | AND.W | OpAND | MemoryAlterable | reg-to-ea | 8 |
| 0xF1C0 | 0xC180 | AND.L | OpAND | MemoryAlterable | reg-to-ea | 12 |
| 0xFFC0 | 0x0200 | ANDI.B | OpANDI | DataAlterable | imm-to-ea | 8 |
| 0xFFC0 | 0x0240 | ANDI.W | OpANDI | DataAlterable | imm-to-ea | 8 |
| 0xFFC0 | 0x0280 | ANDI.L | OpANDI | DataAlterable | imm-to-ea | 16 |
| 0xFFFF | 0x023C | ANDI CCR | OpANDI_CCR | — | imm-to-CCR | 20 |
| 0xFFFF | 0x027C | ANDI SR | OpANDI_SR | — | imm-to-SR | 20 |

## Addressing Modes

**AND ea-to-Dn:** Source = Data (all modes except An).
**AND Dn-to-ea:** Destination = MemoryAlterable.
**ANDI:** Destination = DataAlterable.

Unlike ADD, AND does NOT allow An as source for any size.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `AND.b.json.gz`, `AND.w.json.gz`, `AND.l.json.gz`
- `ANDI.b.json.gz`, `ANDI.w.json.gz`, `ANDI.l.json.gz`
- `ANDItoCCR.json.gz`, `ANDItoSR.json.gz`

## CPU Differences
- **68000**: All sizes, no An source. ANDI to SR is privileged.
- **68020+**: Additional index scaling modes available.

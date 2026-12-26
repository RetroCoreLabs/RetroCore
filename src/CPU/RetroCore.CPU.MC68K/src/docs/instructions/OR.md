# OR — Logical OR / ORI — OR Immediate

Source: `Instructions/Instructions.OpOR.cs`

## Summary
- **OR**: Logical OR between EA source and data register, or between data register and EA destination.
- **ORI**: Logical OR between immediate value and destination.
- **ORI to CCR**: OR immediate byte with CCR (not privileged).
- **ORI to SR**: OR immediate word with SR (privileged).

## Opcode Variants

| Mask | Match | Mnemonic | Handler | SourceEA | Direction | Base Cycles |
|------|-------|----------|---------|----------|-----------|-------------|
| 0xF1C0 | 0x8000 | OR.B | OpOR | Data | ea-to-reg | 4 |
| 0xF1C0 | 0x8040 | OR.W | OpOR | Data | ea-to-reg | 4 |
| 0xF1C0 | 0x8080 | OR.L | OpOR | Data | ea-to-reg | 6 |
| 0xF1C0 | 0x8100 | OR.B | OpOR | MemoryAlterable | reg-to-ea | 8 |
| 0xF1C0 | 0x8140 | OR.W | OpOR | MemoryAlterable | reg-to-ea | 8 |
| 0xF1C0 | 0x8180 | OR.L | OpOR | MemoryAlterable | reg-to-ea | 12 |
| 0xFFC0 | 0x0000 | ORI.B | OpORI | DataAlterable | imm-to-ea | 8 |
| 0xFFC0 | 0x0040 | ORI.W | OpORI | DataAlterable | imm-to-ea | 8 |
| 0xFFC0 | 0x0080 | ORI.L | OpORI | DataAlterable | imm-to-ea | 16 |
| 0xFFFF | 0x003C | ORI CCR | OpORI_CCR | — | imm-to-CCR | 20 |
| 0xFFFF | 0x007C | ORI SR | OpORI_SR | — | imm-to-SR | 20 |

## Addressing Modes

**OR ea-to-Dn:** Source = Data (all modes except An).
**OR Dn-to-ea:** Destination = MemoryAlterable.
**ORI:** Destination = DataAlterable.

## Condition Codes

| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `OR.b.json.gz`, `OR.w.json.gz`, `OR.l.json.gz`
- `ORI.b.json.gz`, `ORI.w.json.gz`, `ORI.l.json.gz`
- `ORItoCCR.json.gz`, `ORItoSR.json.gz`

## CPU Differences
- **68000**: All sizes, no An source. ORI to SR is privileged.
- **68020+**: Additional index scaling modes available.

# MOVEP — Move Peripheral

Source: `Instructions.OpMOVEP.cs`

## Summary
Transfer between data register and alternating memory bytes (for 8-bit peripheral I/O mapped at even or odd addresses).

## Opcode Variants

| Mask | Match | Size | Direction | Base Cycles | Handler |
|------|-------|------|-----------|-------------|---------|
| 0xF1F8 | 0x0108 | Word | mem->reg | 16 | OpMOVEP_Word_MemToReg |
| 0xF1F8 | 0x0148 | Long | mem->reg | 24 | OpMOVEP_Long_MemToReg |
| 0xF1F8 | 0x0188 | Word | reg->mem | 16 | OpMOVEP_Word_RegToMem |
| 0xF1F8 | 0x01C8 | Long | reg->mem | 24 | OpMOVEP_Long_RegToMem |

## Addressing Modes
Fully specified mask. Always uses (d16,An) addressing — displacement follows as extension word.
- Word: reads/writes bytes at An+d16 and An+d16+2
- Long: reads/writes bytes at An+d16, An+d16+2, An+d16+4, An+d16+6

## Condition Codes
No flags affected.

## Single-Step Test Files
- `MOVEP.w.json.gz`
- `MOVEP.l.json.gz`

## CPU Differences
- **68000/010/020/030**: Standard behavior.
- **68040**: MOVEP emulated (not hardware-accelerated).
- **68060**: MOVEP removed — generates unimplemented instruction exception.

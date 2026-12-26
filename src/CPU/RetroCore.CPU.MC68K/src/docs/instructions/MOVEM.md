# MOVEM — Move Multiple Registers

Source: `Instructions.OpMOVEM.cs`

## Summary
Transfer multiple registers to/from memory via a 16-bit register mask (extension word).

## Opcode Variants

| Mask | Match | Size | Direction | Base Cycles | SourceEA | Handler |
|------|-------|------|-----------|-------------|----------|---------|
| 0xFFF8 | 0x48A0 | Word | reg->mem (pre-dec) | 8 | (fully specified) | OpMOVEM_Word_RegToMem_PD |
| 0xFFC0 | 0x4880 | Word | reg->mem | 8 | ControlAlterable | OpMOVEM_Word_RegToMem |
| 0xFFF8 | 0x48E0 | Long | reg->mem (pre-dec) | 8 | (fully specified) | OpMOVEM_Long_RegToMem_PD |
| 0xFFC0 | 0x48C0 | Long | reg->mem | 8 | ControlAlterable | OpMOVEM_Long_RegToMem |
| 0xFFF8 | 0x4C98 | Word | mem->reg (post-inc) | 12 | (fully specified) | OpMOVEM_Word_MemToReg_PI |
| 0xFFC0 | 0x4C80 | Word | mem->reg | 12 | Control | OpMOVEM_Word_MemToReg |
| 0xFFF8 | 0x4CD8 | Long | mem->reg (post-inc) | 12 | (fully specified) | OpMOVEM_Long_MemToReg_PI |
| 0xFFC0 | 0x4CC0 | Long | mem->reg | 12 | Control | OpMOVEM_Long_MemToReg |

## Register List Bit Order
- **Normal** (reg-to-mem, mem-to-reg): bit 0=D0, bit 1=D1, ..., bit 7=D7, bit 8=A0, ..., bit 15=A7
- **Pre-decrement** (reg-to-mem -(An)): REVERSED — bit 0=A7, bit 1=A6, ..., bit 15=D0

## Addressing Modes
- **Register-to-memory**: ControlAlterable — (An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L. Plus pre-decrement -(An) via 0xFFF8 mask variants.
- **Memory-to-register**: Control — (An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn). Plus post-increment (An)+ via 0xFFF8 mask variants.

## Condition Codes
No flags affected.

## Single-Step Test Files
- `MOVEM.w.json.gz`
- `MOVEM.l.json.gz`

## CPU Differences
- **68000**: Word transfers to registers are sign-extended to 32 bits.
- **68020+**: When loading registers from memory, the address register used for the EA is updated with the value from memory if it appears in the register list (differs from 68000 behavior where the incremented EA value is used).

## Mask Overlap Notes
EXT.W (0x4880/0xFFF8) and EXT.L (0x48C0/0xFFF8) share upper bits with MOVEM register-to-memory. EXT's more specific mask (0xFFF8) wins for DataRegDirect mode (bits 5:3 = 000).

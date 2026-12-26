# RTS — Return from Subroutine / RTE — Return from Exception / RTR — Return and Restore

Source: `Instructions.OpRTS.cs`

## Summary
- **RTS**: Pop 32-bit PC from stack.
- **RTE**: Pop SR and PC from stack (supervisor only). Restores full SR including privilege level.
- **RTR**: Pop CCR and PC from stack. Only restores condition codes, not supervisor byte.

## Opcode Variants

| Mask | Match | Mnemonic | Handler | Base Cycles |
|------|-------|----------|---------|-------------|
| 0xFFFF | 0x4E75 | RTS | OpRTS | 16 |
| 0xFFFF | 0x4E73 | RTE | OpRTE | 20 |
| 0xFFFF | 0x4E77 | RTR | OpRTR | 20 |

## Addressing Modes
None (all fully specified opcodes).

## Condition Codes

| Instruction | X | N | Z | V | C |
|-------------|---|---|---|---|---|
| RTS | - | - | - | - | - |
| RTE | * | * | * | * | * |
| RTR | * | * | * | * | * |

RTE restores ALL of SR (including supervisor, trace, interrupt mask).
RTR restores only CCR (lower 5 bits); supervisor byte unchanged.

## Stack Frame Layouts

### RTS
```
SP+0: Return Address (32-bit)
SP after: SP + 4
```

### RTR
```
SP+0: CCR (16-bit, only low byte used)
SP+2: Return Address (32-bit)
SP after: SP + 6
```

### RTE — 68000
```
SP+0: Status Register (16-bit)
SP+2: Return Address (32-bit)
SP after: SP + 6
```

### RTE — 68010/020+ Format 0 (Normal)
```
SP+0: Status Register (16-bit)
SP+2: Return Address (32-bit)
SP+6: Format/Vector Word (16-bit, format = top 4 bits)
SP after: SP + 8
```

### RTE — 68020+ Format 2 (Trap)
```
SP+0: Status Register
SP+2: Return Address
SP+6: Format/Vector Word
SP+8: Instruction Address (32-bit)
SP after: SP + 12
```

## Single-Step Test Files
- `RTS.json.gz` (when available)
- `RTE.json.gz` (when available)
- `RTR.json.gz` (when available)

## CPU Differences
- **68000**: RTE pops simple 3-word frame (SR + PC).
- **68010+**: RTE reads format nibble from stacked format/vector word. Supports format 0 and 8 (bus error).
- **68020+**: Adds format 1 (throwaway) and format 2 (trap frame). Format 1 processes the next frame.
- **RTE is privileged** — causes privilege violation exception if called from user mode.
- **RTR is NOT privileged** — can be called from user mode (only restores CCR, not SR system byte).

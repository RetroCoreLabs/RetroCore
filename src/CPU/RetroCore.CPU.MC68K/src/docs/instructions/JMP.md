# JMP — Jump / JSR — Jump to Subroutine

Source: `Instructions.OpJMP.cs`

## Summary
JMP: Set PC to effective address. JSR: Push return address to stack, then set PC to EA.

## Opcode Variants

| Mask | Match | Mnemonic | Handler | Base Cycles |
|------|-------|----------|---------|-------------|
| 0xFFC0 | 0x4EC0 | JMP | OpJMP | 4+ |
| 0xFFC0 | 0x4E80 | JSR | OpJSR | 12+ |

## Addressing Modes
Control addressing only (SourceEA = ValidEA.Control):

| Mode | Allowed | JMP Cycles | JSR Cycles |
|------|---------|-----------|------------|
| (An) | Yes | 8 | 16 |
| (d16,An) | Yes | 10 | 18 |
| (d8,An,Xn) | Yes | 14 | 22 |
| (xxx).W | Yes | 10 | 18 |
| (xxx).L | Yes | 12 | 20 |
| (d16,PC) | Yes | 10 | 18 |
| (d8,PC,Xn) | Yes | 14 | 22 |
| Dn | No | — | — |
| An | No | — | — |
| (An)+ | No | — | — |
| -(An) | No | — | — |
| #imm | No | — | — |

## Condition Codes
No flags affected.

## JSR Operation
1. Compute effective address
2. Push return address (current PC after instruction) to stack (SP -= 4)
3. Set PC = effective address

Important: EA is computed BEFORE push (matters when EA uses A7).

## Single-Step Test Files
- `JMP.json.gz` (when available)
- `JSR.json.gz` (when available)

## CPU Differences
- **68020+**: Full extension word format in index modes.

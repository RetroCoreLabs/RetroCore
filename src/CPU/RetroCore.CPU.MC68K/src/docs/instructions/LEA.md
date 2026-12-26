# LEA — Load Effective Address

Source: `Instructions.OpLEA.cs`

## Summary
Effective address -> An (loads the computed address, not the value at that address).

## Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | Handler |
|------|-------|------|-------------|----------|---------|
| 0xF1C0 | 0x41C0 | Long | 4 | Control | OpLEA |

## Addressing Modes
Control only:
| Mode | Allowed |
|------|---------|
| Dn | **NO** |
| An | **NO** |
| (An) | Y |
| (An)+ | **NO** |
| -(An) | **NO** |
| (d16,An) | Y |
| (d8,An,Xn) | Y |
| (xxx).W | Y |
| (xxx).L | Y |
| (d16,PC) | Y |
| (d8,PC,Xn) | Y |
| #imm | **NO** |

## Condition Codes
No flags affected.

## Single-Step Test Files
- `LEA.json.gz`

## CPU Differences
- **68020+**: Extended index word format available for (d8,An,Xn) and (d8,PC,Xn) modes, allowing base/outer displacement and index suppression.

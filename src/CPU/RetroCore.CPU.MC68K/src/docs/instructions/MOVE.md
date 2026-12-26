# MOVE — Move Data

Covers: MOVE, MOVEA
Source: `Instructions.OpMOVE.cs`

## Summary
Source -> Destination. When destination is An, becomes MOVEA (word sign-extends, no flags).

## Encoding
Unique among 68K instructions: destination EA field is REVERSED.
- Source: mode = bits 5:3, register = bits 2:0
- Destination: register = bits 11:9, mode = bits 8:6

## Opcode Variants

| Mask | Match | Size | Base Cycles | SourceEA | DestEA | Handler |
|------|-------|------|-------------|----------|--------|---------|
| 0xF000 | 0x1000 | Byte | 4 | Data | DataAlterable | OpMOVE |
| 0xF000 | 0x2000 | Long | 4 | All | Alterable | OpMOVE |
| 0xF000 | 0x3000 | Word | 4 | All | Alterable | OpMOVE |

Note: Size encoding is non-standard: 01=byte, 10=long, 11=word (NOT the usual 00/01/10).

## Addressing Modes

### Source EA
| Mode | Byte | Word | Long |
|------|------|------|------|
| Dn | Y | Y | Y |
| An | **NO** | Y | Y |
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

### Destination EA
| Mode | Byte | Word | Long |
|------|------|------|------|
| Dn | Y | Y | Y |
| An | - | Y (MOVEA) | Y (MOVEA) |
| (An) | Y | Y | Y |
| (An)+ | Y | Y | Y |
| -(An) | Y | Y | Y |
| (d16,An) | Y | Y | Y |
| (d8,An,Xn) | Y | Y | Y |
| (xxx).W | Y | Y | Y |
| (xxx).L | Y | Y | Y |
| (d16,PC) | **NO** | **NO** | **NO** |
| (d8,PC,Xn) | **NO** | **NO** | **NO** |
| #imm | **NO** | **NO** | **NO** |

## MOVEA Behavior
When destination mode = An (address register direct):
- **MOVEA.W**: source word is sign-extended to 32 bits -> An
- **MOVEA.L**: source long copied directly -> An
- **No flags affected** (unlike regular MOVE)
- MOVEA.B does NOT exist (byte+An destination is illegal)

## Condition Codes (MOVE, not MOVEA)
| X | N | Z | V | C |
|---|---|---|---|---|
| - | * | * | 0 | 0 |

## Single-Step Test Files
- `MOVE.b.json.gz` — byte variants (all source/dest EA combos)
- `MOVE.w.json.gz` — word variants (includes MOVEA.W)
- `MOVE.l.json.gz` — long variants (includes MOVEA.L)

## CPU Differences
- **68000**: Standard behavior as documented.
- **68010**: Same MOVE behavior. (MOVE from SR privilege change is in MOVESR.md)
- **68020+**: Extended index word format available for index addressing modes.

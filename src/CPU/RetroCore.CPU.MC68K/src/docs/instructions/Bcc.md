# Bcc — Branch Conditionally (includes BRA, BSR)

Source: `Instructions.OpBcc.cs`

## Summary
Conditional branch using 16 condition codes. BRA (always) and BSR (subroutine call) are
special cases with condition T(0) and F(1) respectively.

Displacement relative to PC+2 (address after opcode word).

## Opcode Variants

| Mask | Match | Mnemonic | Handler | Base Cycles |
|------|-------|----------|---------|-------------|
| 0xFF00 | 0x6000 | BRA | OpBRA | 10 |
| 0xFF00 | 0x6100 | BSR | OpBSR | 18 |
| 0xF000 | 0x6000 | Bcc | OpBcc | 10 (taken) / 8-12 (not-taken) |

## Displacement Encoding

| Low byte | Size | Extension |
|----------|------|-----------|
| 0x01-0xFE | Byte (.B) | None — sign-extended 8-bit displacement |
| 0x00 | Word (.W) | 16-bit signed displacement follows |
| 0xFF | Long (.L) | 68020+ only: 32-bit displacement follows. On 68000: treated as -1 byte displacement |

## Condition Codes (bits 11:8)

| Code | Mnemonic | Condition |
|------|----------|-----------|
| 0 | T (BRA) | Always |
| 1 | F (BSR) | Branch to subroutine |
| 2 | HI | !C AND !Z |
| 3 | LS | C OR Z |
| 4 | CC/HS | !C |
| 5 | CS/LO | C |
| 6 | NE | !Z |
| 7 | EQ | Z |
| 8 | VC | !V |
| 9 | VS | V |
| A | PL | !N |
| B | MI | N |
| C | GE | N == V |
| D | LT | N != V |
| E | GT | !Z AND (N == V) |
| F | LE | Z OR (N != V) |

## Addressing Modes
None (displacement encoded in opcode/extension words).

## Flags
No flags affected by any branch instruction.

## BSR Operation
1. Push return address (address after full BSR instruction) to stack
2. Branch to target address

## Cycle Counts (68000)

| Variant | Taken | Not-taken |
|---------|-------|-----------|
| Bcc.B | 10 | 8 |
| Bcc.W | 10 | 12 |
| BRA | 10 | N/A (always taken) |
| BSR | 18 | N/A (always taken) |

## Single-Step Test Files
- `Bcc.json.gz` (when available)
- `BRA.json.gz` (when available)
- `BSR.json.gz` (when available)

## CPU Differences
- **68020+**: Bcc.L / BRA.L / BSR.L added — 32-bit displacement when low byte = 0xFF.
- **68000/010**: Low byte 0xFF is a regular -1 byte displacement, NOT 32-bit.

# DBcc — Test Condition, Decrement, and Branch

## Summary
Tests condition code. If true: no action (fall through). If false: decrement Dn.W; if Dn.W != -1, branch to target; else fall through. No flags affected. Only lower 16 bits of Dn are modified.

## Syntax
```
DBcc Dn,<label>
```
Where `cc` is one of: T, F, HI, LS, CC, CS, NE, EQ, VC, VS, PL, MI, GE, LT, GT, LE

Common aliases: `DBRA` = `DBF` (always decrement and branch)

Examples: `DBF D0,$1000`, `DBNE D3,$0FF2`, `DBEQ D7,$1006`

## Operation
```
If condition TRUE:
    PC += 2 (skip displacement word, fall through)
If condition FALSE:
    Dn[15:0] = Dn[15:0] - 1
    If Dn[15:0] != -1 (0xFFFF):
        PC = PC + displacement (branch)
    Else:
        PC += 2 (counter expired, fall through)
```

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 1 |  Condition    | 1 | 1 | 0 | 0 | 1 |  Dn Reg   |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
|               16-bit signed displacement                        |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| Opcode prefix | 15:12 | 0101 | Scc/DBcc/ADDQ/SUBQ group |
| Condition | 11:8 | 0-15 | Condition code |
| Fixed | 7:3 | 11001 | Distinguishes DBcc from Scc (mode=001 = An register) |
| Dn Reg | 2:0 | 0-7 | Data register for counter |
| Displacement | ext word | signed 16-bit | Branch offset relative to extension word address |

### Displacement Calculation
Target address = (address of displacement word) + sign-extended displacement

In emulator terms: `target = (PC_before_fetch - 2) + disp16` where PC points past the displacement word after FetchWord.

## Variants (mask/match table)
| Mask | Match | Size | CPU | Base Cycles |
|------|-------|------|-----|-------------|
| 0xF0F8 | 0x50C8 | Word | M68000 | 12 |

## Addressing Modes
DBcc has no EA field — it always operates on a data register (Dn) and a 16-bit displacement. The register is encoded in bits 2:0.

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | - | - | - |

No flags affected.

## Privilege Level
User mode (unprivileged)

## Cycle Counts (68000)
| Outcome | Cycles |
|---------|--------|
| Condition true (fall through, no decrement) | 12 |
| Condition false, counter not expired (branch) | 10 |
| Condition false, counter expired (fall through) | 14 |

## Single-Step Test Files
- `DBcc.json.gz`

## Edge Cases & Notes
- Only the lower 16 bits of Dn are decremented. Upper 16 bits remain unchanged.
- The counter range is 0 to 65535 (unsigned interpretation). The loop executes counter+1 times: counter goes from initial value down to -1 (0xFFFF).
- DBT (condition always true) never decrements — always falls through immediately.
- DBF (DBRA) always decrements — the "always false" condition means it always checks the counter.
- Displacement is relative to the extension word address (address + 2), not the opcode address.
- DBcc has higher mask specificity (0xF0F8) than Scc (0xF0C0), so it correctly captures mode=001 register encodings that would otherwise match Scc.

## Musashi Reference
```
dbcc 16  .  .  0101....11001...  ..........  U U U  12 12  6  (condition true)
dbf  16  .  .  0101000111001...  ..........  U U U  12 12  6  (special: always false)
dbt  16  .  .  0101000011001...  ..........  U U U  12 12  6  (special: always true)
```

# STOP -- Load Status Register and Stop

## Summary
Loads an immediate value into the status register and halts the processor. Execution resumes on the next interrupt, trace, or reset.

## Syntax
```
STOP #<data>
```

## Operation
`Immediate Data -> SR; STOP`

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 0 |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```
Followed by one extension word containing the new SR value.

## Variants (mask/match table)
| Mask | Match | CPU | Base Cycles |
|------|-------|-----|-------------|
| 0xFFFF | 0x4E72 | 000/010/020 | 4/4/4 |

## Addressing Modes
None -- immediate word follows the opcode.

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| * | * | * | * | * |
All flags set from immediate data word.

## Privilege Level
Supervisor only. Causes privilege violation trap if executed in user mode.

## Cycle Counts
| Variant | 68000 | 68010 | 68020 |
|---------|-------|-------|-------|
| STOP #imm | 4 | 4 | 4 |

## Edge Cases & Notes
- Privileged instruction -- privilege violation if not in supervisor mode
- CPU halts after loading SR from immediate
- Execution resumes when an interrupt of sufficient priority arrives
- The immediate value sets ALL of SR including supervisor bit, trace bit, and interrupt mask
- If trace bit is set in the immediate value, a trace exception occurs before the processor enters the stopped state

## SingleStep Test Files
- `STOP.json.gz`

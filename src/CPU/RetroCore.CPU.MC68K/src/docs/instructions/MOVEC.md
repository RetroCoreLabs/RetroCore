# MOVEC — Move Control Register

## Summary
Moves data between a control register (Rc) and a general register (Dn/An). Privileged instruction (68010+). Always a 32-bit transfer even if the control register has fewer implemented bits. Unimplemented bits read as zeros.

## Syntax
```
MOVEC Rc,Rn    ; Control register to general register
MOVEC Rn,Rc    ; General register to control register
```

## Operation
```
If Supervisor State
  Then Rc -> Rn or Rn -> Rc
Else TRAP (Privilege Violation)
```

## Opcode Encoding

### Binary Layout
```
15  14  13  12  11  10   9   8   7   6   5   4   3   2   1   0
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
| 0 | 1 | 0 | 0 | 1 | 1 | 1 | 0 | 0 | 1 | 1 | 1 | 1 | 0 | 1 | dr|
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
|A/D|   Register    |              Control Register Code         |
+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+---+
```

### Field Descriptions
| Field | Bits | Values | Meaning |
|-------|------|--------|---------|
| dr | 0 | 0=cr->reg, 1=reg->cr | Direction |
| A/D | 15 (ext) | 0=Dn, 1=An | General register type |
| Register | 14:12 (ext) | 0-7 | General register number |
| Control Register | 11:0 (ext) | see below | Control register code |

## Variants (mask/match table)
| Mask | Match | Direction | CPU | Cycles (68010/020+) |
|------|-------|-----------|-----|---------------------|
| 0xFFFE | 0x4E7A | Rc -> Rn | M68010+ | 12 / 6 |
| 0xFFFE | 0x4E7B | Rn -> Rc | M68010+ | 10 / 12 |

## Control Register Codes

### 68010+ Registers
| Code | Register | Width | Write Mask | Notes |
|------|----------|-------|------------|-------|
| 0x000 | SFC | 3 bits | 0x07 | Source Function Code — selects address space for MOVES reads |
| 0x001 | DFC | 3 bits | 0x07 | Destination Function Code — selects address space for MOVES writes |
| 0x800 | USP | 32 bits | none | User Stack Pointer — OS manipulates during context switches |
| 0x801 | VBR | 32 bits | none | Vector Base Register — exception vector address = VBR + (vector * 4) |

### 68020+ Registers
| Code | Register | Width | Write Mask | Notes |
|------|----------|-------|------------|-------|
| 0x002 | CACR | varies | 0x0F (020) / 0x3313 (030) | Cache Control — CE/C bits are write-only (read as 0) |
| 0x802 | CAAR | 32 bits | none | Cache Address — targets specific cache lines (020/030 only, removed in 040) |
| 0x803 | MSP | 32 bits | none | Master Stack Pointer — M-bit aware (if M=1: writes A7; if M=0: writes MSP) |
| 0x804 | ISP | 32 bits | none | Interrupt Stack Pointer — M-bit aware (if M=0: writes A7; if M=1: writes SSP) |

### Function Code Values (SFC/DFC)
| FC2:FC0 | Value | Address Space |
|---------|-------|---------------|
| 000 | 0 | Reserved |
| 001 | 1 | User Data Space |
| 010 | 2 | User Program Space |
| 011 | 3 | Reserved/IO Data Space (Sun-2 CPU-layer device access) |
| 100 | 4 | Reserved |
| 101 | 5 | Supervisor Data Space |
| 110 | 6 | Supervisor Program Space |
| 111 | 7 | CPU Space (interrupt/breakpoint/coprocessor acknowledge) |

### CACR Bit Definitions

**68020 CACR** (mask 0x000F):
| Bit | Name | R/W | Description |
|-----|------|-----|-------------|
| 0 | E | R/W | Enable Cache |
| 1 | F | R/W | Freeze Cache |
| 2 | CE | W | Clear Entry (self-clears, reads as 0) |
| 3 | C | W | Clear Cache (self-clears, reads as 0) |

**68030 CACR** (kept: 0x3313):
| Bit | Name | R/W | Description |
|-----|------|-----|-------------|
| 0 | EI | R/W | Enable Instruction Cache |
| 1 | FI | R/W | Freeze Instruction Cache |
| 2 | CEI | W | Clear Entry in I-Cache (reads as 0) |
| 3 | CI | W | Clear Instruction Cache (reads as 0) |
| 4 | IBE | R/W | Instruction Cache Burst Enable |
| 8 | ED | R/W | Enable Data Cache |
| 9 | FD | R/W | Freeze Data Cache |
| 10 | CED | W | Clear Entry in D-Cache (reads as 0) |
| 11 | CD | W | Clear Data Cache (reads as 0) |
| 12 | DBE | R/W | Data Cache Burst Enable |
| 13 | WA | R/W | Write Allocate |

## Condition Codes
| X | N | Z | V | C |
|---|---|---|---|---|
| - | - | - | - | - |

Not affected.

## Privilege Level
Supervisor only. Privilege violation trap if executed in user mode.

## SingleStep Test Files
No SingleStep test data (68010+ instruction, SingleStep validates 68000 only).

## Disassembly
Handler: `InstructionFormatter.FormatMOVEC`
Tests: `DisassemblyTests.Disasm_MOVEC_*`

## Edge Cases
- SFC/DFC: only lower 3 bits are used when writing (masked with 0x07); upper 29 bits ignored
- SFC/DFC: reads return only lower 3 bits, upper bits always zero
- CACR: write-only bits (CE/C on 68020, CEI/CI/CED/CD on 68030) self-clear after action, read as 0
- CACR read mask: 0x03 on 68020 (only E and F persist), 0x3313 on 68030. Amiga Kickstart tells a 68030 from a 68020 by FD, bit 9, which it writes and reads back
- Invalid control register code for the CPU level: IllegalInstruction trap
- MSP/ISP: behavior depends on M flag in SR (68020+ Master/Interrupt stack selection)
- VBR: cleared to 0 on RESET (68000-compatible vector table at address 0)

## Implementation File
`src/Templates/MOVEC.template.cs`

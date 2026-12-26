# EA Mode Audit: 68000 vs 68020+ Differences

Audit date: 2026-03-22
Source of truth: `E:\Dev\Emulators\68k\Musashi\m68k_in.c` (TABLE_BODY, lines 382-899)
RetroCore templates: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K\src\Templates\`

## Musashi EA Column Legend

Position in 10-character EA string `A+-DXWLdxI`:
- A = (An) address indirect
- `+` = (An)+ post-increment
- `-` = -(An) pre-decrement
- D = (d16,An) displacement
- X = (d8,An,Xn) index
- W = (xxx).W absolute short
- L = (xxx).L absolute long
- d = (d16,PC) PC displacement
- x = (d8,PC,Xn) PC index
- I = #imm immediate

A dot `.` in any position means that mode is NOT allowed.

## ValidEA Mapping

| Musashi EA string   | ValidEA equivalent            |
|---------------------|-------------------------------|
| `A+-DXWLdxI`       | `Data` (all except An)        |
| `A+-DXWL...`       | `MemoryAlterable`             |
| `A..DXWLdx.`       | `Control`                     |
| `A..DXWL...`       | `ControlAlterable`            |
| `A+-DXWLdx.`       | `Data & ~Immediate`           |
| `..........`       | No EA filtering / fixed mask  |

---

## SECTION 1: Instructions with DIFFERENT EA Modes Between 68000 and 68020+

### 1.1 TST - Test an Operand

**Musashi table:**
| Size | EA string   | CPU modes     | Notes |
|------|-------------|---------------|-------|
| 8    | `A+-DXWL...` | `U U U U U` | 68000: memory alterable + Dn |
| 8    | pcdi (fixed)  | `. . U U U` | 68020+: adds PC displacement |
| 8    | pcix (fixed)  | `. . U U U` | 68020+: adds PC index |
| 8    | i (fixed)     | `. . U U U` | 68020+: adds immediate |
| 16   | `A+-DXWL...` | `U U U U U` | 68000: memory alterable + Dn |
| 16   | a (fixed)     | `. . U U U` | 68020+: adds address register |
| 16   | pcdi (fixed)  | `. . U U U` | 68020+: adds PC displacement |
| 16   | pcix (fixed)  | `. . U U U` | 68020+: adds PC index |
| 16   | i (fixed)     | `. . U U U` | 68020+: adds immediate |
| 32   | `A+-DXWL...` | `U U U U U` | 68000: memory alterable + Dn |
| 32   | a (fixed)     | `. . U U U` | 68020+: adds address register |
| 32   | pcdi (fixed)  | `. . U U U` | 68020+: adds PC displacement |
| 32   | pcix (fixed)  | `. . U U U` | 68020+: adds PC index |
| 32   | i (fixed)     | `. . U U U` | 68020+: adds immediate |

**68000 EA:** `DataAlterable` (Dn + memory alterable = Dn, (An), (An)+, -(An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L)
**68020 EA (byte):** `Data` (adds PC-relative and immediate, but NOT An for byte)
**68020 EA (word/long):** `All` (adds An, PC-relative, and immediate)

**RetroCore current:**
```
68000 byte:  DataAlterable  -- CORRECT
68000 word:  DataAlterable  -- CORRECT
68000 long:  DataAlterable  -- CORRECT
68020 word:  All            -- CORRECT
68020 long:  All            -- CORRECT
```

**BUG: TST.B 68020 attribute is MISSING.**
The template has no `[Opcode(..., Cpu = CpuLevel.M68020, ...)]` for Match = 0x4A00 (byte).
On 68020+, TST.B should accept PC-relative and immediate modes (but NOT An).
Need to add: `[Opcode(Mask = 0xFFC0, Match = 0x4A00, Mnemonic = "TST", Cpu = CpuLevel.M68020, BaseCycles = 4, SourceEA = ValidEA.Data)]`

**Status: BUG - Missing 68020 TST.B attribute**

---

### 1.2 CMPI - Compare Immediate

**Musashi table:**
| Size | EA string   | CPU modes     | Notes |
|------|-------------|---------------|-------|
| 8    | `A+-DXWL...` | `U U U U U` | 68000: data alterable |
| 8    | pcdi (fixed)  | `. . U U U` | 68020+: adds PC displacement |
| 8    | pcix (fixed)  | `. . U U U` | 68020+: adds PC index |
| 16   | `A+-DXWL...` | `U U U U U` | 68000: data alterable |
| 16   | pcdi (fixed)  | `. . U U U` | 68020+: adds PC displacement |
| 16   | pcix (fixed)  | `. . U U U` | 68020+: adds PC index |
| 32   | `A+-DXWL...` | `U U U U U` | 68000: data alterable |
| 32   | pcdi (fixed)  | `. . U U U` | 68020+: adds PC displacement |
| 32   | pcix (fixed)  | `. . U U U` | 68020+: adds PC index |

**68000 EA:** `DataAlterable` (Dn + memory alterable)
**68020 EA:** `DataAlterable | PCDisp | PCIndex` (adds PC-relative)

**RetroCore current:**
```
68000 byte:  DataAlterable  -- CORRECT
68000 word:  DataAlterable  -- CORRECT
68000 long:  DataAlterable  -- CORRECT
68020:       (no attribute) -- BUG
```

**BUG: All three CMPI 68020 attributes are MISSING.**
On 68020+, CMPI should accept PC-relative modes in addition to DataAlterable.
Need to add:
```
[Opcode(Mask = 0xFFC0, Match = 0x0C00, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
[Opcode(Mask = 0xFFC0, Match = 0x0C40, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
[Opcode(Mask = 0xFFC0, Match = 0x0C80, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 14, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
```

**Status: BUG - Missing 68020 CMPI attributes (all three sizes)**

---

### 1.3 CHK - Check Register Against Bounds

**Musashi table:**
| Size | EA string    | CPU modes     | Notes |
|------|-------------|---------------|-------|
| 16   | `A+-DXWLdxI` | `U U U U U` | 68000: Data EA |
| 32   | `A+-DXWLdxI` | `. . U U U` | 68020+: adds CHK.L |

**RetroCore current:**
```
CHK.W 68000: SourceEA = ValidEA.Data  -- CORRECT
CHK.L 68020: (no attribute)           -- BUG
```

**BUG: CHK.L (32-bit) 68020 attribute is MISSING.**
Musashi shows CHK.L (opcode 0100 rrr 100 mmm MMM, match 0x4100) exists on 68020+.
Need to add:
```
[Opcode(Mask = 0xF1C0, Match = 0x4100, Mnemonic = "CHK", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.Data)]
```
Also need handler logic to distinguish CHK.W (opmode=110) from CHK.L (opmode=100) inside the handler.

**Status: BUG - Missing 68020 CHK.L attribute + handler needs size awareness**

---

### 1.4 TST.W/TST.L An - Address Register Direct

**Already covered in section 1.1.** The 68020 word/long attributes correctly use `ValidEA.All` which includes An. Verified correct.

---

### 1.5 MOVE from SR - Privilege Change

**Musashi table:**
| Operation        | CPU modes     | Notes |
|------------------|---------------|-------|
| move frs (to EA) | `U S S S S`  | User on 68000, Supervisor on 68010+ |

**RetroCore current:**
```
68000: SourceEA = DataAlterable, no privilege check  -- CORRECT
68010: SourceEA = DataAlterable, privilege check      -- CORRECT
```

**Status: CORRECT (already has separate handlers)**

---

### 1.6 MOVE from CCR - 68010+ Only

**Musashi table:**
| Operation          | CPU modes     | Notes |
|--------------------|---------------|-------|
| move frc (from CCR) | `. U U U U` | 68010+ only, not on 68000 |

**RetroCore current:**
```
68010+: SourceEA = DataAlterable  -- CORRECT
```

**Status: CORRECT**

---

## SECTION 2: Instructions That Are 68020+ Only (New Instructions)

These instructions only exist on 68020+. Verified they have correct Cpu = CpuLevel.M68020:

| Instruction | RetroCore Has | EA Correct vs Musashi | Notes |
|-------------|---------------|----------------------|-------|
| BFCHG       | Yes (M68020)  | Yes: `ControlAlterable \| DataReg` matches `A..DXWL...` + Dn | |
| BFCLR       | Yes (M68020)  | Yes: same as BFCHG | |
| BFSET       | Yes (M68020)  | Yes: same as BFCHG | |
| BFINS       | Yes (M68020)  | Yes: same as BFCHG | |
| BFTST       | Yes (M68020)  | Yes: `Control \| DataReg` matches `A..DXWLdx.` + Dn | |
| BFEXTU      | Yes (M68020)  | Yes: same as BFTST | |
| BFEXTS      | Yes (M68020)  | Yes: same as BFTST | |
| BFFFO       | Yes (M68020)  | Yes: same as BFTST | |
| CAS 8/16/32 | Yes (M68020)  | Yes: `MemoryAlterable` matches `A+-DXWL...` | |
| CAS2 16/32  | Yes (M68020)  | Yes: fixed mask (0xFFFF) | |
| CHK2/CMP2   | Yes (M68020)  | Yes: `Control` matches `A..DXWLdx.` | Musashi also has pcdi/pcix fixed entries |
| DIVL        | Yes (M68020)  | Yes: `Data` matches `A+-DXWLdxI` + Dn | |
| MULL        | Yes (M68020)  | Yes: `Data` matches `A+-DXWLdxI` + Dn | |
| EXTB        | Yes (M68020)  | Yes: fixed mask (0xFFF8), no EA | |
| LINK.L      | Yes (M68020)  | Yes: fixed mask | |
| RTD         | Yes (M68020)  | N/A - no EA | |
| PACK        | Yes? (M68020) | N/A - fixed encoding | |
| UNPK        | Not checked   | N/A - fixed encoding | |
| TRAPcc      | Yes (M68020)  | N/A - fixed encoding | |
| BKPT        | Yes? (M68010) | N/A - fixed mask | |
| CALLM       | Yes (M68020)  | Yes: `Control` matches `A..DXWLdx.` | |
| MOVES       | Yes (M68010)  | Yes: `MemoryAlterable` matches `A+-DXWL...` | |
| MOVEC       | Yes (M68010)  | N/A - fixed encoding | |

---

## SECTION 3: Instructions Where EA Modes Are IDENTICAL Across All CPU Levels

These instructions have the SAME EA modes on 68000 and 68020. No CPU-level-specific attributes needed:

| Instruction | Musashi EA (source) | RetroCore SourceEA | Match? |
|-------------|--------------------|--------------------|--------|
| ADD er byte | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| ADD er word/long | `A+-DXWLdxI` (All) | `All` | CORRECT |
| ADD re | `A+-DXWL...` (MemAlt) | `MemoryAlterable` | CORRECT |
| ADDA | `A+-DXWLdxI` (All) | `All` | CORRECT |
| ADDI | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| ADDQ byte | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| ADDQ word/long | `A+-DXWL...` (Alterable) | `Alterable` | CORRECT |
| ADDX | fixed mask | no EA | CORRECT |
| AND er | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| AND re | `A+-DXWL...` (MemAlt) | `MemoryAlterable` | CORRECT |
| ANDI | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| ASR/ASL mem | `A+-DXWL...` (MemAlt) | Not checked yet | |
| BCHG dynamic | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| BCHG static | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| BCLR dynamic | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| BCLR static | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| BSET dynamic | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| BSET static | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| BTST dynamic | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| BTST static | `A+-DXWLdx.` (Data - Imm) | `Data & ~Immediate` | CORRECT |
| CLR | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| CMP byte | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| CMP word/long | `A+-DXWLdxI` (All) | `All` | CORRECT |
| CMPA | `A+-DXWLdxI` (All) | `All` | CORRECT |
| CMPM | fixed mask | no EA | CORRECT |
| DIVS/DIVU 16 | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| EOR | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| EORI | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| JMP | `A..DXWLdx.` (Control) | `Control` | CORRECT |
| JSR | `A..DXWLdx.` (Control) | `Control` | CORRECT |
| LEA | `A..DXWLdx.` (Control) | `Control` | CORRECT |
| MOVE byte src | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| MOVE word/long src | `A+-DXWLdxI` (All) | `All` | CORRECT |
| MOVE to CCR | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| MOVE to SR | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| MOVE from SR | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| MOVEM reg-to-mem | `A..DXWL...` (CtrlAlt) | `ControlAlterable` | CORRECT |
| MOVEM mem-to-reg | `A..DXWLdx.` (Control) | `Control` | CORRECT (note: Musashi also includes PI as separate entry) |
| MULS/MULU 16 | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| NBCD | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| NEG/NEGX | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| NOT | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| OR er | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| OR re | `A+-DXWL...` (MemAlt) | `MemoryAlterable` | CORRECT |
| ORI | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| PEA | `A..DXWLdx.` (Control) | `Control` | CORRECT |
| Scc | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| SUB er byte | `A+-DXWLdxI` (Data) | `Data` | CORRECT |
| SUB er word/long | `A+-DXWLdxI` (All) | `All` | CORRECT |
| SUB re | `A+-DXWL...` (MemAlt) | `MemoryAlterable` | CORRECT |
| SUBA | `A+-DXWLdxI` (All) | `All` | CORRECT |
| SUBI | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| SUBQ byte | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |
| SUBQ word/long | `A+-DXWL...` (Alterable) | `Alterable` | CORRECT |
| SUBX | fixed mask | no EA | CORRECT |
| TAS | `A+-DXWL...` (MemAlt + Dn) | `DataAlterable` | CORRECT |

---

## SECTION 4: Summary of BUGS Found

### BUG 1: TST.B Missing 68020 Attribute (MEDIUM severity)

**File:** `src\Templates\TST.template.cs`
**Issue:** TST word and long have 68020 attributes with `ValidEA.All`, but TST byte has NO 68020 attribute.
**Impact:** On a 68020 emulation, `TST.B (d16,PC)`, `TST.B (d8,PC,Xn)`, and `TST.B #imm` will decode as ILLEGAL instead of TST.
**Fix:** Add this attribute:
```csharp
[Opcode(Mask = 0xFFC0, Match = 0x4A00, Mnemonic = "TST", Cpu = CpuLevel.M68020, BaseCycles = 4, SourceEA = ValidEA.Data)]
```
Note: TST.B on 68020 adds PC-relative and immediate but NOT An (byte operations on An are always illegal). So `ValidEA.Data` is correct, not `ValidEA.All`.

### BUG 2: CMPI Missing 68020 Attributes (HIGH severity)

**File:** `src\Templates\CMP.template.cs`
**Issue:** CMPI only has 68000 attributes with `DataAlterable`. On 68020+, CMPI additionally supports PC-relative modes (d16,PC) and (d8,PC,Xn).
**Impact:** On a 68020 emulation, `CMPI.B #xx,(d16,PC)` and `CMPI.B #xx,(d8,PC,Xn)` (and word/long variants) will decode as ILLEGAL. This is a VERY common instruction used by 68020 code for position-independent comparisons.
**Fix:** Add three attributes:
```csharp
[Opcode(Mask = 0xFFC0, Match = 0x0C00, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
[Opcode(Mask = 0xFFC0, Match = 0x0C40, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
[Opcode(Mask = 0xFFC0, Match = 0x0C80, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 14, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
```

### BUG 3: CHK.L Missing 68020 Attribute (MEDIUM severity)

**File:** `src\Templates\CHK.template.cs`
**Issue:** Only CHK.W (word, opmode=110) is implemented. CHK.L (long, opmode=100) is 68020+ only and is completely missing.
**Impact:** On a 68020 emulation, `CHK.L Dn,<ea>` will decode as ILLEGAL.
**Fix:** Add attribute and update handler:
```csharp
[Opcode(Mask = 0xF1C0, Match = 0x4100, Mnemonic = "CHK", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.Data)]
```
The handler also needs to be updated to check bit 7 of the opcode: if opmode=110 (0x180) it's CHK.W, if opmode=100 (0x100) it's CHK.L. Currently the handler hardcodes Word size.

---

## SECTION 5: Verified Correct CPU-Specific Handling

These instructions already have correct CPU-level differentiation:

| Instruction | RetroCore Handling | Status |
|-------------|-------------------|--------|
| TST.W 68020 | Has M68020 attribute with `All` | CORRECT |
| TST.L 68020 | Has M68020 attribute with `All` | CORRECT |
| MOVE from SR | Separate M68000 (user) and M68010+ (supervisor) handlers | CORRECT |
| MOVE from CCR | M68010+ only handler | CORRECT |
| EXT.W/EXT.L | M68000 attributes | CORRECT |
| EXTB | M68020 attribute | CORRECT |
| LINK.W | M68000 attribute | CORRECT |
| LINK.L | M68020 attribute | CORRECT |
| BKPT | M68010 attribute | CORRECT (verified: CpuLevel.M68010) |
| RTD | M68010 attribute | CORRECT (verified: CpuLevel.M68010) |

---

## SECTION 6: Instructions NOT Checked (Not in Templates)

The following Musashi instructions were not found as templates. Some may be implemented in the main Instructions.cs file or may be entirely missing:

| Instruction | Musashi CPU | Notes |
|-------------|-------------|-------|
| ABCD | 68000+ | Register/memory BCD add |
| SBCD | 68000+ | Register/memory BCD subtract |
| Bcc/BRA/BSR | 68000+ | Branches - 32-bit displacement is 68020+ |
| DBcc | 68000+ | Decrement and branch |
| CPBCC/CPDBCC/CPGEN/CPSCC/CPTRAPCC | 68020/030 | Coprocessor instructions |
| MOVEP | 68000+ | Peripheral data register |
| MOVE16 | 68040 | Block transfer |
| PFLUSH | 68040 | Page flush |
| PMMU | 68030+ | MMU instructions |
| RESET | 68000+ | Reset external devices |
| RTE | 68000+ | Return from exception |
| RTM | 68020 | Return from module |
| RTR | 68000+ | Return and restore CCR |
| STOP | 68000+ | Stop processing |
| SWAP | 68000+ | Swap register halves |
| TRAP | 68000+ | Trap |
| TRAPV | 68000+ | Trap on overflow |
| UNLK | 68000+ | Unlink |
| PACK/UNPK | 68020+ | BCD pack/unpack |

---

## SECTION 7: Bcc 32-bit Displacement (68020+ Only)

**Musashi table:**
```
bcc  32  .  .  0110....11111111  ..........  U U U U U  10 10  6  6  6
```

The 32-bit displacement for Bcc (byte displacement = 0xFF) is present on ALL CPUs in Musashi's table. This is technically a Musashi simplification - on 68000, byte displacement 0xFF is technically undefined/used differently. However, since Musashi implements it for all CPUs, and the 68000 never encounters it in practice, this is not a bug in RetroCore.

**Check needed:** Verify that RetroCore's Bcc template handles the 0xFF byte displacement case (32-bit) and that it works correctly on 68020.

---

## SECTION 8: Action Items (Priority Order)

1. **HIGH** - Add CMPI 68020 attributes with PC-relative modes (3 attributes)
2. **MEDIUM** - Add TST.B 68020 attribute with `ValidEA.Data`
3. **MEDIUM** - Add CHK.L 68020 attribute + update handler for long size
4. ~~Verify BKPT has correct Cpu level~~ -- VERIFIED CORRECT (M68010)
5. ~~Verify RTD has correct Cpu level~~ -- VERIFIED CORRECT (M68010)
6. ~~Audit Bcc template for 32-bit displacement handling~~ -- VERIFIED CORRECT (uses `cpu.Is020Plus` guard)

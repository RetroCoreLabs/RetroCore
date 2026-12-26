# CPU.Intelx86 Instruction-Set Completeness Audit

**Date**: 2026-05-18
**Package**: `RetroCore.CPU.Intelx86`
**Method**: Enumerate `src\CPU\RetroCore.CPU.Intelx86\src\DispatchTable.cs` end-to-end; cross-reference Intel SDM Vol 2 Appendix B per CpuLevel.
**Source of truth**: `DispatchTable.cs` constructor + `RegisterXxxOpcodes()` methods. Anything still pointing at `OpInvalid` / `Op186Placeholder` / `Op486Placeholder` is treated as **NOT implemented**.

---

## Summary (counts)

| CpuLevel | Distinct opcodes introduced | Wired in DispatchTable | Status |
|---|---|---|---|
| Intel8086 baseline (Primary table) | ~244 used slots | 244 / 244 | **100% wired** (the 8086 ISA is feature-complete) |
| Intel8088 | 0 new instructions (8-bit bus variant of 8086) | n/a | **alias — nothing to do** |
| Intel80186/80188 | 17 new opcode slots (PUSHA/POPA/BOUND/PUSH-imm/IMUL-imm/INS/OUTS/shift-imm/ENTER/LEAVE) | 17 / 17 | **100% wired** (Wave 4.5b.2 + 4.5b.3) |
| Intel80286 | ~24 new opcode slots (0x0F escape + Group 6/7 + LAR/LSL/CLTS/ARPL/LOADALL286 + MOV-CR/DR/TR) | 6 / ~24 | **~25% wired** — only Group 6 (SLDT/STR/LLDT/LTR/VERR/VERW) |
| Intel80386 | ~50+ new secondary opcodes (MOVZX/MOVSX/BT family/BSF/BSR/SHLD/SHRD/SETcc/Jcc-near/IMUL-imm32/LFS/LGS/LSS/LOADALL386/INVLPG-skip) | 0 / ~50 | **0% wired** |
| Intel80486 | 7 new secondary opcodes (CPUID/BSWAP/XADD/CMPXCHG/INVD/WBINVD/INVLPG) | 2 / 7 | **~29% wired** — CPUID + BSWAP |

> **Bottom line**: 8086/186 are complete. **80286, 80386, 80486 are essentially unimplemented** — only enough of the Secondary table is filled to make the per-CpuLevel dispatch test happy and to land CPUID/BSWAP demos.

---

## Method notes / disclaimers

- I read `DispatchTable.cs` end-to-end (lines 1-699) and `InstructionsSystem.cs` line 82+ (Group 6 dispatcher) and `InstructionsX486.cs` lines 114 and 176 (CPUID, BSWAP). Those three are the only Secondary-table wirings in the package.
- "Distinct opcodes introduced" counts opcode **slots**, not mnemonics — `PUSH r16` is one slot family (`0x50..0x57`), `ADD r/m,r` byte and word are two slots.
- Intel divisions between 286 and 386 are not always crisp; SDM Vol 2 Appendix B is the canonical reference. Where I am unsure I mark it explicitly with **? verify**.
- The legacy `Emulated.HW\Intel\CPU\IX86\InstructionSet.Init.cs` only ever registered SLDT/STR/LLDT/LTR/VERR/VERW/CPUID/BSWAP for 286+/486 — the legacy itself never implemented 80386. This is a known gap, not a regression.

---

## 8086 baseline — Primary table coverage

The 8086 has 244 defined opcode slots (prefixes 0x26/0x2E/0x36/0x3E/0x64/0x65/0x66/0x67/0xF0/0xF2/0xF3 do not need handlers — they are consumed in `Cpu8086.ExecuteOne`'s prefix loop). **All 244 are wired.**

Wired clusters (lines refer to `DispatchTable.cs`):

| Range | Family | Wired at | CpuLevel gate |
|---|---|---|---|
| 0x00..0x05 | ADD | RegisterArithmeticOpcodes :220-225 | all |
| 0x06/0x07 | PUSH/POP ES | RegisterStackOpcodes :364, 370 | all |
| 0x08..0x0D | OR | RegisterLogicalOpcodes :296-301 | all |
| 0x0E | PUSH CS | RegisterStackOpcodes :365 | all |
| 0x0F | POP CS on 8086/186, OpTwoByteEscape on 286+ | ctor :141 | gated |
| 0x10..0x15 | ADC | :228-233 | all |
| 0x16/0x17 | PUSH/POP SS | :366, 371 | all |
| 0x18..0x1D | SBB | :244-249 | all |
| 0x1E/0x1F | PUSH/POP DS | :367, 372 | all |
| 0x20..0x25 | AND | :288-293 | all |
| 0x27 | DAA | :572 | all |
| 0x28..0x2D | SUB | :236-241 | all |
| 0x2F | DAS | :573 | all |
| 0x30..0x35 | XOR | :304-309 | all |
| 0x37 | AAA | :568 | all |
| 0x38..0x3D | CMP | :252-257 | all |
| 0x3F | AAS | :569 | all |
| 0x40..0x47 | INC r16 | :260-263 | all |
| 0x48..0x4F | DEC r16 | :264-267 | all |
| 0x50..0x57 | PUSH r16 | :353-356 | all |
| 0x58..0x5F | POP r16 | :358-361 | all |
| 0x60..0x6F | Jcc aliases (8086/8088) or 80186+ replacements | :451-488 | level-gated |
| 0x70..0x7F | Jcc rel8 (sixteen variants) | :433-436 | all |
| 0x80..0x83 | Group 1 (arith r/m,imm) | :270-273 | all |
| 0x84/0x85 | TEST r/m,r | :312-313 | all |
| 0x86/0x87 | XCHG r/m,r | :583-584 | all |
| 0x88..0x8B | MOV r/m,r and r,r/m | :177-180 | all |
| 0x8C | MOV r/m16, sreg | :184 | all |
| 0x8D | LEA | :591 | all |
| 0x8E | MOV sreg, r/m16 | :185 | all |
| 0x8F | POP r/m16 (Group 1A) | :375 | all |
| 0x90 | NOP | ctor :116 | all |
| 0x91..0x97 | XCHG AX, r16 | :586-589 | all |
| 0x98/0x99 | CBW / CWD | :594-595 | all |
| 0x9A | CALL far direct | :423 | all |
| 0x9B | WAIT | :596 | all |
| 0x9C..0x9F | PUSHF/POPF/SAHF/LAHF | :335-338 | all |
| 0xA0..0xA3 | MOV acc <-> moffs | :188-191 | all |
| 0xA4..0xA7 | MOVS/CMPS (byte/word) | :528-531 | all |
| 0xA8/0xA9 | TEST acc, imm | :314-315 | all |
| 0xAA..0xAF | STOS/LODS/SCAS (byte/word) | :532-537 | all |
| 0xB0..0xB7 | MOV r8, imm8 | :194-197 | all |
| 0xB8..0xBF | MOV r16, imm16 | :200-203 | all |
| 0xC0/0xC1 | RET aliases (8086/8088) or shift-imm (80186+) | :501-510 | level-gated |
| 0xC2/0xC3 | RET near (imm16 / 0) | :426, 425 | all |
| 0xC4/0xC5 | LES / LDS | :593, 592 | all |
| 0xC6/0xC7 | MOV r/m, imm (byte/word) | :206-207 | all |
| 0xC8/0xC9 | RET-far aliases (8086) or ENTER/LEAVE (80186+) | :503-512 | level-gated |
| 0xCA/0xCB | RET far (imm16 / 0) | :428, 427 | all |
| 0xCC..0xCF | INT3 / INT imm / INTO / IRET | :546-548, 430 | all |
| 0xD0..0xD3 | Group 2 shift / rotate | :386-389 | all |
| 0xD4/0xD5 | AAM / AAD | :570-571 | all |
| 0xD6 | SALC (undocumented) | :604 | all |
| 0xD7 | XLAT | :590 | all |
| 0xD8..0xDF | ESC (FPU passthrough) | :598-601 | all |
| 0xE0..0xE3 | LOOPNZ/LOOPZ/LOOP/JCXZ | :515-518 | all |
| 0xE4..0xE7 | IN/OUT acc, imm8 | :555-558 | all |
| 0xE8 | CALL rel16 | :422 | all |
| 0xE9..0xEB | JMP near/far/short | :418-420 | all |
| 0xEC..0xEF | IN/OUT acc, DX | :559-562 | all |
| 0xF4/0xF5 | HLT / CMC | :549, 328 | all |
| 0xF6/0xF7 | Group 3 (unary + TEST imm) | :318-319 | all |
| 0xF8..0xFD | CLC/STC/CLI/STI/CLD/STD | :329-334 | all |
| 0xFE/0xFF | Group 4 / Group 5 | :276-277 | all |

### 8086 slots intentionally left as OpInvalid (silicon-correct)

| Opcode | Decode on 8086 | Audit verdict |
|---|---|---|
| 0x0F | POP CS (undocumented, present on real 8086 but never present on 8088/186) | OK — `OpInvalid` is silicon-acceptable; no production code uses POP CS |
| 0xF1 | Undefined on 8086 (later: ICEBP/INT1 on 386+) | OK on 8086; flag as **gap on 80386+** below |

---

## 80186 / 80188 additions

The 80186/188 introduced 17 new instruction slots. All are wired (Wave 4.5b.2 + 4.5b.3):

| Opcode | Mnemonic | Status | DispatchTable line |
|---|---|---|---|
| 0x60 | PUSHA | wired (OpPusha_60) | :467 |
| 0x61 | POPA | wired (OpPopa_61) | :468 |
| 0x62 | BOUND r16, m32 | wired (OpBound_62) | :469 |
| 0x68 | PUSH imm16 | wired (OpPush_68_Imm16) | :475 |
| 0x69 | IMUL r16, r/m16, imm16 | wired (OpImul_69_R16_Rm16_Imm16) | :477 |
| 0x6A | PUSH imm8 (sign-extended) | wired (OpPush_6A_Imm8) | :479 |
| 0x6B | IMUL r16, r/m16, imm8 | wired (OpImul_6B_R16_Rm16_Imm8) | :480 |
| 0x6C | INSB | wired (OpIns_6C_Byte) | :484 |
| 0x6D | INSW | wired (OpIns_6D_Word) | :485 |
| 0x6E | OUTSB | wired (OpOuts_6E_Byte) | :486 |
| 0x6F | OUTSW | wired (OpOuts_6F_Word) | :487 |
| 0xC0 | shift / rotate r/m8, imm8 | wired (OpShift_C0_Rm8_Imm8) | :509 |
| 0xC1 | shift / rotate r/m16, imm8 | wired (OpShift_C1_Rm16_Imm8) | :510 |
| 0xC8 | ENTER imm16, imm8 | wired (OpEnter_C8) | :511 |
| 0xC9 | LEAVE | wired (OpLeave_C9) | :512 |

> Note: 0x63 (ARPL) is **80286+**, not 186; it stays OpInvalid in the 0x60..0x6F else-branch (line 470 comment is correct).

**80186 status: complete.**

---

## 80286 additions

The 80286 introduced the 0x0F escape and a substantial new instruction set. **Most of it is unimplemented.**

### Wired

| Secondary opcode | Group / mnemonic | Status | DispatchTable line |
|---|---|---|---|
| 0x0F 0x00 /0 | SLDT r/m16 | wired (Group 6 stub, real-mode SLDT) | InstructionsSystem.cs:109 |
| 0x0F 0x00 /1 | STR r/m16 | wired (Group 6 stub) | InstructionsSystem.cs:125 |
| 0x0F 0x00 /2 | LLDT r/m16 | wired (no-op real-mode stub) | InstructionsSystem.cs:143 |
| 0x0F 0x00 /3 | LTR r/m16 | wired (no-op real-mode stub) | InstructionsSystem.cs:163 |
| 0x0F 0x00 /4 | VERR r/m16 | wired (sets ZF heuristic) | InstructionsSystem.cs:184 |
| 0x0F 0x00 /5 | VERW r/m16 | wired (analogous to VERR) | InstructionsSystem.cs |

Dispatch: `Secondary[0x00] = OpGroup6_0F00_Rm16` at DispatchTable.cs:149, gated by `level >= Intel80286`.

### Not wired (80286 gaps)

| Secondary opcode | Group / mnemonic | Status |
|---|---|---|
| 0x0F 0x01 /0 | SGDT m | **MISSING** |
| 0x0F 0x01 /1 | SIDT m | **MISSING** |
| 0x0F 0x01 /2 | LGDT m | **MISSING** |
| 0x0F 0x01 /3 | LIDT m | **MISSING** |
| 0x0F 0x01 /4 | SMSW r/m16 | **MISSING** |
| 0x0F 0x01 /6 | LMSW r/m16 | **MISSING** |
| 0x0F 0x02 | LAR r16, r/m16 | **MISSING** |
| 0x0F 0x03 | LSL r16, r/m16 | **MISSING** |
| 0x0F 0x05 | LOADALL286 (286 only — removed on 386) | **MISSING** |
| 0x0F 0x06 | CLTS | **MISSING** |
| 0x63 | ARPL r/m16, r16 (Primary) | **MISSING** (slot still OpInvalid on 80286+) |

> Note: MOV r,CR / MOV r,DR / MOV r,TR (`0x0F 0x20..0x26`) are sometimes listed as 80286 but are **80386+** (the 286 had no CRx registers; it has MSW only, accessed via SMSW/LMSW). Listed under 80386 below.

**80286 status: ~6/24 wired (25%). Big remaining work: Group 7 (SGDT/SIDT/LGDT/LIDT/SMSW/LMSW), LAR/LSL, CLTS, ARPL.**

---

## 80386 additions

The 80386 added a very large block of new secondary opcodes plus operand-size / address-size override semantics. **None of these handlers are wired in Secondary.** Several primary opcodes also gain new behaviour when 0x66/0x67 prefixes are present, but that is an operand-size dispatch question, not an "implemented mnemonic" question — leaving it out of scope here.

| Secondary opcode | Mnemonic | Status | Notes |
|---|---|---|---|
| 0x0F 0x01 /7 | INVLPG m (**? actually 80486**) | **MISSING** | I think INVLPG is 80486; flagging as **verify** |
| 0x0F 0x20 | MOV r32, CR0..CR4 | **MISSING** | 80386+ control regs |
| 0x0F 0x21 | MOV r32, DR0..DR7 | **MISSING** | 80386+ debug regs |
| 0x0F 0x22 | MOV CR0..CR4, r32 | **MISSING** | |
| 0x0F 0x23 | MOV DR0..DR7, r32 | **MISSING** | |
| 0x0F 0x24 | MOV r32, TR6..TR7 | **MISSING** | (test regs — gone again on Pentium) |
| 0x0F 0x26 | MOV TR6..TR7, r32 | **MISSING** | |
| 0x0F 0x07 | LOADALL386 (386 only — silently dropped on 486) | **MISSING** | |
| 0x0F 0x80..0x8F | Jcc near rel16/rel32 (sixteen variants) | **MISSING** | 80386+ near-conditional |
| 0x0F 0x90..0x9F | SETcc r/m8 (sixteen variants) | **MISSING** | |
| 0x0F 0xA0 | PUSH FS | **MISSING** | FS / GS are 386+ |
| 0x0F 0xA1 | POP FS | **MISSING** | |
| 0x0F 0xA3 | BT r/m16, r16 | **MISSING** | |
| 0x0F 0xA4 | SHLD r/m, r, imm8 | **MISSING** | |
| 0x0F 0xA5 | SHLD r/m, r, CL | **MISSING** | |
| 0x0F 0xA8 | PUSH GS | **MISSING** | |
| 0x0F 0xA9 | POP GS | **MISSING** | |
| 0x0F 0xAB | BTS r/m, r | **MISSING** | |
| 0x0F 0xAC | SHRD r/m, r, imm8 | **MISSING** | |
| 0x0F 0xAD | SHRD r/m, r, CL | **MISSING** | |
| 0x0F 0xAF | IMUL r, r/m | **MISSING** | two-operand 386+ form |
| 0x0F 0xB2 | LSS r, m | **MISSING** | |
| 0x0F 0xB3 | BTR r/m, r | **MISSING** | |
| 0x0F 0xB4 | LFS r, m | **MISSING** | |
| 0x0F 0xB5 | LGS r, m | **MISSING** | |
| 0x0F 0xB6 | MOVZX r16/32, r/m8 | **MISSING** | very common in compilers |
| 0x0F 0xB7 | MOVZX r32, r/m16 | **MISSING** | very common |
| 0x0F 0xBA /4..7 | BT/BTS/BTR/BTC r/m, imm8 (Group 8) | **MISSING** | |
| 0x0F 0xBB | BTC r/m, r | **MISSING** | |
| 0x0F 0xBC | BSF r, r/m | **MISSING** | |
| 0x0F 0xBD | BSR r, r/m | **MISSING** | |
| 0x0F 0xBE | MOVSX r16/32, r/m8 | **MISSING** | |
| 0x0F 0xBF | MOVSX r32, r/m16 | **MISSING** | |

| Primary opcode | Mnemonic | Status |
|---|---|---|
| 0xF1 | ICEBP / INT1 (386+) | **MISSING** (still OpInvalid) |

**80386 status: 0/~50 wired (0%). This is the largest gap by far.**

---

## 80486 additions

| Secondary opcode | Mnemonic | Status | DispatchTable line |
|---|---|---|---|
| 0x0F 0x08 | INVD | **MISSING** | — |
| 0x0F 0x09 | WBINVD | **MISSING** | — |
| 0x0F 0x01 /7 | INVLPG m (Group 7 extension) | **MISSING** | — |
| 0x0F 0xA2 | CPUID | wired (OpCpuid_0FA2) | :160 |
| 0x0F 0xB0 | CMPXCHG r/m8, r8 | **MISSING** | — |
| 0x0F 0xB1 | CMPXCHG r/m16/32, r | **MISSING** | — |
| 0x0F 0xC0 | XADD r/m8, r8 | **MISSING** | — |
| 0x0F 0xC1 | XADD r/m16/32, r | **MISSING** | — |
| 0x0F 0xC8..0xCF | BSWAP r32 (eight slots) | wired (OpBswap_0FC8 reused for all eight; reg in low 3 bits) | :161-164 |

**80486 status: 2/7 mnemonic-families wired (CPUID, BSWAP). Missing: XADD, CMPXCHG, INVD, WBINVD, INVLPG.**

---

## Phase B work queue — recommended fill order

Prioritised by frequency in real-world 80286/386/486 code. The pragmatic order is "what does typical compiled C code emit first, what does an OS kernel need second":

1. **MOVZX / MOVSX (0x0F 0xB6/B7/BE/BF)** — 80386 — emitted everywhere by C compilers for unsigned-char / signed-char widening. **Highest priority** for running any non-trivial 386 binary.
2. **SETcc (0x0F 0x90..9F)** — 80386 — emitted heavily by C compilers for boolean expression materialisation (`bool x = (a < b);`).
3. **Jcc near rel16/32 (0x0F 0x80..8F)** — 80386 — every long-distance conditional branch uses this; without it, any 386 binary jumping further than rel8 will trap.
4. **SHLD / SHRD (0x0F 0xA4/A5/AC/AD)** — 80386 — emitted for 64-bit shifts on 32-bit ints; common in compilers.
5. **BT / BTS / BTR / BTC + Group 8 (0x0F 0xA3/AB/B3/BB and 0x0F 0xBA)** — 80386 — used by bitmap / lock code; required by some OS kernels.
6. **BSF / BSR (0x0F 0xBC/BD)** — 80386 — used for find-first-set/highest-set; common in allocators.
7. **PUSH/POP FS, PUSH/POP GS, LFS/LGS/LSS (0x0F 0xA0/A1/A8/A9/B2/B4/B5)** — 80386 — segmented OS code needs them.
8. **MOV r, CR / DR / TR (0x0F 0x20..0x26)** — 80386 — required for protected-mode init paths and any kernel.
9. **Group 7 — SGDT/SIDT/LGDT/LIDT/SMSW/LMSW (0x0F 0x01)** — 80286 — every protected-mode boot does this.
10. **LAR / LSL (0x0F 0x02/03)** — 80286 — protected-mode segment ops.
11. **CLTS (0x0F 0x06)** — 80286 — FPU/task-switch glue.
12. **ARPL (Primary 0x63)** — 80286 — kernel-only; low priority unless running a real OS.
13. **80486 cluster — XADD / CMPXCHG (0x0F 0xC0/C1/B0/B1)** — locking primitives; required for SMP code (and increasingly for vintage hobby OSes targeting 486).
14. **INVD / WBINVD / INVLPG** — 486 — cache / TLB management; needed for OS kernels but rarely seen in user code.
15. **80386 two-operand IMUL (0x0F 0xAF)** — emitted by compilers when 80186 three-operand IMUL doesn't fit.
16. **0xF1 ICEBP** — 80386+ — debugger trap; low priority unless reverse-engineering anti-debug code.
17. **LOADALL286 / LOADALL386 (0x0F 0x05 / 0x07)** — single-use OS exotica; low priority.

---

## Notes & caveats

- **LOADALL286 vs LOADALL386 regression**: 286 sees LOADALL at `0x0F 0x05`; 386 sees LOADALL at `0x0F 0x07` (5 became reserved). When wiring, gate per-level — not a simple `>= 286` check.
- **TR6/TR7 (test registers)** were removed on the Pentium; if the package ever models Pentium-plus, those slots become reserved again.
- **INVLPG (`0x0F 0x01 /7`)**: cited as 80386 in some references and 80486 in others. SDM Vol 2 lists INVLPG as 80486+. Confirm against the SDM before gating.
- **The legacy `Emulated.HW\Intel\CPU\IX86\InstructionSet.Init.cs` did not implement 80286 Group 7, LAR/LSL/CLTS/ARPL, 80386 MOVZX/MOVSX/SETcc/Jcc-near/SHLD/SHRD/BT*/BSF/BSR/LFS/LGS/LSS, or 80486 XADD/CMPXCHG/INVD/WBINVD/INVLPG either.** Porting these is **new development** in the NuGet package, not a port of legacy code. Reference instead: Intel SDM Vol 2 Appendix B; secondary reference: 8086tiny / Bochs / DOSBox source for cross-check.
- **Operand-size / address-size prefixes (0x66 / 0x67)** are consumed in `Cpu8086.ExecuteOne`'s prefix loop. They are 80386+. The current dispatch table is 16-bit-oriented — most primary handlers do not yet honour `state.OperandSize == 32`. Wiring 80386 secondary handlers is wave 1; making primary handlers 32-bit-aware via the operand-size prefix is wave 2. This audit covers wave 1 only.
- **80186 ARPL note in DispatchTable.cs:470** is correct: 0x63 stays OpInvalid until the 80286 sub-wave. It is **NOT** an 80186 instruction.

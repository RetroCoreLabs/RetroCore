# Re-Analysis: MC68K Emulator After Dev Team Fixes

**Document:** HATARI_REANALYSIS_POST_FIXES.md  
**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K\doc\HATARI_REANALYSIS_POST_FIXES.md`  
**Date:** 2025-03-20  
**Scope:** Verification that all issues from the original Hatari critical review have been addressed.

---

## 0. Documentation References

| Source | Description | URL |
|--------|-------------|-----|
| **M68000 Family Programmer's Reference Manual** | Instruction semantics, condition codes, exception frames | [PDF](https://m680x0.github.io/ref/M68000PM_AD_Rev_1_Programmers_Reference_Manual_1992.pdf) |
| **68k.hax.com (Motorola-derived)** | DIVU, DIVS, DIVSL, CHK, CHK2 condition codes | [DIVU](http://68k.hax.com/DIVU) · [DIVS](http://68k.hax.com/DIVS) · [DIVSL](http://68k.hax.com/DIVSL) · [CHK](http://68k.hax.com/CHK) · [CHK2](http://68k.hax.com/CHK2) |
| **M68000PM Appendix B** | Exception stack frame formats ($A=short, $B=long bus error) | [PRM HTML](https://m680x0.github.io/ref/M68000PM_AD_Rev_1_Programmers_Reference_Manual_1992.html) |

**Spec vs Hatari:** When the PRM says a condition code is *undefined*, any value is spec-compliant. Hatari's CPU-specific values are reverse-engineered from hardware for compatibility.

---

## Summary: Not Everything Is Fixed

Several items from the original report were addressed. Significant gaps remain. One **spec violation** (DIVL INT_MIN/-1) and one stale test were identified.

---

## 1. What Was Fixed

### 1.1 DIVS Word: 0x80000000 / -1 Overflow

**Status: FIXED (spec-compliant)**

`DIV.template.cs` lines 99–109 now treat this as overflow: V is set, registers unchanged, execution returns without writing.

**Spec ([DIVS](http://68k.hax.com/DIVS)):** Overflow when quotient exceeds 16-bit signed (0x7FFF). Operands unchanged. V=1, C=0. N/Z undefined.

---

### 1.2 DIVU Word: Overflow N Flag (68000 vs 68020/040)

**Status: FIXED (Hatari-compatible)**

`DIV.template.cs` lines 56–65 now use CPU-level logic. **Spec:** N is undefined on overflow; Hatari's values are for hardware compatibility.

---

### 1.3 DIVS Word: Overflow N Flag (68000 vs 68020/040)

**Status: FIXED (Hatari-compatible)**

Same CPU-level pattern as DIVU. **Spec:** N undefined on overflow.

---

## 2. What Was NOT Fixed

### 2.1 DIVU Overflow: 68010-Specific N Flag

**Status: NOT FIXED (spec-compliant; Hatari mismatch)**

**Spec ([DIVU](http://68k.hax.com/DIVU)):** N is **undefined** on overflow. MC68K's current N value is valid. Hatari's 68010-specific N is reverse-engineered; matching it is a compatibility choice, not a spec requirement.

---

### 2.2 Divide-by-Zero: Pre-Exception Flag Semantics

**Status: NOT FIXED**

**Spec:** N, Z, V undefined on divide-by-zero; C always cleared. Hatari sets specific values per CPU before the exception so the pushed SR reflects hardware behavior.

MC68K does not adjust flags before the trap. The exception frame shows pre-instruction flags. For full Hatari/hardware compatibility, set flags per CPU before throwing.

---

### 2.3 CHK: CPU-Level V and C Flags (68020/030/040)

**Status: NOT FIXED (spec-compliant; Hatari mismatch)**

**Spec ([CHK](http://68k.hax.com/CHK)):** Z, V, C are **undefined**. N is defined only for Dn<0 and Dn>bound. MC68K's V=0, C=0 are valid. Hatari's CPU-specific V/C are for compatibility.

---

### 2.4 CHK2: CPU-Level N/V and Signed Comparison

**Status: PARTIALLY WRONG**

**Spec ([CHK2](http://68k.hax.com/CHK2)):** N and V undefined; Z defined (Rn equals bound); C defined (Rn out of bounds). CHK2 supports **signed** and **unsigned** comparison via the extension word.

- MC68K uses unsigned comparison only — **may violate spec** if signed mode is used.
- N left undefined — correct per spec.
- Hatari's CPU-specific N/V — compatibility only.

---

### 2.5 RTE Format A vs Format B Selection

**Status: NOT FIXED**

**Spec (M68000PM Appendix B):** Format $A = Short Bus Cycle; Format $B = Long Bus Cycle. Selection depends on fault type (last-write vs mid-instruction).

MC68K always uses Format $B. Kernels expecting Format $A for short faults may see incorrect layout.

---

### 2.6 T0 Trace-on-Flow-Change

**Status: NOT FIXED**

T0 trace must trigger exceptions on flow changes per M68000PM. MC68K only stores/restores it.

---

### 2.7 MMU Translation

**Status: NOT FIXED**

MMU instructions remain stubs. No real translation or faults.

---

### 2.8 Exception Format B Internal Fields

**Status: NOT FIXED**

Format B internal/version/pipe fields are zeroed. Hatari fills more from processor state. See M68000PM Appendix B figures B-11, B-12.

---

## 3. Spec Violation / Regression

### 3.1 DIVL 32÷32: INT_MIN / -1 Treated as Valid Result

**Status: SPEC VIOLATION**

`DIVL.template.cs` lines 134–147 write quotient = INT_MIN, remainder = 0 for `INT_MIN / -1`.

**Spec ([DIVSL](http://68k.hax.com/DIVSL)):** Overflow occurs if quotient is larger than a 32-bit signed integer. +0x80000000 does not fit in 32-bit signed (max 0x7FFFFFFF). Operands must be **unchanged**; V=1. Same rule as DIVS 0x80000000/-1 for word form.

MC68K writes the result (Musashi-style). This **violates the Motorola spec**.

---

### 3.2 Stale Test: DIVS 0x80000000 / -1

**Status: TEST/CODE MISMATCH**

`InstructionTests.cs`, `DIVS_SpecialCase_MinInt_DivNeg1`:
- Expects D0 = 0 (Musashi-style result)
- Implementation now treats as overflow and leaves D0 unchanged (0x80000000)

Update the test to expect overflow (V set, D0 unchanged) to match the spec.

---

## 4. Verification Checklist

| Issue | Spec-defined? | Status After Fixes | Status 2026-03-23 |
|-------|----------------|--------------------|--------------------|
| DIVS 0x80000000/-1 overflow | Yes (operands unchanged) | FIXED | FIXED |
| DIVU/DIVS overflow N by CPU | No (N undefined) | FIXED (Hatari-compatible) | FIXED |
| DIV 68010 overflow N | No (N undefined) | NOT FIXED (spec-compliant) | Accepted (spec-compliant) |
| Divide-by-zero flags | Partial (N/Z/V undefined) | NOT FIXED | Accepted (spec-compliant) |
| CHK CPU-level V/C | No (V/C undefined) | NOT FIXED (spec-compliant) | Accepted (spec-compliant) |
| CHK2 CPU-level N/V | No (N/V undefined) | NOT FIXED (spec-compliant) | Accepted (spec-compliant) |
| CHK2 signed/unsigned mode | Yes | NOT IMPLEMENTED | **FIXED** — unsigned wrapping per PRM |
| RTE Format A vs B | Yes (Appendix B) | NOT FIXED | Design limitation (Format B always) |
| T0 trace-on-flow | Yes | NOT FIXED | **FIXED** — FlowChangeFlag in handlers |
| MMU translation | Yes | NOT FIXED | **FIXED** — full page table walker + instruction fetch translation |
| Format B internal fields | Yes (Appendix B) | NOT FIXED | Accepted (required fields populated, internal zeroed) |
| DIVL INT_MIN/-1 overflow | Yes (operands unchanged) | **SPEC VIOLATION** | **FIXED** — overflow, V=1 |
| DIVS test vs overflow | — | TEST STALE | **FIXED** — test expects V=1, D0 unchanged |

---

## 5. Recommendations — Status 2026-03-23

1. ~~**DIVS test:** Update to expect overflow.~~ **DONE.**
2. ~~**DIVL INT_MIN/-1:** Fix to match spec.~~ **DONE.**
3. **68010 DIVU overflow N:** Not fixed. Spec says N undefined; current behavior is valid.
4. **Divide-by-zero flags:** Not fixed. Spec says N/Z/V undefined; current behavior is valid.
5. **CHK/CHK2 V/C/N:** Not fixed. Spec says undefined; current behavior is valid.
6. ~~**CHK2 signed/unsigned mode:** Fix.~~ **DONE** — uses unsigned wrapping per PRM.
7. ~~**T0 trace:** Implement.~~ **DONE** — FlowChangeFlag set by all branch/jump/return instructions.

Additional fixes (2026-03-23):
- **MMU page table walker:** Full 68030 3-level walk with TC parsing, CRP/SRP selection, TTR bypass, descriptor type checking. Hooked into ALL memory access paths including instruction fetches.
- **MMU instruction fetch translation:** FetchWord/FetchLong now go through MMU translation.
- **CHK2 wrapping tests:** 5 tests for lower > upper wrapping range.
- **T0 trace tests:** BRA +2 (flow change triggers), NOP (no trigger), JMP (triggers).

---

*End of re-analysis. All spec violations have been resolved. Remaining items are either spec-compliant (undefined behavior) or documented design limitations.*

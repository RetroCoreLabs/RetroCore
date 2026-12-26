# Critical Review Report: RetroCoreLabs MC68K Emulator vs. Hatari

**Document:** HATARI_CRITICAL_REVIEW_REPORT.md  
**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K\doc\HATARI_CRITICAL_REVIEW_REPORT.md`  
**Date:** 2025-03-20  
**Reference:** Hatari emulator (WinUAE CPU core), cycle-accurate 68000–68060

This report compares the RetroCoreLabs MC68K C# emulator (68000–68040) against the Hatari implementation. It lists mismatches, potential bugs, and gaps in testing—with each claim aligned to official Motorola documentation where available.

---

## 0. Documentation and References

| Document | Description | URL |
|---------|-------------|-----|
| **M68000 Family Programmer's Reference Manual (M68000PM)** | Primary instruction set reference (Motorola 1992); covers 68000–68040. | [PDF](https://m680x0.github.io/ref/M68000PM_AD_Rev_1_Programmers_Reference_Manual_1992.pdf) · [HTML](https://m680x0.github.io/ref/M68000PM_AD_Rev_1_Programmers_Reference_Manual_1992.html) |
| **Integer Instructions (M68000PM Section 4)** | DIV, DIVU, CHK, MUL, etc. | [integer-instructions.html](https://m680x0.github.io/ref/integer-instructions.html) |
| **68k.hax.com Instruction Reference** | Instruction details derived from Motorola manuals (DIVU, DIVS, DIVSL, CHK, CHK2). | [DIVU](http://68k.hax.com/DIVU) · [DIVS](http://68k.hax.com/DIVS) · [DIVSL](http://68k.hax.com/DIVSL) · [CHK](http://68k.hax.com/CHK) · [CHK2](http://68k.hax.com/CHK2) |
| **M68k Official Docs Index** | Index of Motorola/NXP 68k documentation. | [m680x0.github.io/doc/official-docs](https://m680x0.github.io/doc/official-docs) |
| **M68000PM Appendix B** | Exception stack frame formats (Format $0–$C). | [M68000PM HTML](https://m680x0.github.io/ref/M68000PM_AD_Rev_1_Programmers_Reference_Manual_1992.html) — Appendix B |
| **Hatari CPU Sources** | Hatari emulator CPU implementation. | `src/cpu/newcpu_common.c`, `src/cpu/cpummu030.c`, `src/cpu/gencpu.c` |

**Terminology:** When the PRM states a condition code or field is *undefined*, any implementation value is spec-compliant. Hatari's CPU-specific values are reverse-engineered from real silicon for emulation consistency, not mandated by the spec.

---

## 1. Implementation Mismatches (vs. Hatari / Motorola Spec)

### 1.1 DIVU/DIVS Overflow and Divide-by-Zero Flag Semantics

**Motorola spec (M68000PM / 68k.hax.com):**
- **DIVU, DIVS, DIVSL:** On overflow: V=1, C=0 (always cleared), operands **unchanged**. N and Z are **undefined** on overflow and divide-by-zero. V is **undefined** on divide-by-zero. See [DIVU](http://68k.hax.com/DIVU), [DIVS](http://68k.hax.com/DIVS), [DIVSL](http://68k.hax.com/DIVSL).
- Overflow occurs when quotient exceeds destination size (e.g. 32/16 word: quotient > 16-bit signed for DIVS, > 16-bit unsigned for DIVU; 32/32 long: quotient > 32-bit).
- **DIVS 0x80000000 / -1:** Quotient would be +0x80000000, which does not fit in 16-bit signed (max 0x7FFF) or 32-bit signed (max 0x7FFFFFFF). This is **overflow**; operands must remain unchanged per spec.

**Hatari** (`newcpu_common.c`) implements CPU-specific N/Z values for the *undefined* flags (reverse-engineered from hardware):

| Scenario | 68000/010 | 68020/030 | 68040 |
|---------|-----------|-----------|-------|
| **DIVU overflow** | V=1, N=1, C=0, Z=0 | V=1, N=(dividend<0), C=0, Z=0 | V=1, C=0, NZ unchanged |
| **DIVS overflow** | V=1, N=1, C=0 | V=1, ZN=internal result | V=1, C=0, NZ unchanged |
| **Divide-by-zero** | Spec: N/Z/V undefined, C=0 | (Hatari-specific) | (Hatari-specific) |

**MC68K:** Uses V=1, C=0 on overflow; N/Z unspecified. For `DIVS 0x80000000 / -1`: if implementation writes a result, that **violates the spec** (operands must be unchanged). If it treats as overflow, that **matches the spec**.

**Recommendation:** (1) Treat DIVS 0x80000000/-1 and DIVS.L INT_MIN/-1 as overflow (V=1, operands unchanged). (2) For compatibility with Hatari/hardware, optionally add CPU-level N/Z logic for the undefined flags; spec does not require it.

---

### 1.2 CHK Undefined Flags (68020/030/040/060)

**Motorola spec (68k.hax.com [CHK](http://68k.hax.com/CHK)):**
- N: Set if Dn < 0; cleared if Dn > effective address (upper bound). **Undefined otherwise.**
- Z, V, C: **Undefined.**

**Hatari** (`setchkundefinedflags`) sets specific values for Z, V, C per CPU (reverse-engineered from real chips).

**MC68K:** Uses V=0, C=0, N from dst<0. This is spec-compliant for the *defined* cases; Z/V/C are undefined in the spec. Matching Hatari is a compatibility choice, not a spec requirement.

**Recommendation:** Document that MC68K's CHK flags are spec-compliant. For Hatari/hardware compatibility, add CPU-specific Z/V/C logic if desired.

---

### 1.3 CHK2/CMP2 Undefined Flags (68020+)

**Motorola spec (68k.hax.com [CHK2](http://68k.hax.com/CHK2)):**
- N: **Undefined.**
- Z: Set if Rn equals either bound; cleared otherwise.
- V: **Undefined.**
- C: Set if Rn out of bounds; cleared otherwise.
- CHK2 supports **signed** and **unsigned** comparison via the extension word (DA/register type).

**Hatari** implements CPU-specific N/V for the undefined flags.

**MC68K:** Must set Z and C per spec. N and V may be any value. If CHK2 uses unsigned-only comparison, that may conflict with the spec's signed/unsigned mode.

**Recommendation:** Implement CHK2 signed/unsigned mode per extension word. Z/C must match spec; N/V are optional for compatibility.

---

### 1.4 MUL Overflow Flags

**Motorola spec:** MULU/MULS overflow flag behavior differs by CPU; the PRM and 68k.hax.com reference CPU-specific behavior for overflow V/N.

**Hatari** distinguishes MULU/MULS overflow flags by CPU (68000/010 vs 020+).

**MC68K:** Single flag model. Cross-check against M68000PM Section 4 for exact CPU-specific requirements.

**Recommendation:** Verify MUL overflow semantics in M68000PM and add CPU-dependent logic if required by spec.

---

### 1.5 BCD (ABCD/SBCD/NBCD) Invalid Inputs

Both emulators document that invalid BCD nibbles ($A–$F) behave differently from real silicon. MC68K uses Flamewing's implementation.

**Status:** Known gap; no change required unless targeting full silicon fidelity.

---

### 1.6 FPU: 80-bit vs 64-bit Storage

**Hatari:** 80-bit extended precision (softfloat).  
**MC68K:** C# `double` (64-bit IEEE 754).

**Impact:** Possible precision loss for edge cases (very large/small values, NaNs). The M68000PM FPU section specifies 80-bit extended format for 68881/68882.

**Recommendation:** Add FP tests that exercise documented range limits; document 64-bit limitation.

---

### 1.7 MMU: 68030 vs 68040 Register Mapping

**MC68K** uses a common register set for 68030 PMOVE and 68040 MOVEC. 68030 PMOVE `regSelect` values must match the Motorola 68030 User's Manual.

**Recommendation:** Verify `regSelect` mapping against the MC68030 User's Manual and Hatari `cpummu030.c`.

---

### 1.8 68030 MMU: No Actual Translation

**MC68K:** MMU instructions (PFLUSH, PTEST, PMOVE, PLOAD) are stubbed; no real translation or page faults.

**Hatari:** Full 68030 MMU translation in `cpummu030.c`.

**Impact:** MMU tests validate decode and register R/W only, not translation or faults.

---

### 1.9 MOVEC 68030 CACR Read Mask

**MC68K** uses `CACR & 0x3111`. The 68030 CACR has specific read/write masks per the MC68030 User's Manual.

**Recommendation:** Verify CACR mask against Motorola 68030 documentation.

---

### 1.10 Exception Frame Format B Internal Fields

**Motorola spec (M68000PM Appendix B):** Format $A = Short Bus Cycle, Format $B = Long Bus Cycle for 68020/030 bus/address errors. Format B includes internal/version/pipe fields.

**MC68K:** Uses Format $B for all bus/address errors; many internal fields are zeroed. Hatari fills more fields from processor state.

**Recommendation:** Add Format B field tests per M68000PM Appendix B figures B-11, B-12.

---

### 1.11 T0 Trace (Trace-on-Flow-Change)

**Motorola spec:** T0 trace triggers a trace exception on flow changes (branches, jumps). See M68000PM status register and trace descriptions.

**MC68K:** T0 stored/restored in SR but not acted upon. Hatari implements trace-on-flow-change.

**Recommendation:** Implement T0 trace or document as unsupported.

---

## 2. Potential Bugs

### 2.1 RTE Format 1 Recursion and PC/SR Order

**MC68K** OpRTE recursively handles Format 1 throwaway frames. Malformed stack could cause incorrect SR/PC restoration.

**Recommendation:** Add tests for Format 1 RTE with correct stack layout.

---

### 2.2 RTE Format A vs Format B Selection

**Motorola spec (M68000PM Appendix B):** Format $A = Short Bus Cycle (e.g. last write fault); Format $B = Long Bus Cycle (e.g. mid-instruction fault).

**MC68K** always uses Format $B. Kernels expecting Format $A for short faults may see incorrect layout.

**Recommendation:** Implement fault-type detection and select Format $A vs $B per spec.

---

### 2.3 Interrupt Pending Check

Level 7 always taken; matches spec. Ensure host clears `PendingInterruptLevel` and `PendingInterruptVector` after processing.

---

### 2.4 DIVS `0x80000000 / -1` Overflow

**Spec (68k.hax.com, M68000PM):** Overflow; operands unchanged, V=1. See [DIVS](http://68k.hax.com/DIVS).

**MC68K:** Must treat as overflow (no write). If it writes a result, that is a spec violation.

---

### 2.5 DIV Word Overflow: N Flag for 68010

**Spec:** N and Z are **undefined** on overflow. Hatari's 68010-specific N is reverse-engineered.

**MC68K:** Any N value is spec-compliant. Matching Hatari is a compatibility choice.

---

## 3. Test Gaps and Recommendations

Same as original report (MMU, FPU, 68020+ supervisor, DIV/MUL/CHK CPU-level, exception frames, general infrastructure). Add spec-based assertions where the PRM defines behavior; for undefined flags, tests can assert Hatari compatibility if that is a goal.

---

## 4. Summary Priority Matrix

| Area | Spec-defined? | Severity | Recommendation |
|------|---------------|----------|----------------|
| DIV overflow (operands unchanged, V=1) | Yes | High | Fix if violated |
| DIVS 0x80000000/-1, DIVS.L INT_MIN/-1 | Yes (overflow) | High | Treat as overflow |
| DIV/MUL/CHK undefined N/Z/V/C | No (undefined) | Medium | Optional Hatari compatibility |
| CHK2 Z, C; signed/unsigned mode | Yes | Medium | Implement per spec |
| RTE Format A vs B | Yes (Appendix B) | Medium | Implement per fault type |
| MMU, T0 trace, Format B fields | Yes | Medium/Low | Per PRM / User's Manual |

---

## 5. Hatari Reference Files

- `src/cpu/newcpu_common.c` — DIV/MUL/CHK/BCD flag helpers
- `src/cpu/newcpu.c` — Execution, exceptions, RTE
- `src/cpu/cpummu030.c` — 68030 MMU
- `src/cpu/fpp.c` — FPU (68881/82/040)
- `src/cpu/gencpu.c` — Instruction generation, exception frames
- `tests/cpu/`, `tests/cycles/`, `tests/buserror/`
- `doc/cpu-tests-020-030.md` (Hatari repo)

---

*End of report. No code was modified; this is an analysis and recommendation document only. All spec claims are traceable to M68000PM or 68k.hax.com (Motorola-derived).*

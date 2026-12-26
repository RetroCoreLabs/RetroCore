# MC68020/030 Completion Plan

Generated: 2026-03-22
Source: Critical review of implementations against Hatari cpu-tests-020-030.md, MacEmu 68020_68030_cpu_emulation_reference.md, and Musashi m68k_in.c

---

## Priority 1: Correctness Bugs (Must Fix)

### 1. Exception Frame Formats — Format $2 Missing
**Risk: HIGH**
ProcessException uses Format 0 for ALL exceptions. Per Motorola spec and MacEmu reference, vectors 5 (DivByZero), 6 (CHK), 7 (TRAPV), and 9 (Trace) on 68010+ require Format $2 (6-word frame with instruction address appended). This is critical for any OS exception handler that inspects the format word.
- File: `src/ExceptionHandling.cs`

### 2. Interrupt M-bit Throwaway Frame Missing
**Risk: HIGH**
When M=1 and an interrupt occurs on 68020+, a Format $1 throwaway frame must be pushed on MSP BEFORE switching to ISP and pushing the real frame. The throwaway frame allows RTE to detect and restore the MSP/ISP context. Without this, any OS using MSP/ISP separation (e.g., AmigaOS) will malfunction.
- File: `src/ExceptionHandling.cs`

### 3. CHK2/CMP2 Signed Range Comparison
**Risk: MEDIUM**
The implementation only uses unsigned comparison. Per Motorola spec, when lower > upper (interpreted as signed bounds), signed comparison must be used. The current code incorrectly treats wrapped ranges as unsigned.
- File: `src/Templates/CHK2.template.cs`

### 4. DIVL INT_MIN / -1 Guard
**Risk: MEDIUM**
In C#, `int.MinValue / -1` can cause OverflowException in checked contexts or platform-dependent behavior. Musashi explicitly guards this case. Must add guard for both 32/32 and 64/32 signed paths.
- File: `src/Templates/DIVL.template.cs`

### 5. CALLM/RTM Must Be 68020-Only
**Risk: MEDIUM**
CALLM and RTM were removed in 68030. The `[Opcode(Cpu = CpuLevel.M68020)]` attribute registers them for all levels >= 68020 in the dispatch table builder. Need to verify or fix that these dispatch to ILLEGAL on 68030.
- File: `src/Templates/CALLM.template.cs`
- File: `src/DispatchTableBuilder.cs` (verify filtering logic)

---

## Priority 2: Missing Edge Cases

### 6. DIVL Overflow Flag Behavior
Musashi only sets V on overflow and returns (N/Z/C unchanged). Current code also clears C. While N/Z are undefined per spec, matching Musashi maximizes compatibility.
- File: `src/Templates/DIVL.template.cs`

### 7. RTE Format $9 Support
Format $9 (coprocessor mid-instruction, 12 bytes) not handled. Needed if FPU emulation is added.
- File: `src/Templates/RTS.template.cs`

### 8. CACR 68030 Write/Read Masks
Write mask should be 0x3F13 for 68030 (vs 0x0F for 68020). Read mask should be 0x3111 (self-clearing bits CE/C/CED/CD read as 0).
- File: `src/Templates/MOVEC.template.cs`

### 9. CAS Byte VFlag/CFlag Dead Code
Lines 40-44 in OpCAS_Byte compute flags twice — first computation immediately overwritten. Cleanup needed.
- File: `src/Templates/CAS.template.cs`

### 10. Bitfield WriteMemField Dead Code
Variable `extraVal` computed but never used in 5th-byte path. The actual byte construction logic works but is fragile.
- File: `src/Templates/BF.template.cs`

---

## Priority 3: Test Coverage Gaps

### 11. DIVL Tests Needed
- Signed INT_MIN / -1 (both 32/32 and 64/32)
- 64/32 signed negative dividend
- Memory operand as divisor
- Dr == Dq in 32/32 mode (remainder discarded)

### 12. Bitfield Tests Needed
- Memory operand with negative offset
- Memory operand spanning 5th byte boundary
- Register-specified offset AND width simultaneously
- Width = 0 (encoding for 32 bits)
- BFINS, BFCHG, BFSET, BFFFO on memory operands

### 13. CAS/CAS2 Tests Needed
- CAS byte (no byte test exists)
- CAS2 word form
- CAS2 first-equal-second-not-equal path
- CAS flag verification (N, V, C)

### 14. CHK2/CMP2 Tests Needed
- Signed range (lower > upper)
- Address register comparison
- Byte and long sizes

### 15. PACK/UNPK Tests Needed
- Memory-to-memory mode

### 16. Exception Handling Tests Needed
- Verify Format $2 for CHK/TRAPV/DivByZero
- Verify Format $1 throwaway frame for interrupt with M=1
- RTE with Format $2 frame

### 17. CALLM/RTM Tests Needed
- Verify ILLEGAL on 68030

---

## Priority 4: 68030-Specific Items

### 18. CACR 68030 Mask
Write: 0x3F13, Read: 0x3111. Currently hardcoded to 68020 values.

### 19. T0 Trace-on-Flow-Change
Flag stored/restored but never triggers trace exception. Low priority unless running OS that uses it.

### 20. Format $A (Short Bus Fault)
Always generates Format $B. Format $A for last-write faults would be more accurate but low priority.

---

## Execution Order

Phase 3A: Fix Priority 1 bugs (items 1-5)
Phase 3B: Fix Priority 2 edge cases (items 6-10)
Phase 3C: Add Priority 3 tests (items 11-17)
Phase 3D: 68030-specific (items 18-20)

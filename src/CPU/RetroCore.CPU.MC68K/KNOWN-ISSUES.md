# Known Issues — RetroCore.CPU.MC68K

## BCD Instructions: Invalid Input Carry/Borrow Mismatch

**Affected instructions:** ABCD, SBCD, NBCD

**Status:** Open. The rule the chip follows for invalid digits is not known to us.

### Summary

When BCD instructions (ABCD, SBCD, NBCD) receive **invalid BCD inputs** (nibble values $A-$F), our emulator produces carry/borrow flag results that differ from real MC68000 silicon. This affects approximately 135 out of 65,536 input pairs per instruction.

For **valid BCD inputs** (nibble values $0-$9), all results match real hardware exactly. The SingleStep test suite validates 8,065 test vectors per BCD instruction with 100% pass rate.

### Details

The MicroCoreLabs MCL68 test suite exhaustively tests all 256x256 byte input combinations for BCD instructions. Real MC68000 hardware produces specific carry counts for these exhaustive tests:

| Instruction | Check       | Hardware Expected | Emulator Produces | Difference |
|-------------|-------------|-------------------|-------------------|------------|
| ABCD (X=0)  | Carry count | $5AFC (23,292)    | $5C0A (23,562)    | +270       |
| SBCD (X=0)  | Carry count | $5C0A (23,562)    | differs           | ~270       |
| NBCD         | C count     | $99 (153)         | differs           | varies     |

The discrepancy is 270 total (135 input pairs x 2 for register+memory modes), representing approximately 0.4% of all input combinations.

### Root Cause

The emulator corrects each digit with the rule for valid BCD. The MCL68 figures in the table show that the real MC68000 gives another carry for some invalid digits. The M68000 Family Programmer's Reference Manual (pages 4-2, 4-141 and 4-170) gives no rule for them, and no other document that does was found.

### Impact

- **No impact on real software**: Valid programs only pass valid BCD digits ($0-$9). Invalid BCD inputs are undefined behavior per the Motorola programmer's reference manual.
- **MCL68 integration test**: The patched variant (`MCL68_TestSuite_WithBcdPatches`) NOPs out 18 BCD comparison checks and passes all remaining tests. The unpatched variant (`MCL68_TestSuite_AllOpcodes`) is marked `[Explicit]` and fails at the ABCD section.

### Patched MCL68 Addresses

ABCD (6 patches): `$2D7E`, `$2D86`, `$2D8E`, `$2DF8`, `$2E00`, `$2E08`
SBCD (6 patches): `$2E94`, `$2E9C`, `$2EA4`, `$2F0E`, `$2F16`, `$2F1E`
NBCD (6 patches): `$2F7A`, `$2F82`, `$2F8A`, `$2FCC`, `$2FD4`, `$2FDC`

### 68020+ BCD V-Flag Difference

On 68020 and later the emulator always clears V for the BCD operations (ABCD, SBCD, NBCD). On 68000/68010 it computes V from the change of bit 7 during the BCD correction.

The M68000 Family Programmer's Reference Manual (pages 4-2, 4-141 and 4-170) calls N and V undefined after these instructions for the whole family. No document found for V = 0 on the 68020 and 68030, and it is not measured on a chip here. 68040/060 BCD flag behavior is NOT verified either.

Our emulator: the BCD core functions check `cpu.Is020Plus` and force V=0 on 68020+, while on 68000/68010 V shows whether the decimal correction changed bit 7. Covered by 6 dedicated tests (3 per CPU level).

### References

- [Flamewing 68k-bcd-verifier](https://github.com/flamewing/68k-bcd-verifier) — BCD algorithm comparison tool
- [MAME PR #2660](https://github.com/mamedev/mame/pull/2660) — notaz BCD fix for Musashi
- [MCL68 Test Suite](https://github.com/MicroCoreLabs/Projects/tree/master/MCL68/MC68000_Test_Code) — MicroCoreLabs exhaustive test

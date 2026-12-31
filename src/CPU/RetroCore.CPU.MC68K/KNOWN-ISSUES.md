# Known Issues — RetroCore.CPU.MC68K

## BCD Instructions: Invalid Input Carry/Borrow Mismatch

**Affected instructions:** ABCD, SBCD, NBCD

**Status:** Industry-wide unsolved problem. Not specific to this emulator.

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

All known MC68000 emulators exhibit the same discrepancy:

- **Moira/vAmiga** (dirkwhoffmann) — same wrong carry count
- **MAME Musashi** (with notaz BCD fix PR #2660) — same wrong carry count
- **MAME microcoded 68000 core** — same wrong carry count
- **Flamewing bcd-emul.cc** — same wrong carry count
- **BlastEm** — same wrong carry count

The real MC68000 silicon likely uses internal microcode for BCD correction that has never been fully reverse-engineered for invalid input handling. All emulator authors use algorithmic approximations that are correct for valid BCD but diverge for invalid inputs.

### Impact

- **No impact on real software**: Valid programs only pass valid BCD digits ($0-$9). Invalid BCD inputs are undefined behavior per the Motorola programmer's reference manual.
- **MCL68 integration test**: The patched variant (`MCL68_TestSuite_WithBcdPatches`) NOPs out 18 BCD comparison checks and passes all remaining tests. The unpatched variant (`MCL68_TestSuite_AllOpcodes`) is marked `[Explicit]` and fails at the ABCD section.

### Patched MCL68 Addresses

ABCD (6 patches): `$2D7E`, `$2D86`, `$2D8E`, `$2DF8`, `$2E00`, `$2E08`
SBCD (6 patches): `$2E94`, `$2E9C`, `$2EA4`, `$2F0E`, `$2F16`, `$2F1E`
NBCD (6 patches): `$2F7A`, `$2F82`, `$2F8A`, `$2FCC`, `$2FD4`, `$2FDC`

### 68020+ BCD V-Flag Difference

On 68020/68030 silicon, the V flag is **always cleared to 0** for all BCD operations (ABCD, SBCD, NBCD). This differs from 68000/68010 silicon, which computes V from MSB transitions during BCD correction. The difference is due to different microcode on the 68020+ die.

Verified against two independent references: Moira (`MoiraALU_cpp.h`, `bcd()`, sets `v = 0` for the `C68020` core) and WinUAE (`gencpu.cpp`, `xBCD_KEEPS_V_FLAG = 2`, emits `SET_VFLG(0)` for cpu_level 2-3). Note WinUAE marks 68040+ (`xBCD_KEEPS_N_FLAG = 4`) as behaving differently again — 68040/060 BCD flag behavior is NOT verified here.

Our emulator: the BCD core functions check `cpu.Is020Plus` and force V=0 on 68020+, while on 68000/68010 V shows whether the decimal correction changed bit 7. Covered by 6 dedicated tests (3 per CPU level).

### References

- [Flamewing 68k-bcd-verifier](https://github.com/flamewing/68k-bcd-verifier) — BCD algorithm comparison tool
- [MAME PR #2660](https://github.com/mamedev/mame/pull/2660) — notaz BCD fix for Musashi
- [Moira](https://github.com/dirkwhoffmann/Moira) — dirkwhoffmann's cycle-accurate 68K core
- [MCL68 Test Suite](https://github.com/MicroCoreLabs/Projects/tree/master/MCL68/MC68000_Test_Code) — MicroCoreLabs exhaustive test

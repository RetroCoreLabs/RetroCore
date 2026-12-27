# Changelog — RetroCore.Common.SoftFloat

## Unreleased — 80-bit extended (x87)

- `ExtF80` and `Float80`: the 80-bit extended format translated from the same SoftFloat
  commit, with SoftFloat's **8086 specialization** (kept separate from the RISC-V one, which
  binary16/32/64 keep): add, subtract, multiply, divide, square root, `RoundToInt`, the six
  comparisons, signaling-NaN test, `ToF32`, `ToF64`, `ToI32`, `ToI64`, `FromI32`, `FromI64`,
  `FromF32`, `FromF64`. NaN payloads are passed on, the larger significand wins, the default
  NaN is `0xFFFF:C000000000000000`, invalid conversions to an integer give the smallest
  integer, tininess after rounding.
- `SoftFloatState.ExtF80RoundingPrecision` (SoftFloat's `extF80_roundingPrecision`: 32, 64 or
  80; 0, the default, means 80) for add, subtract, multiply, divide and square root.
- `SoftFloatState.RoundedUp`, our addition, not SoftFloat's: set when a rounding increased the
  magnitude of the result, for the x87 status bit C1. The 80-bit rounding and the binary32 and
  binary64 rounding set it; their results and flags are unchanged.
- The rounding to a signed integer takes its invalid results as arguments, so one translation
  serves both specializations; the RISC-V results are unchanged.
- Tests: 24 cases for the 80-bit format worked out by hand. No TestFloat vectors for it yet.
- Tests: the 503 TestFloat vector tests run only when asked for (`[Explicit]`). When a vector file is
  missing, that run makes them with `build-guests` (testfloat), into the data folder in use.

## 0.2.0 — binary16

- Half precision (`F16`, values as `ushort` bit patterns), translated from the same
  SoftFloat commit with the RISC-V specialization (canonical NaN `0x7E00`): add, subtract,
  multiply, divide, square root, fused multiply-add, the six comparisons, signaling-NaN
  test, `F16.ToF32`, `F16.ToF64`, `F32.ToF16`, `F64.ToF16`, to and from 32- and 64-bit
  signed and unsigned integers. Needed for the RISC-V Zfh extension.
- Division and square root follow the build without `SOFTFLOAT_FAST_DIV32TO16`: they start
  from the reciprocal and reciprocal-square-root tables, with SoftFloat's 64-bit "fast"
  widths kept where the x86-64 build keeps them.
- `F16.ToI64` ends in SoftFloat's 32-bit integer rounding, as `f16_to_i64` does at this
  commit; every finite binary16 value fits in 32 bits.
- Tests: `build-guests.ps1 -Only testfloat` now also writes 185 binary16 vector files
  (32,993,776 vectors), for 503 files and 99,999,488 vectors in all; every one passes with
  exact result bits and flags. Six more cases worked by hand from IEEE 754-2008 (1 + 1, the
  largest finite value 0x7BFF, overflow, the smallest subnormal 0x0001, a signaling NaN
  operand, invalid and divide-by-zero), 25 in all.

## 0.1.0 — binary32 and binary64 from Berkeley SoftFloat 3e

- C# translation of Berkeley SoftFloat Release 3e (commit `0a5ad29`) with the RISC-V
  specialization, for binary32 (`F32`) and binary64 (`F64`): add, subtract, multiply,
  divide, square root, fused multiply-add, the six comparisons, signaling-NaN test,
  conversion between the two formats, to and from 32- and 64-bit signed and unsigned
  integers.
- Five rounding modes and five exception flags in a caller-owned `SoftFloatState`, passed
  by `ref`; no global state. Canonical NaN results, tininess after rounding, RISC-V
  results for invalid conversions to an integer.
- Follows the `SOFTFLOAT_FAST_INT64` build without `SOFTFLOAT_FAST_DIV64TO32`: the
  table-driven reciprocal and reciprocal-square-root approximations are translated with
  their tables.
- Tests: 318 Berkeley TestFloat vector files (67,005,712 vectors, `testfloat_gen` at
  commit `a9c849f`), result bits and flags compared exactly, all passing; 19 cases worked
  by hand from IEEE 754-2008. `build-guests.ps1 -Only testfloat` makes the vectors.

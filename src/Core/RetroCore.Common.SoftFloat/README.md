# RetroCore.Common.SoftFloat

IEEE 754 binary16, binary32 and binary64 arithmetic, and the 80-bit extended format of the
Intel x87, in software, for emulated floating-point units.
It is a C# translation of part of **Berkeley SoftFloat Release 3e** by John R. Hauser
(the `ucb-bar/berkeley-softfloat-3` repository at commit `0a5ad29`), with SoftFloat's
**RISC-V specialization**:

- every NaN result is the canonical NaN (`0x7E00`, `0x7FC00000`, `0x7FF8000000000000`), and a
  signaling NaN operand raises the invalid flag;
- tininess is detected after rounding;
- an invalid conversion to an integer gives the RISC-V result (NaN and large positive
  values give the largest integer, large negative values the smallest, 0 for unsigned).

The 80-bit extended format (`ExtF80`) uses SoftFloat's **8086 specialization** instead, the
x87 rules, kept separate so binary16/32/64 do not change:

- a NaN operand's sign and payload are passed on, made quiet by setting bit 62; with two NaN
  operands the one with the larger significand wins; a signaling NaN raises invalid;
- a NaN the operation makes itself is the "real indefinite" `0xFFFF:C000000000000000`, and
  conversions to binary32 and binary64 keep the payload (their default NaNs are `0xFFC00000`
  and `0xFFF8000000000000`);
- an invalid conversion to an integer gives the "integer indefinite", the smallest integer;
- tininess is detected after rounding.

The translation keeps SoftFloat's algorithm step by step, with the same intermediate
widths: the significand arithmetic, the 128-bit helpers built from 64-bit halves, and the
table-driven reciprocal and reciprocal-square-root approximations that division and square
root start from. No host `float`, `double` or `Math` call is used anywhere; a host double
could not even hold the intermediate values.

## What is in it

`F16` (half precision, values as `ushort` bit patterns), `F32` (values as `uint` bit patterns)
and `F64` (values as `ulong` bit patterns), each with:

- `Add`, `Sub`, `Mul`, `Div`, `Sqrt`, `MulAdd` (fused, one rounding)
- `Eq`, `Lt`, `Le` (quiet equality, signaling order), `EqSignaling`, `LtQuiet`, `LeQuiet`
- `IsSignalingNaN`
- `F16.ToF32`, `F16.ToF64`, `F32.ToF16`, `F32.ToF64`, `F64.ToF16`, `F64.ToF32`
- `ToI32`, `ToUI32`, `ToI64`, `ToUI64`, taking the rounding mode and an `exact` flag as
  SoftFloat's do
- `FromI32`, `FromUI32`, `FromI64`, `FromUI64`

`ExtF80`, 80-bit extended precision, values as a `Float80` (the 16-bit sign and exponent
field and the 64-bit significand with its explicit integer bit, kept exactly as stored):

- `Add`, `Sub`, `Mul`, `Div`, `Sqrt`, rounded to the precision in
  `SoftFloatState.ExtF80RoundingPrecision` (SoftFloat's `extF80_roundingPrecision`: 32, 64,
  or 80; 0, the default, means 80)
- `RoundToInt`, taking the rounding mode and an `exact` flag
- `Eq`, `Lt`, `Le`, `EqSignaling`, `LtQuiet`, `LeQuiet`, `IsSignalingNaN`
- `ToF32`, `ToF64`, `ToI32`, `ToI64`, `FromI32`, `FromI64`, `FromF32`, `FromF64`

One addition that is not SoftFloat's: `SoftFloatState.RoundedUp` is set when a rounding made
the magnitude of the result larger than the exact result (the significand was rounded up, or
an overflow gave infinity), which the x87 reports in status bit C1. The 80-bit rounding and the
binary32 and binary64 rounding set it; they only ever set it, and the caller clears it before
each operation. It changes no result and no flag.

The rounding mode and the five exception flags live in a `SoftFloatState` struct that the
caller owns and passes by `ref`. There is no global or thread-static state: each emulated
hart keeps its own. Operations only set flags, never clear them, the way the RISC-V
`fflags` field collects them. The `RoundingMode` values (`NearEven`, `MinMag`, `Min`, `Max`,
`NearMaxMag`) and the `ExceptionFlags` bits are SoftFloat's, which are also the RISC-V
`frm` and `fflags` encodings.

```csharp
using RetroCore.Common.SoftFloat;

SoftFloatState fp = new SoftFloatState(RoundingMode.NearEven);
ulong sum = F64.Add(0x3FB999999999999A, 0x3FC999999999999A, ref fp);  // 0.1 + 0.2
// sum == 0x3FD3333333333334, fp.ExceptionFlags == ExceptionFlags.Inexact
```

Not translated: bfloat16 and 128-bit formats; `rem` (all formats); `roundToInt` for
binary16/32/64; for the 80-bit format `extF80_rem`, the conversions to and from binary16,
binary128 and unsigned integers, the `_r_minMag` conversions and the `extF80M_*` variants that
pass values by pointer; and SoftFloat's round-to-odd mode (no RISC-V or x87 instruction uses
it).

## Which SoftFloat build it follows

SoftFloat compiles differently depending on a few switches. This translation follows the
`build/Linux-x86_64-GCC` build, which sets `SOFTFLOAT_FAST_INT64` (64-bit helpers), but with
`SOFTFLOAT_FAST_DIV32TO16` and `SOFTFLOAT_FAST_DIV64TO32` taken out of that build's default
options. Without them, the reciprocal approximation is the table-driven one, not a host
64-by-32 (or, for binary16, 32-by-16) integer division. The vector build passes the same reduced options. Leading-zero counts use the processor's count instruction
instead of SoftFloat's 256-entry table; both give the same exact integer.

## Tests

Every function is checked against **Berkeley TestFloat** vectors: `testfloat_gen` (the
`ucb-bar/berkeley-testfloat-3` repository at commit `a9c849f`) linked against SoftFloat built
with the RISC-V specialization and the same switches. Each vector's result bits and all five
flags must match exactly. There is one file per function and rounding mode (and, for the
conversions to an integer, with and without the inexact flag), at TestFloat level 1, plus
level 2 for the one-operand functions: 503 files, 99,999,488 vectors. Of those, 185 files and
32,993,776 vectors are for binary16. There are no TestFloat vectors for the 80-bit format
yet: they need a second SoftFloat build with the 8086 specialization in the vector script.

The vectors are about 1.2 GB gzipped and are not in the repository. The tests that read them are
marked explicit: they run only when asked for by name.

```
dotnet test src/Core/RetroCore.Common.SoftFloat/tests -c Release --filter "FullyQualifiedName~TestFloatVectorTests" --logger "console;verbosity=normal"
```

When a vector file is missing, that run makes them all first, with
`src/eng/scripts/riscv/build-guests.sh` (on Windows `build-guests.ps1`, which runs it in WSL): it
downloads the two Berkeley repositories at the pinned commits, builds the generator and writes the
files into `Machines/RiscV/softfloat` in the RetroCore data folder. It needs git, make and gcc. This
takes long, but only once; the logger option shows how it goes. If it fails, every test fails with the
command and the end of its output.

A handful of cases worked by hand from IEEE 754-2008 (0.1 + 0.2, sqrt(-1), 1/0, the sign of an exact zero, a
signaling NaN operand, and for binary16 the largest finite value, overflow and the smallest
subnormal) run without the vectors, and so do 24 cases for the 80-bit format worked out by hand
(1/3 at the three precisions, sqrt(2), 0.1 through binary64, overflow, underflow with tininess
after rounding, the 8086 NaN rules, the integer indefinite, `RoundToInt` in the four x87
modes, and `RoundedUp`).

## License

BSD-3-Clause, the licence of Berkeley SoftFloat, which a translation keeps — see
[LICENSE](LICENSE). Copyright 2011-2018 The Regents of the University of California; C#
translation copyright (c) 2026 Ronny Hansen.

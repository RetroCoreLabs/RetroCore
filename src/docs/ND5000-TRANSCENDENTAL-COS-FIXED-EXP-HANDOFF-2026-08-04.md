# ND-5000 transcendentals: COS fixed, EXP root-caused — handoff (2026-08-04)

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\docs\ND5000-TRANSCENDENTAL-COS-FIXED-EXP-HANDOFF-2026-08-04.md`

Scope: the `CpuND5000UC` microword CPU's single-precision transcendentals
(`FloatManualCoverageTests.Transcendental_Value_Manual_OPEN`, cases SIN/COS/EXP).
Sibling skill: `nd5000-microcode`.

## TL;DR

- **SIN 0.5** — was already green.
- **COS 0.5** — **FIXED and committed** (`67c166c6d`). Root cause was NOT a "double
  reduction numerics" bug (the old note was wrong); it was an off-by-one in the
  integer-round helper `INTRF_U`, caused by an LC-load / LCDECR pipeline interaction.
- **EXP 1.0** — still RED. Reduction is now correct; the remaining defect is the final
  `2^k` exponent scale being exactly **one power of two short** (returns 1.359, wants
  2.718). Localized but not yet fixed.
- Red count for the package went **8 -> 7**. Zero regressions (DIVD / getbf / integer
  divide / 24k-vector sweep all intact; sweep match actually rose to 22330).

## How it was found (technique — reuse this)

Per the `nd5000-microcode` "settle it by EXECUTING the routine" rule: run the instruction
on the real B30 store and TRACE it, because the microword CPU IS the authority.

1. A temp diagnostic test cold-booted the CPU (`NewBootedCpu` — the FPP constant table is
   loaded by the RESET microprogram, so sin/cos/exp MUST boot first), ran `COS 0.5` /
   `EXP 1.0`, and logged every double-AAP and single-AAP compute (operands + result,
   decoded to host doubles).
2. A second per-tick pass dumped `Mpc` (octal) + the SC registers + LC + status flags over
   the `INTRF_U` / `XREDU_F` / `EXPF` windows.
3. Raw microwords were read straight from `MICRO-5800-B30.DATA` (never trust the `.md` for
   SARG/MARG/ORCON/SCAL — they mis-render; all OTHER fields are fine) to confirm field
   values (e.g. `A_OP` at 025703, the SARG immediate at 020344).

All diagnostics were deleted after use (`_ReduDiag.cs`, `_ExpDiag.cs`, the `TraceDf` hooks).

## COS 0.5 — the fix (landed)

cos(0.5) returned `0xC0400000` (negative) instead of +0.877.

The reduction path is `XREDU_F` (@026106). For cos it adds a +0.5 (=pi/2 in units of pi)
so the quotient is `(x+pi/2)/pi = 0.659`, then calls `INTRF_U` (@020343) to round that to
the octant count n (must be 1). SIN never hits `INTRF_U` — its n=0 fast path @026106
`COND,Q0` jumps straight past — which is exactly why sin was green and cos was not.

`INTRF_U` rounds by:
- `EXPISO` @020343 -> `SC1 = exp field = 256`.
- `INTRF#` @020344: `D,LC := SARG(0427=279) - SC1 = 23`  (279 = 256 + 23 = "23 fraction
  bits"; the raw immediate IS 279, verified from the DATA — not a `.md` mis-render).
- `INTRF_1` @020345 / @020346 `LCDECR` -> LC must become **22**.
- @020350 `SC5 += 1<<LC`  (the rounding increment), then mask.

With LC=22 the increment `1<<22` lands in the mantissa and INTRF returns **1.0**. But the
`D,LC` load (LcLoadLatency=3) was still in flight when the straight-line `LCDECR` @020346
fired, so the decrement hit the STALE counter and was discarded when the load committed —
LC stayed **23**, `1<<23` bumped the EXPONENT field, and INTRF returned **2.0**. That made
the reduced argument `x - 1.5*pi = -4.21` instead of `-1.07`, and the polynomial produced
the wrong sign.

**Fix** (`CpuND5000UC.cs`, the `LCDECR` block): a straight-line `LCDECR` now COMPOSES its
decrement into the pending LC-load pipeline stages, so the load commits as 22. Divide-step
words (`Q,Q*DIV` / `QReg==2`) are EXCLUDED, so `DIV_64`'s required "lost first decrement"
(the §9.14 "end-of-F load wins" behaviour that DIVD depends on) is untouched. This is the
same §9.14 conflict the DIV_64 note at that block describes — the discriminator (loop vs
straight-line, via `QReg==2`) is what lets both live.

## EXP 1.0 — root cause (NOT yet fixed)

Post-COS-fix, EXP's reduction is now **correct**: `INTRF(1.4427)=1`, reduced arg r=0.307,
k=1. The polynomial gives `exp(0.307)` as mantissa 0.6796 (`0x4016FC20`, exp field 256).
The final `2^k` scale (`FWRITE_X` @027451, `SC5 += SC2` as an integer add to the exponent
field) adds `SC2 = 0x400000` = **one** exponent step -> `0x4056FC20` = 1.359. The correct
answer 2.718 needs **two** steps (`SC2 = 0x800000`, exp field 258).

Where SC2 comes from:
- @025703 `ALU,A Q,F AAP2,IMUL A,BM26 B,SC2 D,SC2` — computes the scale
  `IMUL(BM26, k+1) = BM26 * 2`. `BM26 = 1<<22 = 0x400000` (A_OP=22, verified from DATA;
  matches the pattern BM36=`0x40000000`=1<<30). So the IMUL PRODUCT is `0x800000` (2 steps).
- BUT this word has `QReg==1` (`Q,F`), and `CpuND5000UC.cs` (AapCtrl==84 block) deliberately
  does NOT let the IMUL product override the F-bus for `QReg==1` words — so `D,SC2` stores
  `ALU,A = BM26 = 0x400000` (one step), and that is what flows via @025710 `D,SRF16` and
  @025717 back into SC2 and finally into the @027451 exponent add.

So the scale is short by exactly the `k+1` factor: `0x400000` (BM26 alone) instead of
`0x800000` (BM26 * (k+1)).

**Tried and REVERTED** (2026-08-04): making IMUL(84) write its product for `QReg==1`
(the DIVF case that motivated the guard is IMUL**U** / ctrl 86, a separate branch, so it
was safe from). It did NOT fix EXP (value unchanged) and was reverted — the product does
not reach SC2 the way a same-word override assumes, so the delivery is via a later AAPSYNC
that my engine is not routing into SC2. **Next step:** trace where the IMUL(84) product is
supposed to be delivered (which later `AAPSYNC` word reads it) between @025703 and the
@025710 `D,SRF16`, and route it there — OR confirm the `k+1` (@025702 `CRYF,ONE`) is meant
to be consumed by the IMUL and fix the operand/latch timing so SC2 ends up `0x800000`.
The whole defect is contained in `EXPF` @025702-025717 + `FWRITE_X` @027451; the reduction
and polynomial are correct.

## Remaining red in the package (7)

- `Entt` / `Rett` — honest gaps (the microword engine can't drive the 50-arg trap-register
  frame). Correctly red.
- `EXP 1.0` — above.
- `BothEngines` / `StartThenMonitorCall` — need the functional-swapper oracle integration.
- `lregbl` / `lcntxt` — need verified IMAP metadata for those opcodes.

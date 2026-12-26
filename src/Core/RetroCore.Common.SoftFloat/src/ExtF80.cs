//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/extF80_add.c, source/extF80_sub.c, source/extF80_mul.c, source/extF80_div.c,
//   source/extF80_sqrt.c, source/extF80_roundToInt.c, source/extF80_eq.c,
//   source/extF80_lt.c, source/extF80_le.c, source/extF80_eq_signaling.c,
//   source/extF80_lt_quiet.c, source/extF80_le_quiet.c, source/extF80_isSignalingNaN.c,
//   source/extF80_to_f32.c, source/extF80_to_f64.c, source/extF80_to_i32.c,
//   source/extF80_to_i64.c, source/i32_to_extF80.c, source/i64_to_extF80.c,
//   source/f32_to_extF80.c, source/f64_to_extF80.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//
// Widths: SoftFloat's uint_fast32_t is 64 bits wide in the x86-64 GCC build. In extF80_div and
// extF80_sqrt the quotient digit q is such a variable, and it is kept as a ulong here so that a
// decrement below zero or an increment past 0xFFFFFFFF behaves as in that build. Where SoftFloat
// passes it to a uint32_t parameter, it is cut to uint, as C does.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// 80-bit extended precision operations, the Intel x87 register format, translated from
    /// Berkeley SoftFloat 3e with the 8086 specialization.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A value is a <see cref="Float80"/>: a 16-bit sign and exponent field and a 64-bit
    /// significand with an explicit integer bit. No host floating-point type is used anywhere.
    /// Every operation that can round or raise a flag takes the caller's
    /// <see cref="SoftFloatState"/> by reference: it reads the rounding mode (and, for add,
    /// subtract, multiply, divide and square root, <see cref="SoftFloatState.ExtF80RoundingPrecision"/>)
    /// from it and ORs the flags it raises into it. The SoftFloat function each method
    /// translates is named in its summary.
    /// </para>
    /// <para>
    /// NaNs follow the 8086 specialization, not the RISC-V one the other formats use: a NaN
    /// operand's sign and payload are passed on, made quiet; with two NaN operands the one with the
    /// larger significand wins; a NaN the operation makes itself is the default NaN
    /// 0xFFFF:C000000000000000; an invalid conversion to an integer gives the smallest integer;
    /// conversions to binary32 and binary64 keep the payload, and their own default NaNs are
    /// 0xFFC00000 and 0xFFF8000000000000. Tininess is detected after rounding.
    /// </para>
    /// <para>
    /// Rounding also sets <see cref="SoftFloatState.RoundedUp"/>, our addition for the x87 C1
    /// status bit; see there.
    /// </para>
    /// </remarks>
    public static class ExtF80
    {
        /// <summary>
        /// Adds two values (extF80_add).
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded sum.
        /// </returns>
        public static Float80 Add(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool signA = Internals.SignExtF80UI64(uiA64);
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            bool signB = Internals.SignExtF80UI64(uiB64);
            if (signA == signB)
            {
                return Internals.AddMagsExtF80(uiA64, uiA0, uiB64, uiB0, signA, ref state);
            }
            else
            {
                return Internals.SubMagsExtF80(uiA64, uiA0, uiB64, uiB0, signA, ref state);
            }
        }

        /// <summary>
        /// Subtracts <paramref name="b"/> from <paramref name="a"/> (extF80_sub).
        /// </summary>
        /// <param name="a">
        /// The value subtracted from.
        /// </param>
        /// <param name="b">
        /// The value subtracted.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded difference.
        /// </returns>
        public static Float80 Sub(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool signA = Internals.SignExtF80UI64(uiA64);
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            bool signB = Internals.SignExtF80UI64(uiB64);
            if (signA == signB)
            {
                return Internals.SubMagsExtF80(uiA64, uiA0, uiB64, uiB0, signA, ref state);
            }
            else
            {
                return Internals.AddMagsExtF80(uiA64, uiA0, uiB64, uiB0, signA, ref state);
            }
        }

        /// <summary>
        /// Multiplies two values (extF80_mul). The 128-bit product of the two significands is
        /// formed whole from 64-bit halves.
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded product.
        /// </returns>
        public static Float80 Mul(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool signA = Internals.SignExtF80UI64(uiA64);
            int expA = Internals.ExpExtF80UI64(uiA64);
            ulong sigA = uiA0;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            bool signB = Internals.SignExtF80UI64(uiB64);
            int expB = Internals.ExpExtF80UI64(uiB64);
            ulong sigB = uiB0;
            bool signZ = signA ^ signB;
            ulong magBits;
            Exp32Sig64 normExpSig;
            U128 uiZ;
            uint uiZ64;
            ulong uiZ0;

            if (expA == 0x7FFF)
            {
                if (((sigA & 0x7FFFFFFFFFFFFFFF) != 0)
                    || ((expB == 0x7FFF) && ((sigB & 0x7FFFFFFFFFFFFFFF) != 0)))
                {
                    goto propagateNaN;
                }

                magBits = (ulong)(uint)expB | sigB;
                goto infArg;
            }

            if (expB == 0x7FFF)
            {
                if ((sigB & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    goto propagateNaN;
                }

                magBits = (ulong)(uint)expA | sigA;
                goto infArg;
            }

            if (expA == 0)
            {
                expA = 1;
            }

            if ((sigA & 0x8000000000000000) == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalExtF80Sig(sigA);
                expA += normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                expB = 1;
            }

            if ((sigB & 0x8000000000000000) == 0)
            {
                if (sigB == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalExtF80Sig(sigB);
                expB += normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            int expZ = expA + expB - 0x3FFE;
            U128 sig128Z = Primitives.Mul64To128(sigA, sigB);
            if (sig128Z.V64 < 0x8000000000000000)
            {
                --expZ;
                sig128Z = Primitives.Add128(sig128Z.V64, sig128Z.V0, sig128Z.V64, sig128Z.V0);
            }

            return Internals.RoundPackToExtF80(signZ, expZ, sig128Z.V64, sig128Z.V0, state.ExtF80RoundingPrecision, ref state);

        propagateNaN:
            uiZ = Specialize8086.PropagateNaNExtF80UI(uiA64, uiA0, uiB64, uiB0, ref state);
            uiZ64 = (uint)uiZ.V64;
            uiZ0 = uiZ.V0;
            goto uiZ;

        infArg:
            if (magBits == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                uiZ64 = Specialize8086.DefaultNaNExtF80UI64;
                uiZ0 = Specialize8086.DefaultNaNExtF80UI0;
            }
            else
            {
                uiZ64 = Internals.PackToExtF80UI64(signZ, 0x7FFF);
                uiZ0 = 0x8000000000000000;
            }

            goto uiZ;

        zero:
            uiZ64 = Internals.PackToExtF80UI64(signZ, 0);
            uiZ0 = 0;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }

        /// <summary>
        /// Divides <paramref name="a"/> by <paramref name="b"/> (extF80_div). Zero divided by
        /// zero and infinity divided by infinity give the default NaN with the invalid flag; any
        /// other nonzero value divided by zero gives infinity with the divide-by-zero flag.
        /// </summary>
        /// <remarks>
        /// From the table-driven reciprocal (<see cref="Primitives.ApproxRecip32_1"/>) of the top
        /// 32 bits of the divisor, the quotient is built 29 bits at a time over three steps, each
        /// corrected by the sign of the remainder; close to a rounding boundary the exact
        /// remainder decides the last bits.
        /// </remarks>
        /// <param name="a">
        /// The dividend.
        /// </param>
        /// <param name="b">
        /// The divisor.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded quotient.
        /// </returns>
        public static Float80 Div(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool signA = Internals.SignExtF80UI64(uiA64);
            int expA = Internals.ExpExtF80UI64(uiA64);
            ulong sigA = uiA0;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            bool signB = Internals.SignExtF80UI64(uiB64);
            int expB = Internals.ExpExtF80UI64(uiB64);
            ulong sigB = uiB0;
            bool signZ = signA ^ signB;
            Exp32Sig64 normExpSig;
            U128 uiZ;
            uint uiZ64;
            ulong uiZ0;

            if (expA == 0x7FFF)
            {
                if ((sigA & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    goto propagateNaN;
                }

                if (expB == 0x7FFF)
                {
                    if ((sigB & 0x7FFFFFFFFFFFFFFF) != 0)
                    {
                        goto propagateNaN;
                    }

                    goto invalid;
                }

                goto infinity;
            }

            if (expB == 0x7FFF)
            {
                if ((sigB & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    goto propagateNaN;
                }

                goto zero;
            }

            if (expB == 0)
            {
                expB = 1;
            }

            if ((sigB & 0x8000000000000000) == 0)
            {
                if (sigB == 0)
                {
                    if (sigA == 0)
                    {
                        goto invalid;
                    }

                    state.ExceptionFlags |= ExceptionFlags.Infinite;
                    goto infinity;
                }

                normExpSig = Internals.NormSubnormalExtF80Sig(sigB);
                expB += normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            if (expA == 0)
            {
                expA = 1;
            }

            if ((sigA & 0x8000000000000000) == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalExtF80Sig(sigA);
                expA += normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = expA - expB + 0x3FFF;
            U128 rem;
            if (sigA < sigB)
            {
                --expZ;
                rem = Primitives.ShortShiftLeft128(0, sigA, 32);
            }
            else
            {
                rem = Primitives.ShortShiftLeft128(0, sigA, 31);
            }

            uint recip32 = Primitives.ApproxRecip32_1((uint)(sigB >> 32));
            ulong sigZ = 0;
            int ix = 2;
            ulong q64;
            ulong q;
            U128 term;
            for (; ; )
            {
                q64 = (ulong)(uint)(rem.V64 >> 2) * recip32;
                q = (q64 + 0x80000000) >> 32;
                --ix;
                if (ix < 0)
                {
                    break;
                }

                rem = Primitives.ShortShiftLeft128(rem.V64, rem.V0, 29);
                term = Primitives.Mul64ByShifted32To128(sigB, (uint)q);
                rem = Primitives.Sub128(rem.V64, rem.V0, term.V64, term.V0);
                if ((rem.V64 & 0x8000000000000000) != 0)
                {
                    --q;
                    rem = Primitives.Add128(rem.V64, rem.V0, sigB >> 32, sigB << 32);
                }

                sigZ = (sigZ << 29) + q;
            }

            if (((q + 1) & 0x3FFFFF) < 2)
            {
                rem = Primitives.ShortShiftLeft128(rem.V64, rem.V0, 29);
                term = Primitives.Mul64ByShifted32To128(sigB, (uint)q);
                rem = Primitives.Sub128(rem.V64, rem.V0, term.V64, term.V0);
                term = Primitives.ShortShiftLeft128(0, sigB, 32);
                if ((rem.V64 & 0x8000000000000000) != 0)
                {
                    --q;
                    rem = Primitives.Add128(rem.V64, rem.V0, term.V64, term.V0);
                }
                else if (Primitives.Le128(term.V64, term.V0, rem.V64, rem.V0))
                {
                    ++q;
                    rem = Primitives.Sub128(rem.V64, rem.V0, term.V64, term.V0);
                }

                if ((rem.V64 | rem.V0) != 0)
                {
                    q |= 1;
                }
            }

            sigZ = (sigZ << 6) + (q >> 23);
            ulong sigZExtra = q << 41;
            return Internals.RoundPackToExtF80(signZ, expZ, sigZ, sigZExtra, state.ExtF80RoundingPrecision, ref state);

        propagateNaN:
            uiZ = Specialize8086.PropagateNaNExtF80UI(uiA64, uiA0, uiB64, uiB0, ref state);
            uiZ64 = (uint)uiZ.V64;
            uiZ0 = uiZ.V0;
            goto uiZ;

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            uiZ64 = Specialize8086.DefaultNaNExtF80UI64;
            uiZ0 = Specialize8086.DefaultNaNExtF80UI0;
            goto uiZ;

        infinity:
            uiZ64 = Internals.PackToExtF80UI64(signZ, 0x7FFF);
            uiZ0 = 0x8000000000000000;
            goto uiZ;

        zero:
            uiZ64 = Internals.PackToExtF80UI64(signZ, 0);
            uiZ0 = 0;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }

        /// <summary>
        /// The square root (extF80_sqrt). The square root of negative zero is negative zero; of any
        /// other negative value, the default NaN with the invalid flag.
        /// </summary>
        /// <remarks>
        /// From the table-driven reciprocal square root
        /// (<see cref="Primitives.ApproxRecipSqrt32_1"/>) of the top 32 bits, sig32Z is a lower
        /// bound on the square root of the top of the operand, and so also on the square root of
        /// the whole significand. Two more steps add the next bits from the remainder; close to a
        /// rounding boundary the sign of the exact remainder decides.
        /// </remarks>
        /// <param name="a">
        /// The operand.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded square root.
        /// </returns>
        public static Float80 Sqrt(Float80 a, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool signA = Internals.SignExtF80UI64(uiA64);
            int expA = Internals.ExpExtF80UI64(uiA64);
            ulong sigA = uiA0;
            U128 uiZ;
            uint uiZ64;
            ulong uiZ0;
            Exp32Sig64 normExpSig;

            if (expA == 0x7FFF)
            {
                if ((sigA & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    uiZ = Specialize8086.PropagateNaNExtF80UI(uiA64, uiA0, 0, 0, ref state);
                    uiZ64 = (uint)uiZ.V64;
                    uiZ0 = uiZ.V0;
                    goto uiZ;
                }

                if (!signA)
                {
                    return a;
                }

                goto invalid;
            }

            if (signA)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                goto invalid;
            }

            if (expA == 0)
            {
                expA = 1;
            }

            if ((sigA & 0x8000000000000000) == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalExtF80Sig(sigA);
                expA += normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            // (sig32Z is guaranteed to be a lower bound on the square root of sig32A, which makes
            // sig32Z also a lower bound on the square root of sigA.)
            int expZ = ((expA - 0x3FFF) >> 1) + 0x3FFF;
            expA &= 1;
            uint sig32A = (uint)(sigA >> 32);
            uint recipSqrt32 = Primitives.ApproxRecipSqrt32_1((uint)expA, sig32A);
            uint sig32Z = (uint)(((ulong)sig32A * recipSqrt32) >> 32);
            U128 rem;
            if (expA != 0)
            {
                sig32Z >>= 1;
                rem = Primitives.ShortShiftLeft128(0, sigA, 61);
            }
            else
            {
                rem = Primitives.ShortShiftLeft128(0, sigA, 62);
            }

            rem.V64 -= (ulong)sig32Z * sig32Z;

            ulong q = ((ulong)(uint)(rem.V64 >> 2) * recipSqrt32) >> 32;
            ulong x64 = (ulong)sig32Z << 32;
            ulong sigZ = x64 + (q << 3);
            U128 y = Primitives.ShortShiftLeft128(rem.V64, rem.V0, 29);
            U128 term;

            // (Repeating this loop is a rare occurrence.)
            for (; ; )
            {
                term = Primitives.Mul64ByShifted32To128(x64 + sigZ, (uint)q);
                rem = Primitives.Sub128(y.V64, y.V0, term.V64, term.V0);
                if ((rem.V64 & 0x8000000000000000) == 0)
                {
                    break;
                }

                --q;
                sigZ -= 1 << 3;
            }

            q = (((rem.V64 >> 2) * recipSqrt32) >> 32) + 2;
            x64 = sigZ;
            sigZ = (sigZ << 1) + (q >> 25);
            ulong sigZExtra = q << 39;

            if ((q & 0xFFFFFF) <= 2)
            {
                q &= ~(ulong)0xFFFF;
                sigZExtra = q << 39;
                term = Primitives.Mul64ByShifted32To128(x64 + (q >> 27), (uint)q);
                x64 = (ulong)(uint)(q << 5) * (ulong)(uint)q;
                term = Primitives.Add128(term.V64, term.V0, 0, x64);
                rem = Primitives.ShortShiftLeft128(rem.V64, rem.V0, 28);
                rem = Primitives.Sub128(rem.V64, rem.V0, term.V64, term.V0);
                if ((rem.V64 & 0x8000000000000000) != 0)
                {
                    if (sigZExtra == 0)
                    {
                        --sigZ;
                    }

                    --sigZExtra;
                }
                else
                {
                    if ((rem.V64 | rem.V0) != 0)
                    {
                        sigZExtra |= 1;
                    }
                }
            }

            return Internals.RoundPackToExtF80(false, expZ, sigZ, sigZExtra, state.ExtF80RoundingPrecision, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            uiZ64 = Specialize8086.DefaultNaNExtF80UI64;
            uiZ0 = Specialize8086.DefaultNaNExtF80UI0;
            goto uiZ;

        zero:
            uiZ64 = Internals.PackToExtF80UI64(signA, 0);
            uiZ0 = 0;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }

        /// <summary>
        /// Rounds to an integer value in the 80-bit format (extF80_roundToInt), with the rounding
        /// mode given as an argument. Raises inexact, when <paramref name="exact"/> is set, if the
        /// value changed. The result is not affected by
        /// <see cref="SoftFloatState.ExtF80RoundingPrecision"/> and does not set
        /// <see cref="SoftFloatState.RoundedUp"/>.
        /// </summary>
        /// <param name="a">
        /// The operand.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag when the value changes.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The rounded value.
        /// </returns>
        public static Float80 RoundToInt(Float80 a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            uint signUI64 = uiA64 & Internals.PackToExtF80UI64(true, 0);
            int exp = Internals.ExpExtF80UI64(uiA64);
            ulong sigA = a.Significand;
            uint uiZ64;
            ulong sigZ;
            Exp32Sig64 normExpSig;
            U128 uiZ;

            if (((sigA & 0x8000000000000000) == 0) && (exp != 0x7FFF))
            {
                if (sigA == 0)
                {
                    uiZ64 = signUI64;
                    sigZ = 0;
                    goto uiZ;
                }

                normExpSig = Internals.NormSubnormalExtF80Sig(sigA);
                exp += normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (0x403E <= exp)
            {
                if (exp == 0x7FFF)
                {
                    if ((sigA & 0x7FFFFFFFFFFFFFFF) != 0)
                    {
                        uiZ = Specialize8086.PropagateNaNExtF80UI(uiA64, sigA, 0, 0, ref state);
                        uiZ64 = (uint)uiZ.V64;
                        sigZ = uiZ.V0;
                        goto uiZ;
                    }

                    sigZ = 0x8000000000000000;
                }
                else
                {
                    sigZ = sigA;
                }

                uiZ64 = signUI64 | (uint)exp;
                goto uiZ;
            }

            if (exp <= 0x3FFE)
            {
                if (exact)
                {
                    state.ExceptionFlags |= ExceptionFlags.Inexact;
                }

                // SoftFloat's switch falls through from round_near_even to round_near_maxMag;
                // C# needs that said with goto case. Round to odd is not offered.
                switch (roundingMode)
                {
                    case RoundingMode.NearEven:
                        if ((sigA & 0x7FFFFFFFFFFFFFFF) == 0)
                        {
                            break;
                        }

                        goto case RoundingMode.NearMaxMag;
                    case RoundingMode.NearMaxMag:
                        if (exp == 0x3FFE)
                        {
                            goto mag1;
                        }

                        break;
                    case RoundingMode.Min:
                        if (signUI64 != 0)
                        {
                            goto mag1;
                        }

                        break;
                    case RoundingMode.Max:
                        if (signUI64 == 0)
                        {
                            goto mag1;
                        }

                        break;
                }

                uiZ64 = signUI64;
                sigZ = 0;
                goto uiZ;

            mag1:
                uiZ64 = signUI64 | 0x3FFF;
                sigZ = 0x8000000000000000;
                goto uiZ;
            }

            uiZ64 = signUI64 | (uint)exp;
            ulong lastBitMask = 1UL << (0x403E - exp);
            ulong roundBitsMask = lastBitMask - 1;
            sigZ = sigA;
            if (roundingMode == RoundingMode.NearMaxMag)
            {
                sigZ += lastBitMask >> 1;
            }
            else if (roundingMode == RoundingMode.NearEven)
            {
                sigZ += lastBitMask >> 1;
                if ((sigZ & roundBitsMask) == 0)
                {
                    sigZ &= ~lastBitMask;
                }
            }
            else if (roundingMode == (signUI64 != 0 ? RoundingMode.Min : RoundingMode.Max))
            {
                sigZ += roundBitsMask;
            }

            sigZ &= ~roundBitsMask;
            if (sigZ == 0)
            {
                ++uiZ64;
                sigZ = 0x8000000000000000;
            }

            if (sigZ != sigA)
            {
                // SoftFloat sets the lowest kept bit here for round_odd; no x87 mode is odd.
                if (exact)
                {
                    state.ExceptionFlags |= ExceptionFlags.Inexact;
                }
            }

        uiZ:
            return new Float80((ushort)uiZ64, sigZ);
        }

        /// <summary>
        /// Quiet equality (extF80_eq): false if either operand is a NaN, raising invalid only for
        /// a signaling NaN. Positive and negative zero are equal.
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// True when the values are equal.
        /// </returns>
        public static bool Eq(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            if (Internals.IsNaNExtF80UI(uiA64, uiA0) || Internals.IsNaNExtF80UI(uiB64, uiB0))
            {
                if (Specialize8086.IsSigNaNExtF80UI(uiA64, uiA0) || Specialize8086.IsSigNaNExtF80UI(uiB64, uiB0))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            return
                (uiA0 == uiB0)
                    && ((uiA64 == uiB64) || ((uiA0 == 0) && (((uiA64 | uiB64) & 0x7FFF) == 0)));
        }

        /// <summary>
        /// Signaling less-than (extF80_lt): false, with the invalid flag, if either operand is any
        /// NaN.
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// True when <paramref name="a"/> is less than <paramref name="b"/>.
        /// </returns>
        public static bool Lt(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            if (Internals.IsNaNExtF80UI(uiA64, uiA0) || Internals.IsNaNExtF80UI(uiB64, uiB0))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignExtF80UI64(uiA64);
            bool signB = Internals.SignExtF80UI64(uiB64);
            return
                (signA != signB)
                    ? signA && ((((ulong)((uiA64 | uiB64) & 0x7FFF)) | uiA0 | uiB0) != 0)
                    : ((uiA64 != uiB64) || (uiA0 != uiB0))
                        && (signA ^ Primitives.Lt128(uiA64, uiA0, uiB64, uiB0));
        }

        /// <summary>
        /// Signaling less-than-or-equal (extF80_le): false, with the invalid flag, if either
        /// operand is any NaN.
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// True when <paramref name="a"/> is less than or equal to <paramref name="b"/>.
        /// </returns>
        public static bool Le(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            if (Internals.IsNaNExtF80UI(uiA64, uiA0) || Internals.IsNaNExtF80UI(uiB64, uiB0))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignExtF80UI64(uiA64);
            bool signB = Internals.SignExtF80UI64(uiB64);
            return
                (signA != signB)
                    ? signA || ((((ulong)((uiA64 | uiB64) & 0x7FFF)) | uiA0 | uiB0) == 0)
                    : ((uiA64 == uiB64) && (uiA0 == uiB0))
                        || (signA ^ Primitives.Lt128(uiA64, uiA0, uiB64, uiB0));
        }

        /// <summary>
        /// Signaling equality (extF80_eq_signaling): false, with the invalid flag, if either
        /// operand is any NaN.
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// True when the values are equal.
        /// </returns>
        public static bool EqSignaling(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            if (Internals.IsNaNExtF80UI(uiA64, uiA0) || Internals.IsNaNExtF80UI(uiB64, uiB0))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            return
                (uiA0 == uiB0)
                    && ((uiA64 == uiB64) || ((uiA0 == 0) && (((uiA64 | uiB64) & 0x7FFF) == 0)));
        }

        /// <summary>
        /// Quiet less-than (extF80_lt_quiet): false if either operand is a NaN, raising invalid
        /// only for a signaling NaN.
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// True when <paramref name="a"/> is less than <paramref name="b"/>.
        /// </returns>
        public static bool LtQuiet(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            if (Internals.IsNaNExtF80UI(uiA64, uiA0) || Internals.IsNaNExtF80UI(uiB64, uiB0))
            {
                if (Specialize8086.IsSigNaNExtF80UI(uiA64, uiA0) || Specialize8086.IsSigNaNExtF80UI(uiB64, uiB0))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignExtF80UI64(uiA64);
            bool signB = Internals.SignExtF80UI64(uiB64);
            return
                (signA != signB)
                    ? signA && ((((ulong)((uiA64 | uiB64) & 0x7FFF)) | uiA0 | uiB0) != 0)
                    : ((uiA64 != uiB64) || (uiA0 != uiB0))
                        && (signA ^ Primitives.Lt128(uiA64, uiA0, uiB64, uiB0));
        }

        /// <summary>
        /// Quiet less-than-or-equal (extF80_le_quiet): false if either operand is a NaN, raising
        /// invalid only for a signaling NaN.
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// True when <paramref name="a"/> is less than or equal to <paramref name="b"/>.
        /// </returns>
        public static bool LeQuiet(Float80 a, Float80 b, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            uint uiB64 = b.SignExp;
            ulong uiB0 = b.Significand;
            if (Internals.IsNaNExtF80UI(uiA64, uiA0) || Internals.IsNaNExtF80UI(uiB64, uiB0))
            {
                if (Specialize8086.IsSigNaNExtF80UI(uiA64, uiA0) || Specialize8086.IsSigNaNExtF80UI(uiB64, uiB0))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignExtF80UI64(uiA64);
            bool signB = Internals.SignExtF80UI64(uiB64);
            return
                (signA != signB)
                    ? signA || ((((ulong)((uiA64 | uiB64) & 0x7FFF)) | uiA0 | uiB0) == 0)
                    : ((uiA64 == uiB64) && (uiA0 == uiB0))
                        || (signA ^ Primitives.Lt128(uiA64, uiA0, uiB64, uiB0));
        }

        /// <summary>
        /// Returns true when <paramref name="a"/> is a signaling NaN (extF80_isSignalingNaN):
        /// exponent all ones, quiet bit (bit 62) clear, and some other fraction bit set.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        public static bool IsSignalingNaN(Float80 a)
        {
            return Specialize8086.IsSigNaNExtF80UI(a.SignExp, a.Significand);
        }

        /// <summary>
        /// Converts to binary32 (extF80_to_f32), rounding with the state's rounding mode. A NaN
        /// keeps its sign and the top of its payload and is made quiet.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary32 bit pattern.
        /// </returns>
        public static uint ToF32(Float80 a, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool sign = Internals.SignExtF80UI64(uiA64);
            int exp = Internals.ExpExtF80UI64(uiA64);
            ulong sig = uiA0;

            if (exp == 0x7FFF)
            {
                if ((sig & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    Specialize8086.ExtF80UIToCommonNaN(uiA64, uiA0, out CommonNaN8086 commonNaN, ref state);
                    return Specialize8086.CommonNaNToF32UI(commonNaN);
                }

                return Internals.PackToF32UI(sign, 0xFF, 0);
            }

            uint sig32 = (uint)Primitives.ShortShiftRightJam64(sig, 33);
            if (((uint)exp | sig32) == 0)
            {
                return Internals.PackToF32UI(sign, 0, 0);
            }

            exp -= 0x3F81;

            // SoftFloat clamps exp at -0x1000 only when int_fast16_t is narrower than
            // int_fast32_t, because softfloat_roundPackToF32 takes an int_fast16_t. In the x86-64
            // GCC build both are 64 bits, so the clamp is compiled out; the int here holds every
            // value exp can take, so it is left out as there.
            return Internals.RoundPackToF32(sign, exp, sig32, ref state);
        }

        /// <summary>
        /// Converts to binary64 (extF80_to_f64), rounding with the state's rounding mode. A NaN
        /// keeps its sign and the top of its payload and is made quiet.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary64 bit pattern.
        /// </returns>
        public static ulong ToF64(Float80 a, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            ulong uiA0 = a.Significand;
            bool sign = Internals.SignExtF80UI64(uiA64);
            int exp = Internals.ExpExtF80UI64(uiA64);
            ulong sig = uiA0;

            if (((ulong)(uint)exp | sig) == 0)
            {
                return Internals.PackToF64UI(sign, 0, 0);
            }

            if (exp == 0x7FFF)
            {
                if ((sig & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    Specialize8086.ExtF80UIToCommonNaN(uiA64, uiA0, out CommonNaN8086 commonNaN, ref state);
                    return Specialize8086.CommonNaNToF64UI(commonNaN);
                }

                return Internals.PackToF64UI(sign, 0x7FF, 0);
            }

            sig = Primitives.ShortShiftRightJam64(sig, 1);
            exp -= 0x3C01;

            // As in ToF32: the clamp at -0x1000 is compiled out of the x86-64 GCC build.
            return Internals.RoundPackToF64(sign, exp, sig, ref state);
        }

        /// <summary>
        /// Converts to a 32-bit signed integer (extF80_to_i32), with the rounding mode given as an
        /// argument. A NaN or a value out of range gives 0x80000000 (the x87 "integer indefinite")
        /// with the invalid flag; inexact is raised, when <paramref name="exact"/> is set, if the
        /// value was not an integer.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        public static int ToI32(Float80 a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            bool sign = Internals.SignExtF80UI64(uiA64);
            int exp = Internals.ExpExtF80UI64(uiA64);
            ulong sig = a.Significand;

            // SoftFloat tests for a NaN here only when i32_fromNaN differs from one of the
            // overflow results. In the 8086 specialization all three are 0x80000000, so the test
            // is compiled out and a NaN takes the overflow path below.
            int shiftDist = 0x4032 - exp;
            if (shiftDist <= 0)
            {
                shiftDist = 1;
            }

            sig = Primitives.ShiftRightJam64(sig, (uint)shiftDist);
            return Internals.RoundToI32(
                sign,
                sig,
                roundingMode,
                exact,
                Specialize8086.I32FromNegOverflow,
                Specialize8086.I32FromPosOverflow,
                ref state);
        }

        /// <summary>
        /// Converts to a 64-bit signed integer (extF80_to_i64), with the rounding mode given as an
        /// argument. A NaN or a value out of range gives 0x8000000000000000 (the x87 "integer
        /// indefinite") with the invalid flag; inexact is raised, when <paramref name="exact"/> is
        /// set, if the value was not an integer.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        public static long ToI64(Float80 a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA64 = a.SignExp;
            bool sign = Internals.SignExtF80UI64(uiA64);
            int exp = Internals.ExpExtF80UI64(uiA64);
            ulong sig = a.Significand;
            ulong sigExtra;

            int shiftDist = 0x403E - exp;
            if (shiftDist <= 0)
            {
                if (shiftDist != 0)
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                    return
                        (exp == 0x7FFF) && ((sig & 0x7FFFFFFFFFFFFFFF) != 0)
                            ? Specialize8086.I64FromNaN
                            : sign ? Specialize8086.I64FromNegOverflow : Specialize8086.I64FromPosOverflow;
                }

                sigExtra = 0;
            }
            else
            {
                U64Extra sig64Extra = Primitives.ShiftRightJam64Extra(sig, 0, (uint)shiftDist);
                sig = sig64Extra.V;
                sigExtra = sig64Extra.Extra;
            }

            return Internals.RoundToI64(
                sign,
                sig,
                sigExtra,
                roundingMode,
                exact,
                Specialize8086.I64FromNegOverflow,
                Specialize8086.I64FromPosOverflow,
                ref state);
        }

        /// <summary>
        /// Converts a 32-bit signed integer (i32_to_extF80). Always exact.
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <returns>
        /// The 80-bit value.
        /// </returns>
        public static Float80 FromI32(int a)
        {
            uint uiZ64 = 0;
            uint absA = 0;
            if (a != 0)
            {
                bool sign = a < 0;
                absA = sign ? 0u - (uint)a : (uint)a;
                int shiftDist = Primitives.CountLeadingZeros32(absA);
                uiZ64 = Internals.PackToExtF80UI64(sign, 0x401E - shiftDist);
                absA <<= shiftDist;
            }

            return new Float80((ushort)uiZ64, (ulong)absA << 32);
        }

        /// <summary>
        /// Converts a 64-bit signed integer (i64_to_extF80). Always exact.
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <returns>
        /// The 80-bit value.
        /// </returns>
        public static Float80 FromI64(long a)
        {
            uint uiZ64 = 0;
            ulong absA = 0;
            if (a != 0)
            {
                bool sign = a < 0;
                absA = sign ? 0UL - (ulong)a : (ulong)a;
                int shiftDist = Primitives.CountLeadingZeros64(absA);
                uiZ64 = Internals.PackToExtF80UI64(sign, 0x403E - shiftDist);
                absA <<= shiftDist;
            }

            return new Float80((ushort)uiZ64, absA);
        }

        /// <summary>
        /// Converts from binary32 (f32_to_extF80). Always exact; a signaling NaN raises invalid
        /// and is made quiet, keeping its sign and payload.
        /// </summary>
        /// <param name="a">
        /// The binary32 bit pattern.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The 80-bit value.
        /// </returns>
        public static Float80 FromF32(uint a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint frac = Internals.FracF32UI(uiA);
            uint uiZ64;
            ulong uiZ0;

            if (exp == 0xFF)
            {
                if (frac != 0)
                {
                    Specialize8086.F32UIToCommonNaN(uiA, out CommonNaN8086 commonNaN, ref state);
                    U128 uiZ = Specialize8086.CommonNaNToExtF80UI(commonNaN);
                    uiZ64 = (uint)uiZ.V64;
                    uiZ0 = uiZ.V0;
                }
                else
                {
                    uiZ64 = Internals.PackToExtF80UI64(sign, 0x7FFF);
                    uiZ0 = 0x8000000000000000;
                }

                goto uiZ;
            }

            if (exp == 0)
            {
                if (frac == 0)
                {
                    uiZ64 = Internals.PackToExtF80UI64(sign, 0);
                    uiZ0 = 0;
                    goto uiZ;
                }

                Exp16Sig32 normExpSig = Internals.NormSubnormalF32Sig(frac);
                exp = normExpSig.Exp;
                frac = normExpSig.Sig;
            }

            uiZ64 = Internals.PackToExtF80UI64(sign, exp + 0x3F80);
            uiZ0 = (ulong)(frac | 0x00800000) << 40;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }

        /// <summary>
        /// Converts from binary64 (f64_to_extF80). Always exact; a signaling NaN raises invalid
        /// and is made quiet, keeping its sign and payload.
        /// </summary>
        /// <param name="a">
        /// The binary64 bit pattern.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The 80-bit value.
        /// </returns>
        public static Float80 FromF64(ulong a, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong frac = Internals.FracF64UI(uiA);
            uint uiZ64;
            ulong uiZ0;

            if (exp == 0x7FF)
            {
                if (frac != 0)
                {
                    Specialize8086.F64UIToCommonNaN(uiA, out CommonNaN8086 commonNaN, ref state);
                    U128 uiZ = Specialize8086.CommonNaNToExtF80UI(commonNaN);
                    uiZ64 = (uint)uiZ.V64;
                    uiZ0 = uiZ.V0;
                }
                else
                {
                    uiZ64 = Internals.PackToExtF80UI64(sign, 0x7FFF);
                    uiZ0 = 0x8000000000000000;
                }

                goto uiZ;
            }

            if (exp == 0)
            {
                if (frac == 0)
                {
                    uiZ64 = Internals.PackToExtF80UI64(sign, 0);
                    uiZ0 = 0;
                    goto uiZ;
                }

                Exp16Sig64 normExpSig = Internals.NormSubnormalF64Sig(frac);
                exp = normExpSig.Exp;
                frac = normExpSig.Sig;
            }

            uiZ64 = Internals.PackToExtF80UI64(sign, exp + 0x3C00);
            uiZ0 = (frac | 0x0010000000000000) << 11;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }
    }
}

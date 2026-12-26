//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/include/internals.h (the extF80 macros and struct exp32_sig64),
//   source/s_normSubnormalExtF80Sig.c, source/s_roundPackToExtF80.c,
//   source/s_normRoundPackToExtF80.c, source/s_addMagsExtF80.c, source/s_subMagsExtF80.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//
// These follow the SOFTFLOAT_FAST_INT64 versions (the 80-bit value as a 16-bit and a 64-bit
// field), with the 8086 specialization (Specialize8086) for NaNs and tininess.
// SoftFloat's int_fast32_t exponents are int here: every exponent these functions see fits in
// 32 bits, and the one place SoftFloat cuts an exponent to 32 bits ((uint32_t) (exp - 1)) is
// kept as a cast to uint.
//

using System.Runtime.CompilerServices;

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The 80-bit building blocks: the field macros, normalizing a subnormal, rounding and
    /// packing a result to 32-, 64- or 80-bit precision, and the magnitude add and magnitude
    /// subtract the operations call.
    /// </summary>
    internal static partial class Internals
    {
        /// <summary>
        /// signExtF80UI64: the sign bit of an 80-bit value's sign and exponent field.
        /// </summary>
        /// <param name="a64">
        /// The sign and exponent field.
        /// </param>
        /// <returns>
        /// True when negative.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool SignExtF80UI64(uint a64) => ((ushort)a64 >> 15) != 0;

        /// <summary>
        /// expExtF80UI64: the biased exponent of an 80-bit value's sign and exponent field.
        /// </summary>
        /// <param name="a64">
        /// The sign and exponent field.
        /// </param>
        /// <returns>
        /// The exponent, 0 to 0x7FFF.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ExpExtF80UI64(uint a64) => (int)(a64 & 0x7FFF);

        /// <summary>
        /// packToExtF80UI64: puts the sign and the exponent together into the sign and exponent
        /// field. Unlike the other pack macros it ORs the parts; the significand is a separate
        /// field.
        /// </summary>
        /// <param name="sign">
        /// The sign.
        /// </param>
        /// <param name="exp">
        /// The biased exponent, 0 to 0x7FFF.
        /// </param>
        /// <returns>
        /// The sign and exponent field.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PackToExtF80UI64(bool sign, int exp) => ((sign ? 1u : 0u) << 15) | (uint)exp;

        /// <summary>
        /// isNaNExtF80UI: true when an 80-bit value is a NaN: exponent all ones and any
        /// significand bit below the integer bit set.
        /// </summary>
        /// <param name="a64">
        /// The sign and exponent field.
        /// </param>
        /// <param name="a0">
        /// The significand.
        /// </param>
        /// <returns>
        /// True for a NaN of either kind.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaNExtF80UI(uint a64, ulong a0) => ((a64 & 0x7FFF) == 0x7FFF) && ((a0 & 0x7FFFFFFFFFFFFFFF) != 0);

        /// <summary>
        /// Normalizes the significand of a subnormal 80-bit value
        /// (softfloat_normSubnormalExtF80Sig): shifts it left until bit 63 is set.
        /// </summary>
        /// <param name="sig">
        /// The significand.
        /// </param>
        /// <returns>
        /// The shifted significand, and the exponent change: minus the shift distance.
        /// </returns>
        internal static Exp32Sig64 NormSubnormalExtF80Sig(ulong sig)
        {
            int shiftDist = Primitives.CountLeadingZeros64(sig);
            Exp32Sig64 z;
            z.Exp = -shiftDist;
            z.Sig = sig << shiftDist;
            return z;
        }

        /// <summary>
        /// Rounds and packs an 80-bit result (softfloat_roundPackToExtF80).
        /// </summary>
        /// <remarks>
        /// <para>
        /// <paramref name="sig"/> is the 64-bit significand with its integer bit in bit 63 and
        /// <paramref name="sigExtra"/> the 64 bits below it; <paramref name="exp"/> is the biased
        /// exponent. With <paramref name="roundingPrecision"/> 64 or 32 the significand is rounded
        /// to 53 or 24 bits and the bits below are cleared, the exponent range staying the 80-bit
        /// one; any other value rounds to the full 64 bits. Handles overflow to infinity or the
        /// largest finite value, and underflow to a subnormal, raising inexact, overflow and
        /// underflow as needed, with tininess detected after rounding (8086 specialization).
        /// </para>
        /// <para>
        /// Our addition, not SoftFloat: it also sets <see cref="SoftFloatState.RoundedUp"/> when
        /// the rounding increased the magnitude of the result (the kept significand bits went up
        /// by one unit, or the result overflowed to infinity). That changes no result and no flag.
        /// </para>
        /// </remarks>
        /// <param name="sign">
        /// The sign of the result.
        /// </param>
        /// <param name="exp">
        /// The biased exponent.
        /// </param>
        /// <param name="sig">
        /// The significand, integer bit in bit 63.
        /// </param>
        /// <param name="sigExtra">
        /// The 64 bits below the significand.
        /// </param>
        /// <param name="roundingPrecision">
        /// 32, 64, or anything else for 80 (extF80_roundingPrecision).
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded result.
        /// </returns>
        internal static Float80 RoundPackToExtF80(bool sign, int exp, ulong sig, ulong sigExtra, byte roundingPrecision, ref SoftFloatState state)
        {
            RoundingMode roundingMode = state.RoundingMode;
            bool roundNearEven = roundingMode == RoundingMode.NearEven;
            ulong roundIncrement;
            ulong roundMask;
            ulong roundBits;
            bool isTiny;
            bool doIncrement;
            U64Extra sig64Extra;

            // Our addition (not SoftFloat): the significand cut to the kept bits before rounding,
            // to tell whether the rounding went up. Only RoundedUp reads it.
            ulong truncatedSig;

            if (roundingPrecision == 80)
            {
                goto precision80;
            }

            if (roundingPrecision == 64)
            {
                roundIncrement = 0x0000000000000400;
                roundMask = 0x00000000000007FF;
            }
            else if (roundingPrecision == 32)
            {
                roundIncrement = 0x0000008000000000;
                roundMask = 0x000000FFFFFFFFFF;
            }
            else
            {
                goto precision80;
            }

            sig |= sigExtra != 0 ? 1UL : 0UL;
            if (!roundNearEven && (roundingMode != RoundingMode.NearMaxMag))
            {
                roundIncrement =
                    (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max))
                        ? roundMask
                        : 0;
            }

            roundBits = sig & roundMask;

            if (0x7FFD <= (uint)(exp - 1))
            {
                if (exp <= 0)
                {
                    isTiny =
                        (Specialize8086.DetectTininess == Specialize.TininessBeforeRounding)
                            || (exp < 0)
                            || (sig <= sig + roundIncrement);
                    if (isTiny && sig != 0 && (state.ExtF80UnmaskedRangeExceptions & ExceptionFlags.Underflow) != 0)
                    {
                        // Our addition (x87 unmasked underflow, see
                        // SoftFloatState.ExtF80UnmaskedRangeExceptions): signalled on tininess
                        // alone, then the true result times 2^24576 is rounded as a normal value.
                        state.ExceptionFlags |= ExceptionFlags.Underflow;
                        exp += 0x6000;
                        if (exp <= 0)
                        {
                            goto wrappedUnderflowToZero;
                        }

                        goto roundReducedPrecision;
                    }

                    sig = Primitives.ShiftRightJam64(sig, (uint)(1 - exp));
                    roundBits = sig & roundMask;
                    if (roundBits != 0)
                    {
                        if (isTiny)
                        {
                            state.ExceptionFlags |= ExceptionFlags.Underflow;
                        }

                        state.ExceptionFlags |= ExceptionFlags.Inexact;
                        // SoftFloat sets the lowest kept bit here for round_odd; no x87 mode is odd.
                    }

                    truncatedSig = sig & ~roundMask;
                    sig += roundIncrement;
                    exp = (sig & 0x8000000000000000) != 0 ? 1 : 0;
                    roundIncrement = roundMask + 1;
                    if (roundNearEven && (roundBits << 1 == roundIncrement))
                    {
                        roundMask |= roundIncrement;
                    }

                    sig &= ~roundMask;
                    if (sig != truncatedSig)
                    {
                        state.RoundedUp = true;
                    }

                    goto packReturn;
                }

                if ((0x7FFE < exp) || ((exp == 0x7FFE) && (sig + roundIncrement < sig)))
                {
                    if ((state.ExtF80UnmaskedRangeExceptions & ExceptionFlags.Overflow) != 0)
                    {
                        // Our addition (x87 unmasked overflow): the true result divided by
                        // 2^24576, rounded as a normal value.
                        state.ExceptionFlags |= ExceptionFlags.Overflow;
                        exp -= 0x6000;
                        if ((0x7FFE < exp) || ((exp == 0x7FFE) && (sig + roundIncrement < sig)))
                        {
                            goto wrappedOverflowToInfinity;
                        }

                        goto roundReducedPrecision;
                    }

                    goto overflow;
                }
            }

        roundReducedPrecision:
            if (roundBits != 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Inexact;
                // SoftFloat packs the cut significand with its lowest kept bit set here for
                // round_odd; no x87 mode is odd.
            }

            truncatedSig = sig & ~roundMask;
            sig = sig + roundIncrement;
            if (sig < roundIncrement)
            {
                ++exp;
                sig = 0x8000000000000000;
            }

            roundIncrement = roundMask + 1;
            if (roundNearEven && (roundBits << 1 == roundIncrement))
            {
                roundMask |= roundIncrement;
            }

            sig &= ~roundMask;

            // A carry out of bit 63 leaves 0x8000000000000000, which can never equal a cut
            // significand that had bit 63 set, so it counts as rounded up here too.
            if (sig != truncatedSig)
            {
                state.RoundedUp = true;
            }

            goto packReturn;

        precision80:
            doIncrement = 0x8000000000000000 <= sigExtra;
            if (!roundNearEven && (roundingMode != RoundingMode.NearMaxMag))
            {
                doIncrement =
                    (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max))
                        && (sigExtra != 0);
            }

            if (0x7FFD <= (uint)(exp - 1))
            {
                if (exp <= 0)
                {
                    isTiny =
                        (Specialize8086.DetectTininess == Specialize.TininessBeforeRounding)
                            || (exp < 0)
                            || !doIncrement
                            || (sig < 0xFFFFFFFFFFFFFFFF);
                    if (isTiny && sig != 0 && (state.ExtF80UnmaskedRangeExceptions & ExceptionFlags.Underflow) != 0)
                    {
                        // Our addition (x87 unmasked underflow), as in the 24- and 53-bit path.
                        state.ExceptionFlags |= ExceptionFlags.Underflow;
                        exp += 0x6000;
                        if (exp <= 0)
                        {
                            goto wrappedUnderflowToZero;
                        }

                        goto roundFullPrecision;
                    }

                    sig64Extra = Primitives.ShiftRightJam64Extra(sig, sigExtra, (uint)(1 - exp));
                    exp = 0;
                    sig = sig64Extra.V;
                    sigExtra = sig64Extra.Extra;
                    if (sigExtra != 0)
                    {
                        if (isTiny)
                        {
                            state.ExceptionFlags |= ExceptionFlags.Underflow;
                        }

                        state.ExceptionFlags |= ExceptionFlags.Inexact;
                        // SoftFloat sets the lowest bit and packs here for round_odd; no x87 mode
                        // is odd.
                    }

                    doIncrement = 0x8000000000000000 <= sigExtra;
                    if (!roundNearEven && (roundingMode != RoundingMode.NearMaxMag))
                    {
                        doIncrement =
                            (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max))
                                && (sigExtra != 0);
                    }

                    if (doIncrement)
                    {
                        truncatedSig = sig;
                        ++sig;
                        sig &=
                            ~(ulong)(((sigExtra & 0x7FFFFFFFFFFFFFFF) == 0 ? 1u : 0u)
                                & (roundNearEven ? 1u : 0u));
                        exp = (sig & 0x8000000000000000) != 0 ? 1 : 0;

                        // A tie to even that clears the bit just added gives the cut value back:
                        // not rounded up.
                        if (sig != truncatedSig)
                        {
                            state.RoundedUp = true;
                        }
                    }

                    goto packReturn;
                }

                if ((0x7FFE < exp)
                    || ((exp == 0x7FFE) && (sig == 0xFFFFFFFFFFFFFFFF) && doIncrement))
                {
                    // SoftFloat puts the overflow label inside this if and jumps into it from the
                    // 32- and 64-bit precision code; C# cannot jump into a block, so the label
                    // sits after it with the same body.
                    if ((state.ExtF80UnmaskedRangeExceptions & ExceptionFlags.Overflow) != 0)
                    {
                        // Our addition (x87 unmasked overflow), as in the 24- and 53-bit path.
                        state.ExceptionFlags |= ExceptionFlags.Overflow;
                        exp -= 0x6000;
                        if ((0x7FFE < exp) || ((exp == 0x7FFE) && (sig == 0xFFFFFFFFFFFFFFFF) && doIncrement))
                        {
                            goto wrappedOverflowToInfinity;
                        }

                        goto roundFullPrecision;
                    }

                    roundMask = 0;
                    goto overflow;
                }
            }

        roundFullPrecision:
            if (sigExtra != 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Inexact;
                // SoftFloat sets the lowest bit and packs here for round_odd; no x87 mode is odd.
            }

            if (doIncrement)
            {
                ++sig;
                if (sig == 0)
                {
                    ++exp;
                    sig = 0x8000000000000000;
                    state.RoundedUp = true;
                }
                else
                {
                    truncatedSig = sig - 1;
                    sig &=
                        ~(ulong)(((sigExtra & 0x7FFFFFFFFFFFFFFF) == 0 ? 1u : 0u)
                            & (roundNearEven ? 1u : 0u));

                    // A tie to even that clears the bit just added gives the cut value back:
                    // not rounded up.
                    if (sig != truncatedSig)
                    {
                        state.RoundedUp = true;
                    }
                }
            }

            goto packReturn;

        // Our addition: still out of range after the 2^24576 bias (only FSCALE gets this far);
        // the x87 gives the masked round-to-nearest response, whatever the rounding mode.
        wrappedOverflowToInfinity:
            state.ExceptionFlags |= ExceptionFlags.Overflow | ExceptionFlags.Inexact;
            exp = 0x7FFF;
            sig = 0x8000000000000000;
            state.RoundedUp = true;
            goto packReturn;

        wrappedUnderflowToZero:
            state.ExceptionFlags |= ExceptionFlags.Inexact;
            exp = 0;
            sig = 0;
            goto packReturn;

        overflow:
            state.ExceptionFlags |= ExceptionFlags.Overflow | ExceptionFlags.Inexact;
            if (roundNearEven
                || (roundingMode == RoundingMode.NearMaxMag)
                || (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max)))
            {
                exp = 0x7FFF;
                sig = 0x8000000000000000;

                // Our addition: overflow to infinity rounded the magnitude up.
                state.RoundedUp = true;
            }
            else
            {
                exp = 0x7FFE;
                sig = ~roundMask;
            }

        packReturn:
            return new Float80((ushort)PackToExtF80UI64(sign, exp), sig);
        }

        /// <summary>
        /// Like <see cref="RoundPackToExtF80"/>, but the 128 bits formed by
        /// <paramref name="sig"/> and <paramref name="sigExtra"/> need not be normalized: they are
        /// shifted left until bit 63 of <paramref name="sig"/> is set, and
        /// <paramref name="exp"/> adjusted (softfloat_normRoundPackToExtF80).
        /// </summary>
        /// <param name="sign">
        /// The sign of the result.
        /// </param>
        /// <param name="exp">
        /// The exponent for a significand normalized to bit 63.
        /// </param>
        /// <param name="sig">
        /// The upper 64 bits of the significand.
        /// </param>
        /// <param name="sigExtra">
        /// The lower 64 bits of the significand.
        /// </param>
        /// <param name="roundingPrecision">
        /// 32, 64, or anything else for 80.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded result.
        /// </returns>
        internal static Float80 NormRoundPackToExtF80(bool sign, int exp, ulong sig, ulong sigExtra, byte roundingPrecision, ref SoftFloatState state)
        {
            if (sig == 0)
            {
                exp -= 64;
                sig = sigExtra;
                sigExtra = 0;
            }

            int shiftDist = Primitives.CountLeadingZeros64(sig);
            exp -= shiftDist;
            if (shiftDist != 0)
            {
                U128 sig128 = Primitives.ShortShiftLeft128(sig, sigExtra, shiftDist);
                sig = sig128.V64;
                sigExtra = sig128.V0;
            }

            return RoundPackToExtF80(sign, exp, sig, sigExtra, roundingPrecision, ref state);
        }

        /// <summary>
        /// Adds the magnitudes of two 80-bit values (softfloat_addMagsExtF80), rounding to the
        /// precision in <see cref="SoftFloatState.ExtF80RoundingPrecision"/>.
        /// </summary>
        /// <param name="uiA64">
        /// The first operand's sign and exponent field.
        /// </param>
        /// <param name="uiA0">
        /// The first operand's significand.
        /// </param>
        /// <param name="uiB64">
        /// The second operand's sign and exponent field.
        /// </param>
        /// <param name="uiB0">
        /// The second operand's significand.
        /// </param>
        /// <param name="signZ">
        /// The sign of the result.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The sum.
        /// </returns>
        internal static Float80 AddMagsExtF80(uint uiA64, ulong uiA0, uint uiB64, ulong uiB0, bool signZ, ref SoftFloatState state)
        {
            int expA = ExpExtF80UI64(uiA64);
            ulong sigA = uiA0;
            int expB = ExpExtF80UI64(uiB64);
            ulong sigB = uiB0;
            uint uiZ64;
            ulong uiZ0;
            ulong sigZ;
            ulong sigZExtra;
            Exp32Sig64 normExpSig;
            int expZ;
            U64Extra sig64Extra;
            U128 uiZ;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0x7FFF)
                {
                    if (((sigA | sigB) & 0x7FFFFFFFFFFFFFFF) != 0)
                    {
                        goto propagateNaN;
                    }

                    uiZ64 = uiA64;
                    uiZ0 = uiA0;
                    goto uiZ;
                }

                sigZ = sigA + sigB;
                sigZExtra = 0;
                if (expA == 0)
                {
                    normExpSig = NormSubnormalExtF80Sig(sigZ);
                    expZ = normExpSig.Exp + 1;
                    sigZ = normExpSig.Sig;
                    goto roundAndPack;
                }

                expZ = expA;
                goto shiftRight1;
            }

            if (expDiff < 0)
            {
                if (expB == 0x7FFF)
                {
                    if ((sigB & 0x7FFFFFFFFFFFFFFF) != 0)
                    {
                        goto propagateNaN;
                    }

                    uiZ64 = PackToExtF80UI64(signZ, 0x7FFF);
                    uiZ0 = uiB0;
                    goto uiZ;
                }

                expZ = expB;
                if (expA == 0)
                {
                    ++expDiff;
                    sigZExtra = 0;
                    if (expDiff == 0)
                    {
                        goto newlyAligned;
                    }
                }

                sig64Extra = Primitives.ShiftRightJam64Extra(sigA, 0, (uint)-expDiff);
                sigA = sig64Extra.V;
                sigZExtra = sig64Extra.Extra;
            }
            else
            {
                if (expA == 0x7FFF)
                {
                    if ((sigA & 0x7FFFFFFFFFFFFFFF) != 0)
                    {
                        goto propagateNaN;
                    }

                    uiZ64 = uiA64;
                    uiZ0 = uiA0;
                    goto uiZ;
                }

                expZ = expA;
                if (expB == 0)
                {
                    --expDiff;
                    sigZExtra = 0;
                    if (expDiff == 0)
                    {
                        goto newlyAligned;
                    }
                }

                sig64Extra = Primitives.ShiftRightJam64Extra(sigB, 0, (uint)expDiff);
                sigB = sig64Extra.V;
                sigZExtra = sig64Extra.Extra;
            }

        newlyAligned:
            sigZ = sigA + sigB;
            if ((sigZ & 0x8000000000000000) != 0)
            {
                goto roundAndPack;
            }

        shiftRight1:
            // A carry out of bit 63 was lost in the 64-bit sum; shifting right by one and setting
            // bit 63 puts it back.
            sig64Extra = Primitives.ShortShiftRightJam64Extra(sigZ, sigZExtra, 1);
            sigZ = sig64Extra.V | 0x8000000000000000;
            sigZExtra = sig64Extra.Extra;
            ++expZ;

        roundAndPack:
            return RoundPackToExtF80(signZ, expZ, sigZ, sigZExtra, state.ExtF80RoundingPrecision, ref state);

        propagateNaN:
            uiZ = Specialize8086.PropagateNaNExtF80UI(uiA64, uiA0, uiB64, uiB0, ref state);
            uiZ64 = (uint)uiZ.V64;
            uiZ0 = uiZ.V0;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }

        /// <summary>
        /// Subtracts the magnitude of B from that of A (softfloat_subMagsExtF80), rounding to the
        /// precision in <see cref="SoftFloatState.ExtF80RoundingPrecision"/>. Infinity minus
        /// infinity gives the default NaN with the invalid flag.
        /// </summary>
        /// <param name="uiA64">
        /// The first operand's sign and exponent field.
        /// </param>
        /// <param name="uiA0">
        /// The first operand's significand.
        /// </param>
        /// <param name="uiB64">
        /// The second operand's sign and exponent field.
        /// </param>
        /// <param name="uiB0">
        /// The second operand's significand.
        /// </param>
        /// <param name="signZ">
        /// The sign of the result if the magnitude of A is the larger.
        /// </param>
        /// <param name="state">
        /// The rounding mode and precision, and the flags to raise.
        /// </param>
        /// <returns>
        /// The difference.
        /// </returns>
        internal static Float80 SubMagsExtF80(uint uiA64, ulong uiA0, uint uiB64, ulong uiB0, bool signZ, ref SoftFloatState state)
        {
            int expA = ExpExtF80UI64(uiA64);
            ulong sigA = uiA0;
            int expB = ExpExtF80UI64(uiB64);
            ulong sigB = uiB0;
            uint uiZ64;
            ulong uiZ0;
            int expZ;
            ulong sigExtra;
            U128 sig128;
            U128 uiZ;

            int expDiff = expA - expB;
            if (0 < expDiff)
            {
                goto expABigger;
            }

            if (expDiff < 0)
            {
                goto expBBigger;
            }

            if (expA == 0x7FFF)
            {
                if (((sigA | sigB) & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    goto propagateNaN;
                }

                state.ExceptionFlags |= ExceptionFlags.Invalid;
                uiZ64 = Specialize8086.DefaultNaNExtF80UI64;
                uiZ0 = Specialize8086.DefaultNaNExtF80UI0;
                goto uiZ;
            }

            expZ = expA;
            if (expZ == 0)
            {
                expZ = 1;
            }

            sigExtra = 0;
            if (sigB < sigA)
            {
                goto aBigger;
            }

            if (sigA < sigB)
            {
                goto bBigger;
            }

            uiZ64 = PackToExtF80UI64(state.RoundingMode == RoundingMode.Min, 0);
            uiZ0 = 0;
            goto uiZ;

        expBBigger:
            if (expB == 0x7FFF)
            {
                if ((sigB & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    goto propagateNaN;
                }

                uiZ64 = PackToExtF80UI64(!signZ, 0x7FFF);
                uiZ0 = 0x8000000000000000;
                goto uiZ;
            }

            if (expA == 0)
            {
                ++expDiff;
                sigExtra = 0;
                if (expDiff == 0)
                {
                    goto newlyAlignedBBigger;
                }
            }

            sig128 = Primitives.ShiftRightJam128(sigA, 0, (uint)-expDiff);
            sigA = sig128.V64;
            sigExtra = sig128.V0;

        newlyAlignedBBigger:
            expZ = expB;

        bBigger:
            signZ = !signZ;
            sig128 = Primitives.Sub128(sigB, 0, sigA, sigExtra);
            goto normRoundPack;

        expABigger:
            if (expA == 0x7FFF)
            {
                if ((sigA & 0x7FFFFFFFFFFFFFFF) != 0)
                {
                    goto propagateNaN;
                }

                uiZ64 = uiA64;
                uiZ0 = uiA0;
                goto uiZ;
            }

            if (expB == 0)
            {
                --expDiff;
                sigExtra = 0;
                if (expDiff == 0)
                {
                    goto newlyAlignedABigger;
                }
            }

            sig128 = Primitives.ShiftRightJam128(sigB, 0, (uint)expDiff);
            sigB = sig128.V64;
            sigExtra = sig128.V0;

        newlyAlignedABigger:
            expZ = expA;

        aBigger:
            sig128 = Primitives.Sub128(sigA, 0, sigB, sigExtra);

        normRoundPack:
            return NormRoundPackToExtF80(signZ, expZ, sig128.V64, sig128.V0, state.ExtF80RoundingPrecision, ref state);

        propagateNaN:
            uiZ = Specialize8086.PropagateNaNExtF80UI(uiA64, uiA0, uiB64, uiB0, ref state);
            uiZ64 = (uint)uiZ.V64;
            uiZ0 = uiZ.V0;

        uiZ:
            return new Float80((ushort)uiZ64, uiZ0);
        }
    }

    /// <summary>
    /// An exponent and a 64-bit significand (SoftFloat's struct exp32_sig64).
    /// </summary>
    internal struct Exp32Sig64
    {
        /// <summary>
        /// The exponent.
        /// </summary>
        public int Exp;

        /// <summary>
        /// The significand.
        /// </summary>
        public ulong Sig;
    }
}

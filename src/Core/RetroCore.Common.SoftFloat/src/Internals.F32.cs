//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/s_normSubnormalF32Sig.c, source/s_roundPackToF32.c,
//   source/s_normRoundPackToF32.c, source/s_addMagsF32.c, source/s_subMagsF32.c,
//   source/s_mulAddF32.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The 32-bit building blocks: normalizing a subnormal, rounding and packing a result, and
    /// the magnitude add, magnitude subtract and fused multiply-add the operations call.
    /// </summary>
    internal static partial class Internals
    {
        /// <summary>
        /// Normalizes the significand of a subnormal 32-bit value (softfloat_normSubnormalF32Sig).
        /// </summary>
        /// <param name="sig">
        /// The fraction field, not zero.
        /// </param>
        /// <returns>
        /// The exponent and significand of the same value with bit 23 set.
        /// </returns>
        internal static Exp16Sig32 NormSubnormalF32Sig(uint sig)
        {
            int shiftDist = Primitives.CountLeadingZeros32(sig) - 8;
            Exp16Sig32 z;
            z.Exp = 1 - shiftDist;
            z.Sig = sig << shiftDist;
            return z;
        }

        /// <summary>
        /// Rounds and packs a 32-bit result (softfloat_roundPackToF32).
        /// </summary>
        /// <remarks>
        /// <paramref name="sig"/> has its binary point between bits 30 and 29, 7 bits to the left
        /// of where it is in the result; the exponent is one less than the true biased exponent,
        /// because the leading 1 of a normal significand adds into the exponent field on packing.
        /// Handles overflow to infinity or the largest finite value, and underflow to a subnormal,
        /// raising inexact, overflow and underflow as needed. Our addition, not SoftFloat: it also
        /// sets <see cref="SoftFloatState.RoundedUp"/> when the rounding increased the magnitude;
        /// that changes no result and no flag.
        /// </remarks>
        /// <param name="sign">
        /// The sign of the result.
        /// </param>
        /// <param name="exp">
        /// The exponent, one less than the biased exponent.
        /// </param>
        /// <param name="sig">
        /// The significand with 7 extra low bits.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static uint RoundPackToF32(bool sign, int exp, uint sig, ref SoftFloatState state)
        {
            RoundingMode roundingMode = state.RoundingMode;
            bool roundNearEven = roundingMode == RoundingMode.NearEven;
            uint roundIncrement = 0x40;
            if (!roundNearEven && (roundingMode != RoundingMode.NearMaxMag))
            {
                roundIncrement =
                    (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max))
                        ? 0x7Fu
                        : 0u;
            }

            uint roundBits = sig & 0x7F;
            if (0xFD <= (uint)exp)
            {
                if (exp < 0)
                {
                    bool isTiny =
                        (Specialize.DetectTininess == Specialize.TininessBeforeRounding)
                            || (exp < -1) || (sig + roundIncrement < 0x80000000);
                    sig = Primitives.ShiftRightJam32(sig, (uint)-exp);
                    exp = 0;
                    roundBits = sig & 0x7F;
                    if (isTiny && (roundBits != 0))
                    {
                        state.ExceptionFlags |= ExceptionFlags.Underflow;
                    }
                }
                else if ((0xFD < exp) || (0x80000000 <= sig + roundIncrement))
                {
                    state.ExceptionFlags |= ExceptionFlags.Overflow | ExceptionFlags.Inexact;
                    // Our addition (not SoftFloat): an overflow that gives infinity rounded the
                    // magnitude up; one that gives the largest finite value did not.
                    if (roundIncrement != 0)
                    {
                        state.RoundedUp = true;
                    }

                    return PackToF32UI(sign, 0xFF, 0) - (roundIncrement == 0 ? 1u : 0u);
                }
            }

            // Our addition (not SoftFloat): the significand before rounding, cut to the result's
            // width, to tell whether the rounding below went up. Only RoundedUp reads it.
            uint truncatedSig = sig >> 7;
            sig = (sig + roundIncrement) >> 7;
            if (roundBits != 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Inexact;
                // SoftFloat sets the lowest bit here for round_odd; no RISC-V mode is odd.
            }

            sig &= ~(((roundBits ^ 0x40) == 0 ? 1u : 0u) & (roundNearEven ? 1u : 0u));
            if (sig != truncatedSig)
            {
                state.RoundedUp = true;
            }
            if (sig == 0)
            {
                exp = 0;
            }

            return PackToF32UI(sign, exp, sig);
        }

        /// <summary>
        /// Like <see cref="RoundPackToF32"/>, but <paramref name="sig"/> need not be normalized: it
        /// is shifted left until its top set bit is bit 30, and <paramref name="exp"/> adjusted
        /// (softfloat_normRoundPackToF32).
        /// </summary>
        /// <param name="sign">
        /// The sign of the result.
        /// </param>
        /// <param name="exp">
        /// The exponent for a significand normalized to bit 30.
        /// </param>
        /// <param name="sig">
        /// The significand.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static uint NormRoundPackToF32(bool sign, int exp, uint sig, ref SoftFloatState state)
        {
            int shiftDist = Primitives.CountLeadingZeros32(sig) - 1;
            exp -= shiftDist;
            if ((7 <= shiftDist) && ((uint)exp < 0xFD))
            {
                return PackToF32UI(sign, sig != 0 ? exp : 0, sig << (shiftDist - 7));
            }
            else
            {
                return RoundPackToF32(sign, exp, sig << shiftDist, ref state);
            }
        }

        /// <summary>
        /// Adds the magnitudes of two 32-bit values of the same sign (softfloat_addMagsF32).
        /// </summary>
        /// <param name="uiA">
        /// The first operand.
        /// </param>
        /// <param name="uiB">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the sum, with the sign of <paramref name="uiA"/>.
        /// </returns>
        internal static uint AddMagsF32(uint uiA, uint uiB, ref SoftFloatState state)
        {
            int expA = ExpF32UI(uiA);
            uint sigA = FracF32UI(uiA);
            int expB = ExpF32UI(uiB);
            uint sigB = FracF32UI(uiB);
            bool signZ;
            int expZ;
            uint sigZ;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0)
                {
                    return uiA + sigB;
                }

                if (expA == 0xFF)
                {
                    if ((sigA | sigB) != 0)
                    {
                        goto propagateNaN;
                    }

                    return uiA;
                }

                signZ = SignF32UI(uiA);
                expZ = expA;
                sigZ = 0x01000000 + sigA + sigB;
                if (((sigZ & 1) == 0) && (expZ < 0xFE))
                {
                    return PackToF32UI(signZ, expZ, sigZ >> 1);
                }

                sigZ <<= 6;
            }
            else
            {
                signZ = SignF32UI(uiA);
                sigA <<= 6;
                sigB <<= 6;
                if (expDiff < 0)
                {
                    if (expB == 0xFF)
                    {
                        if (sigB != 0)
                        {
                            goto propagateNaN;
                        }

                        return PackToF32UI(signZ, 0xFF, 0);
                    }

                    expZ = expB;
                    sigA += expA != 0 ? 0x20000000 : sigA;
                    sigA = Primitives.ShiftRightJam32(sigA, (uint)-expDiff);
                }
                else
                {
                    if (expA == 0xFF)
                    {
                        if (sigA != 0)
                        {
                            goto propagateNaN;
                        }

                        return uiA;
                    }

                    expZ = expA;
                    sigB += expB != 0 ? 0x20000000 : sigB;
                    sigB = Primitives.ShiftRightJam32(sigB, (uint)expDiff);
                }

                sigZ = 0x20000000 + sigA + sigB;
                if (sigZ < 0x40000000)
                {
                    --expZ;
                    sigZ <<= 1;
                }
            }

            return RoundPackToF32(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return Specialize.PropagateNaNF32UI(uiA, uiB, ref state);
        }

        /// <summary>
        /// Subtracts the magnitude of <paramref name="uiB"/> from that of <paramref name="uiA"/>
        /// (softfloat_subMagsF32): the sum of two values of opposite sign, or the difference of
        /// two of the same sign.
        /// </summary>
        /// <param name="uiA">
        /// The first operand.
        /// </param>
        /// <param name="uiB">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static uint SubMagsF32(uint uiA, uint uiB, ref SoftFloatState state)
        {
            int expA = ExpF32UI(uiA);
            uint sigA = FracF32UI(uiA);
            int expB = ExpF32UI(uiB);
            uint sigB = FracF32UI(uiB);
            bool signZ;
            int shiftDist;
            int expZ;
            uint sigX;
            uint sigY;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0xFF)
                {
                    if ((sigA | sigB) != 0)
                    {
                        goto propagateNaN;
                    }

                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                    return Specialize.DefaultNaNF32UI;
                }

                int sigDiff = (int)(sigA - sigB);
                if (sigDiff == 0)
                {
                    return PackToF32UI(state.RoundingMode == RoundingMode.Min, 0, 0);
                }

                if (expA != 0)
                {
                    --expA;
                }

                signZ = SignF32UI(uiA);
                if (sigDiff < 0)
                {
                    signZ = !signZ;
                    sigDiff = -sigDiff;
                }

                shiftDist = Primitives.CountLeadingZeros32((uint)sigDiff) - 8;
                expZ = expA - shiftDist;
                if (expZ < 0)
                {
                    shiftDist = expA;
                    expZ = 0;
                }

                return PackToF32UI(signZ, expZ, (uint)sigDiff << shiftDist);
            }
            else
            {
                signZ = SignF32UI(uiA);
                sigA <<= 7;
                sigB <<= 7;
                if (expDiff < 0)
                {
                    signZ = !signZ;
                    if (expB == 0xFF)
                    {
                        if (sigB != 0)
                        {
                            goto propagateNaN;
                        }

                        return PackToF32UI(signZ, 0xFF, 0);
                    }

                    expZ = expB - 1;
                    sigX = sigB | 0x40000000;
                    sigY = sigA + (expA != 0 ? 0x40000000 : sigA);
                    expDiff = -expDiff;
                }
                else
                {
                    if (expA == 0xFF)
                    {
                        if (sigA != 0)
                        {
                            goto propagateNaN;
                        }

                        return uiA;
                    }

                    expZ = expA - 1;
                    sigX = sigA | 0x40000000;
                    sigY = sigB + (expB != 0 ? 0x40000000 : sigB);
                }

                return NormRoundPackToF32(signZ, expZ, sigX - Primitives.ShiftRightJam32(sigY, (uint)expDiff), ref state);
            }

        propagateNaN:
            return Specialize.PropagateNaNF32UI(uiA, uiB, ref state);
        }

        /// <summary>
        /// The fused multiply-add of three 32-bit values, A times B plus C with one rounding
        /// (softfloat_mulAddF32). <paramref name="op"/> can negate the addend
        /// (<see cref="MulAddSubC"/>) or the product (<see cref="MulAddSubProd"/>).
        /// </summary>
        /// <param name="uiA">
        /// The first factor.
        /// </param>
        /// <param name="uiB">
        /// The second factor.
        /// </param>
        /// <param name="uiC">
        /// The addend.
        /// </param>
        /// <param name="op">
        /// 0, <see cref="MulAddSubC"/> or <see cref="MulAddSubProd"/>.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static uint MulAddF32(uint uiA, uint uiB, uint uiC, byte op, ref SoftFloatState state)
        {
            bool signA = SignF32UI(uiA);
            int expA = ExpF32UI(uiA);
            uint sigA = FracF32UI(uiA);
            bool signB = SignF32UI(uiB);
            int expB = ExpF32UI(uiB);
            uint sigB = FracF32UI(uiB);
            bool signC = SignF32UI(uiC) ^ (op == MulAddSubC);
            int expC = ExpF32UI(uiC);
            uint sigC = FracF32UI(uiC);
            bool signProd = signA ^ signB ^ (op == MulAddSubProd);
            uint magBits;
            uint uiZ;
            Exp16Sig32 normExpSig;
            bool signZ;
            int expZ;
            uint sigZ;
            ulong sig64Z;
            int shiftDist;

            if (expA == 0xFF)
            {
                if ((sigA != 0) || ((expB == 0xFF) && (sigB != 0)))
                {
                    goto propagateNaN_ABC;
                }

                magBits = (uint)expB | sigB;
                goto infProdArg;
            }

            if (expB == 0xFF)
            {
                if (sigB != 0)
                {
                    goto propagateNaN_ABC;
                }

                magBits = (uint)expA | sigA;
                goto infProdArg;
            }

            if (expC == 0xFF)
            {
                if (sigC != 0)
                {
                    uiZ = 0;
                    goto propagateNaN_ZC;
                }

                return uiC;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zeroProd;
                }

                normExpSig = NormSubnormalF32Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    goto zeroProd;
                }

                normExpSig = NormSubnormalF32Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            int expProd = expA + expB - 0x7E;
            sigA = (sigA | 0x00800000) << 7;
            sigB = (sigB | 0x00800000) << 7;
            ulong sigProd = (ulong)sigA * sigB;
            if (sigProd < 0x2000000000000000)
            {
                --expProd;
                sigProd <<= 1;
            }

            signZ = signProd;
            if (expC == 0)
            {
                if (sigC == 0)
                {
                    expZ = expProd - 1;
                    sigZ = (uint)Primitives.ShortShiftRightJam64(sigProd, 31);
                    goto roundPack;
                }

                normExpSig = NormSubnormalF32Sig(sigC);
                expC = normExpSig.Exp;
                sigC = normExpSig.Sig;
            }

            sigC = (sigC | 0x00800000) << 6;

            int expDiff = expProd - expC;
            if (signProd == signC)
            {
                if (expDiff <= 0)
                {
                    expZ = expC;
                    sigZ = sigC + (uint)Primitives.ShiftRightJam64(sigProd, (uint)(32 - expDiff));
                }
                else
                {
                    expZ = expProd;
                    sig64Z = sigProd + Primitives.ShiftRightJam64((ulong)sigC << 32, (uint)expDiff);
                    sigZ = (uint)Primitives.ShortShiftRightJam64(sig64Z, 32);
                }

                if (sigZ < 0x40000000)
                {
                    --expZ;
                    sigZ <<= 1;
                }
            }
            else
            {
                ulong sig64C = (ulong)sigC << 32;
                if (expDiff < 0)
                {
                    signZ = signC;
                    expZ = expC;
                    sig64Z = sig64C - Primitives.ShiftRightJam64(sigProd, (uint)-expDiff);
                }
                else if (expDiff == 0)
                {
                    expZ = expProd;
                    sig64Z = sigProd - sig64C;
                    if (sig64Z == 0)
                    {
                        goto completeCancellation;
                    }

                    if ((sig64Z & 0x8000000000000000) != 0)
                    {
                        signZ = !signZ;
                        sig64Z = 0UL - sig64Z;
                    }
                }
                else
                {
                    expZ = expProd;
                    sig64Z = sigProd - Primitives.ShiftRightJam64(sig64C, (uint)expDiff);
                }

                shiftDist = Primitives.CountLeadingZeros64(sig64Z) - 1;
                expZ -= shiftDist;
                shiftDist -= 32;
                if (shiftDist < 0)
                {
                    sigZ = (uint)Primitives.ShortShiftRightJam64(sig64Z, -shiftDist);
                }
                else
                {
                    sigZ = (uint)sig64Z << shiftDist;
                }
            }

        roundPack:
            return RoundPackToF32(signZ, expZ, sigZ, ref state);

        propagateNaN_ABC:
            uiZ = Specialize.PropagateNaNF32UI(uiA, uiB, ref state);
            goto propagateNaN_ZC;

        infProdArg:
            if (magBits != 0)
            {
                uiZ = PackToF32UI(signProd, 0xFF, 0);
                if (expC != 0xFF)
                {
                    return uiZ;
                }

                if (sigC != 0)
                {
                    goto propagateNaN_ZC;
                }

                if (signProd == signC)
                {
                    return uiZ;
                }
            }

            state.ExceptionFlags |= ExceptionFlags.Invalid;
            uiZ = Specialize.DefaultNaNF32UI;

        propagateNaN_ZC:
            return Specialize.PropagateNaNF32UI(uiZ, uiC, ref state);

        zeroProd:
            // SoftFloat puts the completeCancellation label inside this if and jumps into it;
            // C# cannot jump into a block, so the label sits after it with the same body.
            uiZ = uiC;
            if ((((uint)expC | sigC) == 0) && (signProd != signC))
            {
                goto completeCancellation;
            }

            return uiZ;

        completeCancellation:
            return PackToF32UI(state.RoundingMode == RoundingMode.Min, 0, 0);
        }
    }
}

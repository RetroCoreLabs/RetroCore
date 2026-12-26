//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/s_normSubnormalF64Sig.c, source/s_roundPackToF64.c,
//   source/s_normRoundPackToF64.c, source/s_addMagsF64.c, source/s_subMagsF64.c,
//   source/s_mulAddF64.c (the SOFTFLOAT_FAST_INT64 version)
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The 64-bit building blocks: normalizing a subnormal, rounding and packing a result, and
    /// the magnitude add, magnitude subtract and fused multiply-add the operations call.
    /// </summary>
    internal static partial class Internals
    {
        /// <summary>
        /// Normalizes the significand of a subnormal 64-bit value (softfloat_normSubnormalF64Sig).
        /// </summary>
        /// <param name="sig">
        /// The fraction field, not zero.
        /// </param>
        /// <returns>
        /// The exponent and significand of the same value with bit 52 set.
        /// </returns>
        internal static Exp16Sig64 NormSubnormalF64Sig(ulong sig)
        {
            int shiftDist = Primitives.CountLeadingZeros64(sig) - 11;
            Exp16Sig64 z;
            z.Exp = 1 - shiftDist;
            z.Sig = sig << shiftDist;
            return z;
        }

        /// <summary>
        /// Rounds and packs a 64-bit result (softfloat_roundPackToF64).
        /// </summary>
        /// <remarks>
        /// <paramref name="sig"/> has its binary point between bits 62 and 61, 10 bits to the left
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
        /// The significand with 10 extra low bits.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static ulong RoundPackToF64(bool sign, int exp, ulong sig, ref SoftFloatState state)
        {
            RoundingMode roundingMode = state.RoundingMode;
            bool roundNearEven = roundingMode == RoundingMode.NearEven;
            uint roundIncrement = 0x200;
            if (!roundNearEven && (roundingMode != RoundingMode.NearMaxMag))
            {
                roundIncrement =
                    (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max))
                        ? 0x3FFu
                        : 0u;
            }

            uint roundBits = (uint)(sig & 0x3FF);
            if (0x7FD <= (ushort)exp)
            {
                if (exp < 0)
                {
                    bool isTiny =
                        (Specialize.DetectTininess == Specialize.TininessBeforeRounding)
                            || (exp < -1)
                            || (sig + roundIncrement < 0x8000000000000000);
                    sig = Primitives.ShiftRightJam64(sig, (uint)-exp);
                    exp = 0;
                    roundBits = (uint)(sig & 0x3FF);
                    if (isTiny && (roundBits != 0))
                    {
                        state.ExceptionFlags |= ExceptionFlags.Underflow;
                    }
                }
                else if ((0x7FD < exp) || (0x8000000000000000 <= sig + roundIncrement))
                {
                    state.ExceptionFlags |= ExceptionFlags.Overflow | ExceptionFlags.Inexact;
                    // Our addition (not SoftFloat): an overflow that gives infinity rounded the
                    // magnitude up; one that gives the largest finite value did not.
                    if (roundIncrement != 0)
                    {
                        state.RoundedUp = true;
                    }

                    return PackToF64UI(sign, 0x7FF, 0) - (roundIncrement == 0 ? 1UL : 0UL);
                }
            }

            // Our addition (not SoftFloat): the significand before rounding, cut to the result's
            // width, to tell whether the rounding below went up. Only RoundedUp reads it.
            ulong truncatedSig = sig >> 10;
            sig = (sig + roundIncrement) >> 10;
            if (roundBits != 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Inexact;
                // SoftFloat sets the lowest bit here for round_odd; no RISC-V mode is odd.
            }

            sig &= ~(ulong)(((roundBits ^ 0x200) == 0 ? 1u : 0u) & (roundNearEven ? 1u : 0u));
            if (sig != truncatedSig)
            {
                state.RoundedUp = true;
            }
            if (sig == 0)
            {
                exp = 0;
            }

            return PackToF64UI(sign, exp, sig);
        }

        /// <summary>
        /// Like <see cref="RoundPackToF64"/>, but <paramref name="sig"/> need not be normalized: it
        /// is shifted left until its top set bit is bit 62, and <paramref name="exp"/> adjusted
        /// (softfloat_normRoundPackToF64).
        /// </summary>
        /// <param name="sign">
        /// The sign of the result.
        /// </param>
        /// <param name="exp">
        /// The exponent for a significand normalized to bit 62.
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
        internal static ulong NormRoundPackToF64(bool sign, int exp, ulong sig, ref SoftFloatState state)
        {
            int shiftDist = Primitives.CountLeadingZeros64(sig) - 1;
            exp -= shiftDist;
            if ((10 <= shiftDist) && ((uint)exp < 0x7FD))
            {
                return PackToF64UI(sign, sig != 0 ? exp : 0, sig << (shiftDist - 10));
            }
            else
            {
                return RoundPackToF64(sign, exp, sig << shiftDist, ref state);
            }
        }

        /// <summary>
        /// Adds the magnitudes of two 64-bit values (softfloat_addMagsF64).
        /// </summary>
        /// <param name="uiA">
        /// The first operand.
        /// </param>
        /// <param name="uiB">
        /// The second operand.
        /// </param>
        /// <param name="signZ">
        /// The sign of the result.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the sum.
        /// </returns>
        internal static ulong AddMagsF64(ulong uiA, ulong uiB, bool signZ, ref SoftFloatState state)
        {
            int expA = ExpF64UI(uiA);
            ulong sigA = FracF64UI(uiA);
            int expB = ExpF64UI(uiB);
            ulong sigB = FracF64UI(uiB);
            int expZ;
            ulong sigZ;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0)
                {
                    return uiA + sigB;
                }

                if (expA == 0x7FF)
                {
                    if ((sigA | sigB) != 0)
                    {
                        goto propagateNaN;
                    }

                    return uiA;
                }

                expZ = expA;
                sigZ = 0x0020000000000000 + sigA + sigB;
                sigZ <<= 9;
            }
            else
            {
                sigA <<= 9;
                sigB <<= 9;
                if (expDiff < 0)
                {
                    if (expB == 0x7FF)
                    {
                        if (sigB != 0)
                        {
                            goto propagateNaN;
                        }

                        return PackToF64UI(signZ, 0x7FF, 0);
                    }

                    expZ = expB;
                    if (expA != 0)
                    {
                        sigA += 0x2000000000000000;
                    }
                    else
                    {
                        sigA <<= 1;
                    }

                    sigA = Primitives.ShiftRightJam64(sigA, (uint)-expDiff);
                }
                else
                {
                    if (expA == 0x7FF)
                    {
                        if (sigA != 0)
                        {
                            goto propagateNaN;
                        }

                        return uiA;
                    }

                    expZ = expA;
                    if (expB != 0)
                    {
                        sigB += 0x2000000000000000;
                    }
                    else
                    {
                        sigB <<= 1;
                    }

                    sigB = Primitives.ShiftRightJam64(sigB, (uint)expDiff);
                }

                sigZ = 0x2000000000000000 + sigA + sigB;
                if (sigZ < 0x4000000000000000)
                {
                    --expZ;
                    sigZ <<= 1;
                }
            }

            return RoundPackToF64(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return Specialize.PropagateNaNF64UI(uiA, uiB, ref state);
        }

        /// <summary>
        /// Subtracts the magnitude of <paramref name="uiB"/> from that of <paramref name="uiA"/>
        /// (softfloat_subMagsF64).
        /// </summary>
        /// <param name="uiA">
        /// The first operand.
        /// </param>
        /// <param name="uiB">
        /// The second operand.
        /// </param>
        /// <param name="signZ">
        /// The sign of the result if the magnitude of <paramref name="uiA"/> is the larger.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static ulong SubMagsF64(ulong uiA, ulong uiB, bool signZ, ref SoftFloatState state)
        {
            int expA = ExpF64UI(uiA);
            ulong sigA = FracF64UI(uiA);
            int expB = ExpF64UI(uiB);
            ulong sigB = FracF64UI(uiB);
            int shiftDist;
            int expZ;
            ulong sigZ;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0x7FF)
                {
                    if ((sigA | sigB) != 0)
                    {
                        goto propagateNaN;
                    }

                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                    return Specialize.DefaultNaNF64UI;
                }

                long sigDiff = (long)(sigA - sigB);
                if (sigDiff == 0)
                {
                    return PackToF64UI(state.RoundingMode == RoundingMode.Min, 0, 0);
                }

                if (expA != 0)
                {
                    --expA;
                }

                if (sigDiff < 0)
                {
                    signZ = !signZ;
                    sigDiff = -sigDiff;
                }

                shiftDist = Primitives.CountLeadingZeros64((ulong)sigDiff) - 11;
                expZ = expA - shiftDist;
                if (expZ < 0)
                {
                    shiftDist = expA;
                    expZ = 0;
                }

                return PackToF64UI(signZ, expZ, (ulong)(sigDiff << shiftDist));
            }
            else
            {
                sigA <<= 10;
                sigB <<= 10;
                if (expDiff < 0)
                {
                    signZ = !signZ;
                    if (expB == 0x7FF)
                    {
                        if (sigB != 0)
                        {
                            goto propagateNaN;
                        }

                        return PackToF64UI(signZ, 0x7FF, 0);
                    }

                    sigA += expA != 0 ? 0x4000000000000000 : sigA;
                    sigA = Primitives.ShiftRightJam64(sigA, (uint)-expDiff);
                    sigB |= 0x4000000000000000;
                    expZ = expB;
                    sigZ = sigB - sigA;
                }
                else
                {
                    if (expA == 0x7FF)
                    {
                        if (sigA != 0)
                        {
                            goto propagateNaN;
                        }

                        return uiA;
                    }

                    sigB += expB != 0 ? 0x4000000000000000 : sigB;
                    sigB = Primitives.ShiftRightJam64(sigB, (uint)expDiff);
                    sigA |= 0x4000000000000000;
                    expZ = expA;
                    sigZ = sigA - sigB;
                }

                return NormRoundPackToF64(signZ, expZ - 1, sigZ, ref state);
            }

        propagateNaN:
            return Specialize.PropagateNaNF64UI(uiA, uiB, ref state);
        }

        /// <summary>
        /// The fused multiply-add of three 64-bit values, A times B plus C with one rounding
        /// (softfloat_mulAddF64, the version for 64-bit integers). <paramref name="op"/> can negate
        /// the addend (<see cref="MulAddSubC"/>) or the product (<see cref="MulAddSubProd"/>).
        /// The 106-bit product is kept whole in a 128-bit value.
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
        internal static ulong MulAddF64(ulong uiA, ulong uiB, ulong uiC, byte op, ref SoftFloatState state)
        {
            bool signA = SignF64UI(uiA);
            int expA = ExpF64UI(uiA);
            ulong sigA = FracF64UI(uiA);
            bool signB = SignF64UI(uiB);
            int expB = ExpF64UI(uiB);
            ulong sigB = FracF64UI(uiB);
            bool signC = SignF64UI(uiC) ^ (op == MulAddSubC);
            int expC = ExpF64UI(uiC);
            ulong sigC = FracF64UI(uiC);
            bool signZ = signA ^ signB ^ (op == MulAddSubProd);
            ulong magBits;
            ulong uiZ;
            Exp16Sig64 normExpSig;
            int expZ;
            U128 sig128Z;
            ulong sigZ;
            int expDiff;

            // SoftFloat leaves sig128C unset when expDiff is not positive and only reads it when
            // it is; C# needs it set before any path, which changes nothing.
            U128 sig128C = default;
            int shiftDist;

            if (expA == 0x7FF)
            {
                if ((sigA != 0) || ((expB == 0x7FF) && (sigB != 0)))
                {
                    goto propagateNaN_ABC;
                }

                magBits = (ulong)(uint)expB | sigB;
                goto infProdArg;
            }

            if (expB == 0x7FF)
            {
                if (sigB != 0)
                {
                    goto propagateNaN_ABC;
                }

                magBits = (ulong)(uint)expA | sigA;
                goto infProdArg;
            }

            if (expC == 0x7FF)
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

                normExpSig = NormSubnormalF64Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    goto zeroProd;
                }

                normExpSig = NormSubnormalF64Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            expZ = expA + expB - 0x3FE;
            sigA = (sigA | 0x0010000000000000) << 10;
            sigB = (sigB | 0x0010000000000000) << 10;
            sig128Z = Primitives.Mul64To128(sigA, sigB);
            if (sig128Z.V64 < 0x2000000000000000)
            {
                --expZ;
                sig128Z = Primitives.Add128(sig128Z.V64, sig128Z.V0, sig128Z.V64, sig128Z.V0);
            }

            if (expC == 0)
            {
                if (sigC == 0)
                {
                    --expZ;
                    sigZ = sig128Z.V64 << 1 | (sig128Z.V0 != 0 ? 1UL : 0UL);
                    goto roundPack;
                }

                normExpSig = NormSubnormalF64Sig(sigC);
                expC = normExpSig.Exp;
                sigC = normExpSig.Sig;
            }

            sigC = (sigC | 0x0010000000000000) << 9;

            expDiff = expZ - expC;
            if (expDiff < 0)
            {
                expZ = expC;
                if ((signZ == signC) || (expDiff < -1))
                {
                    sig128Z.V64 = Primitives.ShiftRightJam64(sig128Z.V64, (uint)-expDiff);
                }
                else
                {
                    sig128Z = Primitives.ShortShiftRightJam128(sig128Z.V64, sig128Z.V0, 1);
                }
            }
            else if (expDiff != 0)
            {
                sig128C = Primitives.ShiftRightJam128(sigC, 0, (uint)expDiff);
            }

            if (signZ == signC)
            {
                if (expDiff <= 0)
                {
                    sigZ = (sigC + sig128Z.V64) | (sig128Z.V0 != 0 ? 1UL : 0UL);
                }
                else
                {
                    sig128Z = Primitives.Add128(sig128Z.V64, sig128Z.V0, sig128C.V64, sig128C.V0);
                    sigZ = sig128Z.V64 | (sig128Z.V0 != 0 ? 1UL : 0UL);
                }

                if (sigZ < 0x4000000000000000)
                {
                    --expZ;
                    sigZ <<= 1;
                }
            }
            else
            {
                if (expDiff < 0)
                {
                    signZ = signC;
                    sig128Z = Primitives.Sub128(sigC, 0, sig128Z.V64, sig128Z.V0);
                }
                else if (expDiff == 0)
                {
                    sig128Z.V64 = sig128Z.V64 - sigC;
                    if ((sig128Z.V64 | sig128Z.V0) == 0)
                    {
                        goto completeCancellation;
                    }

                    if ((sig128Z.V64 & 0x8000000000000000) != 0)
                    {
                        signZ = !signZ;
                        sig128Z = Primitives.Sub128(0, 0, sig128Z.V64, sig128Z.V0);
                    }
                }
                else
                {
                    sig128Z = Primitives.Sub128(sig128Z.V64, sig128Z.V0, sig128C.V64, sig128C.V0);
                }

                if (sig128Z.V64 == 0)
                {
                    expZ -= 64;
                    sig128Z.V64 = sig128Z.V0;
                    sig128Z.V0 = 0;
                }

                shiftDist = Primitives.CountLeadingZeros64(sig128Z.V64) - 1;
                expZ -= shiftDist;
                if (shiftDist < 0)
                {
                    sigZ = Primitives.ShortShiftRightJam64(sig128Z.V64, -shiftDist);
                }
                else
                {
                    sig128Z = Primitives.ShortShiftLeft128(sig128Z.V64, sig128Z.V0, shiftDist);
                    sigZ = sig128Z.V64;
                }

                sigZ |= sig128Z.V0 != 0 ? 1UL : 0UL;
            }

        roundPack:
            return RoundPackToF64(signZ, expZ, sigZ, ref state);

        propagateNaN_ABC:
            uiZ = Specialize.PropagateNaNF64UI(uiA, uiB, ref state);
            goto propagateNaN_ZC;

        infProdArg:
            if (magBits != 0)
            {
                uiZ = PackToF64UI(signZ, 0x7FF, 0);
                if (expC != 0x7FF)
                {
                    return uiZ;
                }

                if (sigC != 0)
                {
                    goto propagateNaN_ZC;
                }

                if (signZ == signC)
                {
                    return uiZ;
                }
            }

            state.ExceptionFlags |= ExceptionFlags.Invalid;
            uiZ = Specialize.DefaultNaNF64UI;

        propagateNaN_ZC:
            return Specialize.PropagateNaNF64UI(uiZ, uiC, ref state);

        zeroProd:
            // SoftFloat puts the completeCancellation label inside this if and jumps into it;
            // C# cannot jump into a block, so the label sits after it with the same body.
            uiZ = uiC;
            if ((((ulong)(uint)expC | sigC) == 0) && (signZ != signC))
            {
                goto completeCancellation;
            }

            return uiZ;

        completeCancellation:
            return PackToF64UI(state.RoundingMode == RoundingMode.Min, 0, 0);
        }
    }
}

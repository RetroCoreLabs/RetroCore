//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/s_normSubnormalF16Sig.c, source/s_roundPackToF16.c, source/s_addMagsF16.c,
//   source/s_subMagsF16.c, source/s_mulAddF16.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//
// source/s_normRoundPackToF16.c is not translated: in this commit only f16_rem calls it, and
// f16_rem is not translated.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The 16-bit building blocks: normalizing a subnormal, rounding and packing a result, and
    /// the magnitude add, magnitude subtract and fused multiply-add the operations call.
    /// </summary>
    internal static partial class Internals
    {
        /// <summary>
        /// Normalizes the significand of a subnormal 16-bit value (softfloat_normSubnormalF16Sig).
        /// </summary>
        /// <param name="sig">
        /// The fraction field, not zero.
        /// </param>
        /// <returns>
        /// The exponent and significand of the same value with bit 10 set.
        /// </returns>
        internal static Exp8Sig16 NormSubnormalF16Sig(uint sig)
        {
            int shiftDist = Primitives.CountLeadingZeros16((ushort)sig) - 5;
            Exp8Sig16 z;
            z.Exp = 1 - shiftDist;
            z.Sig = sig << shiftDist;
            return z;
        }

        /// <summary>
        /// Rounds and packs a 16-bit result (softfloat_roundPackToF16).
        /// </summary>
        /// <remarks>
        /// <paramref name="sig"/> has its binary point between bits 14 and 13, 4 bits to the left
        /// of where it is in the result; the exponent is one less than the true biased exponent,
        /// because the leading 1 of a normal significand adds into the exponent field on packing.
        /// Handles overflow to infinity or the largest finite value, and underflow to a subnormal,
        /// raising inexact, overflow and underflow as needed.
        /// </remarks>
        /// <param name="sign">
        /// The sign of the result.
        /// </param>
        /// <param name="exp">
        /// The exponent, one less than the biased exponent.
        /// </param>
        /// <param name="sig">
        /// The significand with 4 extra low bits.
        /// </param>
        /// <param name="state">
        /// The rounding mode and the flags to raise.
        /// </param>
        /// <returns>
        /// The bit pattern of the result.
        /// </returns>
        internal static ushort RoundPackToF16(bool sign, int exp, uint sig, ref SoftFloatState state)
        {
            RoundingMode roundingMode = state.RoundingMode;
            bool roundNearEven = roundingMode == RoundingMode.NearEven;
            uint roundIncrement = 0x8;
            if (!roundNearEven && (roundingMode != RoundingMode.NearMaxMag))
            {
                roundIncrement =
                    (roundingMode == (sign ? RoundingMode.Min : RoundingMode.Max))
                        ? 0xFu
                        : 0u;
            }

            uint roundBits = sig & 0xF;
            if (0x1D <= (uint)exp)
            {
                if (exp < 0)
                {
                    bool isTiny =
                        (Specialize.DetectTininess == Specialize.TininessBeforeRounding)
                            || (exp < -1) || (sig + roundIncrement < 0x8000);
                    sig = Primitives.ShiftRightJam32(sig, (uint)-exp);
                    exp = 0;
                    roundBits = sig & 0xF;
                    if (isTiny && (roundBits != 0))
                    {
                        state.ExceptionFlags |= ExceptionFlags.Underflow;
                    }
                }
                else if ((0x1D < exp) || (0x8000 <= sig + roundIncrement))
                {
                    state.ExceptionFlags |= ExceptionFlags.Overflow | ExceptionFlags.Inexact;
                    return (ushort)(PackToF16UI(sign, 0x1F, 0) - (roundIncrement == 0 ? 1u : 0u));
                }
            }

            sig = (sig + roundIncrement) >> 4;
            if (roundBits != 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Inexact;
                // SoftFloat sets the lowest bit here for round_odd; no RISC-V mode is odd.
            }

            sig &= ~(((roundBits ^ 8) == 0 ? 1u : 0u) & (roundNearEven ? 1u : 0u));
            if (sig == 0)
            {
                exp = 0;
            }

            return (ushort)PackToF16UI(sign, exp, sig);
        }

        /// <summary>
        /// Adds the magnitudes of two 16-bit values of the same sign (softfloat_addMagsF16).
        /// </summary>
        /// <remarks>
        /// Unlike the 32-bit version, the smaller operand is not shifted with a jam: the two
        /// significands are lined up in a 32-bit sum. When the exponents are 13 or more apart the
        /// smaller one cannot reach the result's rounding bits, and only its "epsilon" effect on
        /// directed rounding is applied.
        /// </remarks>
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
        internal static ushort AddMagsF16(uint uiA, uint uiB, ref SoftFloatState state)
        {
            int expA = ExpF16UI(uiA);
            uint sigA = FracF16UI(uiA);
            int expB = ExpF16UI(uiB);
            uint sigB = FracF16UI(uiB);
            uint uiZ;
            bool signZ;
            int expZ;
            uint sigZ;
            uint sigX;
            uint sigY;
            int shiftDist;
            uint sig32Z;
            RoundingMode roundingMode;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0)
                {
                    uiZ = uiA + sigB;
                    goto uiZ;
                }

                if (expA == 0x1F)
                {
                    if ((sigA | sigB) != 0)
                    {
                        goto propagateNaN;
                    }

                    uiZ = uiA;
                    goto uiZ;
                }

                signZ = SignF16UI(uiA);
                expZ = expA;
                sigZ = 0x0800 + sigA + sigB;
                if (((sigZ & 1) == 0) && (expZ < 0x1E))
                {
                    sigZ >>= 1;
                    goto pack;
                }

                sigZ <<= 3;
            }
            else
            {
                signZ = SignF16UI(uiA);
                if (expDiff < 0)
                {
                    if (expB == 0x1F)
                    {
                        if (sigB != 0)
                        {
                            goto propagateNaN;
                        }

                        uiZ = PackToF16UI(signZ, 0x1F, 0);
                        goto uiZ;
                    }

                    if (expDiff <= -13)
                    {
                        uiZ = PackToF16UI(signZ, expB, sigB);
                        if (((uint)expA | sigA) != 0)
                        {
                            goto addEpsilon;
                        }

                        goto uiZ;
                    }

                    expZ = expB;
                    sigX = sigB | 0x0400;
                    sigY = sigA + (expA != 0 ? 0x0400u : sigA);
                    shiftDist = 19 + expDiff;
                }
                else
                {
                    uiZ = uiA;
                    if (expA == 0x1F)
                    {
                        if (sigA != 0)
                        {
                            goto propagateNaN;
                        }

                        goto uiZ;
                    }

                    if (13 <= expDiff)
                    {
                        if (((uint)expB | sigB) != 0)
                        {
                            goto addEpsilon;
                        }

                        goto uiZ;
                    }

                    expZ = expA;
                    sigX = sigA | 0x0400;
                    sigY = sigB + (expB != 0 ? 0x0400u : sigB);
                    shiftDist = 19 - expDiff;
                }

                sig32Z = (sigX << 19) + (sigY << shiftDist);
                if (sig32Z < 0x40000000)
                {
                    --expZ;
                    sig32Z <<= 1;
                }

                sigZ = sig32Z >> 16;
                if ((sig32Z & 0xFFFF) != 0)
                {
                    sigZ |= 1;
                }
                else
                {
                    if (((sigZ & 0xF) == 0) && (expZ < 0x1E))
                    {
                        sigZ >>= 4;
                        goto pack;
                    }
                }
            }

            return RoundPackToF16(signZ, expZ, sigZ, ref state);

        propagateNaN:
            uiZ = Specialize.PropagateNaNF16UI(uiA, uiB, ref state);
            goto uiZ;

        addEpsilon:
            // The smaller operand is too small to change the result except by pushing a
            // directed rounding one step away from zero.
            roundingMode = state.RoundingMode;
            if (roundingMode != RoundingMode.NearEven)
            {
                if (roundingMode == (SignF16UI(uiZ) ? RoundingMode.Min : RoundingMode.Max))
                {
                    ++uiZ;
                    if ((ushort)(uiZ << 1) == 0xF800)
                    {
                        state.ExceptionFlags |= ExceptionFlags.Overflow | ExceptionFlags.Inexact;
                    }
                }

                // SoftFloat sets the lowest bit here for round_odd; no RISC-V mode is odd.
            }

            state.ExceptionFlags |= ExceptionFlags.Inexact;
            goto uiZ;

        pack:
            uiZ = PackToF16UI(signZ, expZ, sigZ);

        uiZ:
            return (ushort)uiZ;
        }

        /// <summary>
        /// Subtracts the magnitude of <paramref name="uiB"/> from that of <paramref name="uiA"/>
        /// (softfloat_subMagsF16): the sum of two values of opposite sign, or the difference of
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
        internal static ushort SubMagsF16(uint uiA, uint uiB, ref SoftFloatState state)
        {
            int expA = ExpF16UI(uiA);
            uint sigA = FracF16UI(uiA);
            int expB = ExpF16UI(uiB);
            uint sigB = FracF16UI(uiB);
            uint uiZ;
            bool signZ;
            int shiftDist;
            int expZ;
            uint sigZ;
            uint sigX;
            uint sigY;
            uint sig32Z;
            RoundingMode roundingMode;

            int expDiff = expA - expB;
            if (expDiff == 0)
            {
                if (expA == 0x1F)
                {
                    if ((sigA | sigB) != 0)
                    {
                        goto propagateNaN;
                    }

                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                    uiZ = Specialize.DefaultNaNF16UI;
                    goto uiZ;
                }

                // int_fast16_t: the difference of the two unsigned fractions, taken as signed.
                int sigDiff = (int)sigA - (int)sigB;
                if (sigDiff == 0)
                {
                    uiZ = PackToF16UI(state.RoundingMode == RoundingMode.Min, 0, 0);
                    goto uiZ;
                }

                if (expA != 0)
                {
                    --expA;
                }

                signZ = SignF16UI(uiA);
                if (sigDiff < 0)
                {
                    signZ = !signZ;
                    sigDiff = -sigDiff;
                }

                shiftDist = Primitives.CountLeadingZeros16((ushort)sigDiff) - 5;
                expZ = expA - shiftDist;
                if (expZ < 0)
                {
                    shiftDist = expA;
                    expZ = 0;
                }

                sigZ = (uint)sigDiff << shiftDist;
                goto pack;
            }
            else
            {
                signZ = SignF16UI(uiA);
                if (expDiff < 0)
                {
                    signZ = !signZ;
                    if (expB == 0x1F)
                    {
                        if (sigB != 0)
                        {
                            goto propagateNaN;
                        }

                        uiZ = PackToF16UI(signZ, 0x1F, 0);
                        goto uiZ;
                    }

                    if (expDiff <= -13)
                    {
                        uiZ = PackToF16UI(signZ, expB, sigB);
                        if (((uint)expA | sigA) != 0)
                        {
                            goto subEpsilon;
                        }

                        goto uiZ;
                    }

                    // The difference is formed at the scale of the smaller exponent, so the
                    // result exponent starts from A's.
                    expZ = expA + 19;
                    sigX = sigB | 0x0400;
                    sigY = sigA + (expA != 0 ? 0x0400u : sigA);
                    expDiff = -expDiff;
                }
                else
                {
                    uiZ = uiA;
                    if (expA == 0x1F)
                    {
                        if (sigA != 0)
                        {
                            goto propagateNaN;
                        }

                        goto uiZ;
                    }

                    if (13 <= expDiff)
                    {
                        if (((uint)expB | sigB) != 0)
                        {
                            goto subEpsilon;
                        }

                        goto uiZ;
                    }

                    expZ = expB + 19;
                    sigX = sigA | 0x0400;
                    sigY = sigB + (expB != 0 ? 0x0400u : sigB);
                }

                sig32Z = (sigX << expDiff) - sigY;
                shiftDist = Primitives.CountLeadingZeros32(sig32Z) - 1;
                sig32Z <<= shiftDist;
                expZ -= shiftDist;
                sigZ = sig32Z >> 16;
                if ((sig32Z & 0xFFFF) != 0)
                {
                    sigZ |= 1;
                }
                else
                {
                    if (((sigZ & 0xF) == 0) && ((uint)expZ < 0x1E))
                    {
                        sigZ >>= 4;
                        goto pack;
                    }
                }

                return RoundPackToF16(signZ, expZ, sigZ, ref state);
            }

        propagateNaN:
            uiZ = Specialize.PropagateNaNF16UI(uiA, uiB, ref state);
            goto uiZ;

        subEpsilon:
            // The smaller operand is too small to change the result except by pulling a
            // directed rounding one step toward zero.
            roundingMode = state.RoundingMode;
            if (roundingMode != RoundingMode.NearEven)
            {
                if ((roundingMode == RoundingMode.MinMag)
                    || (roundingMode == (SignF16UI(uiZ) ? RoundingMode.Max : RoundingMode.Min)))
                {
                    --uiZ;
                }

                // SoftFloat makes the result (uiZ - 1) | 1 here for round_odd; no RISC-V mode
                // is odd.
            }

            state.ExceptionFlags |= ExceptionFlags.Inexact;
            goto uiZ;

        pack:
            uiZ = PackToF16UI(signZ, expZ, sigZ);

        uiZ:
            return (ushort)uiZ;
        }

        /// <summary>
        /// The fused multiply-add of three 16-bit values, A times B plus C with one rounding
        /// (softfloat_mulAddF16). <paramref name="op"/> can negate the addend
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
        internal static ushort MulAddF16(uint uiA, uint uiB, uint uiC, byte op, ref SoftFloatState state)
        {
            bool signA = SignF16UI(uiA);
            int expA = ExpF16UI(uiA);
            uint sigA = FracF16UI(uiA);
            bool signB = SignF16UI(uiB);
            int expB = ExpF16UI(uiB);
            uint sigB = FracF16UI(uiB);
            bool signC = SignF16UI(uiC) ^ (op == MulAddSubC);
            int expC = ExpF16UI(uiC);
            uint sigC = FracF16UI(uiC);
            bool signProd = signA ^ signB ^ (op == MulAddSubProd);
            uint magBits;
            uint uiZ;
            Exp8Sig16 normExpSig;
            bool signZ;
            int expZ;
            uint sigZ;
            uint sig32Z;
            int shiftDist;

            if (expA == 0x1F)
            {
                if ((sigA != 0) || ((expB == 0x1F) && (sigB != 0)))
                {
                    goto propagateNaN_ABC;
                }

                magBits = (uint)expB | sigB;
                goto infProdArg;
            }

            if (expB == 0x1F)
            {
                if (sigB != 0)
                {
                    goto propagateNaN_ABC;
                }

                magBits = (uint)expA | sigA;
                goto infProdArg;
            }

            if (expC == 0x1F)
            {
                if (sigC != 0)
                {
                    uiZ = 0;
                    goto propagateNaN_ZC;
                }

                uiZ = uiC;
                goto uiZ;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zeroProd;
                }

                normExpSig = NormSubnormalF16Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    goto zeroProd;
                }

                normExpSig = NormSubnormalF16Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            int expProd = expA + expB - 0xE;
            sigA = (sigA | 0x0400) << 4;
            sigB = (sigB | 0x0400) << 4;
            uint sigProd = sigA * sigB;
            if (sigProd < 0x20000000)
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
                    sigZ = sigProd >> 15 | ((sigProd & 0x7FFF) != 0 ? 1u : 0u);
                    goto roundPack;
                }

                normExpSig = NormSubnormalF16Sig(sigC);
                expC = normExpSig.Exp;
                sigC = normExpSig.Sig;
            }

            sigC = (sigC | 0x0400) << 3;

            int expDiff = expProd - expC;
            if (signProd == signC)
            {
                if (expDiff <= 0)
                {
                    expZ = expC;
                    sigZ = sigC + Primitives.ShiftRightJam32(sigProd, (uint)(16 - expDiff));
                }
                else
                {
                    expZ = expProd;
                    sig32Z = sigProd + Primitives.ShiftRightJam32(sigC << 16, (uint)expDiff);
                    sigZ = sig32Z >> 16 | ((sig32Z & 0xFFFF) != 0 ? 1u : 0u);
                }

                if (sigZ < 0x4000)
                {
                    --expZ;
                    sigZ <<= 1;
                }
            }
            else
            {
                uint sig32C = sigC << 16;
                if (expDiff < 0)
                {
                    signZ = signC;
                    expZ = expC;
                    sig32Z = sig32C - Primitives.ShiftRightJam32(sigProd, (uint)-expDiff);
                }
                else if (expDiff == 0)
                {
                    expZ = expProd;
                    // Both values are below 2 to the 31st, so a negative difference shows in
                    // bit 31 whether the fast type is 32 or 64 bits wide.
                    sig32Z = sigProd - sig32C;
                    if (sig32Z == 0)
                    {
                        goto completeCancellation;
                    }

                    if ((sig32Z & 0x80000000) != 0)
                    {
                        signZ = !signZ;
                        sig32Z = 0u - sig32Z;
                    }
                }
                else
                {
                    expZ = expProd;
                    sig32Z = sigProd - Primitives.ShiftRightJam32(sig32C, (uint)expDiff);
                }

                shiftDist = Primitives.CountLeadingZeros32(sig32Z) - 1;
                expZ -= shiftDist;
                shiftDist -= 16;
                if (shiftDist < 0)
                {
                    sigZ =
                        sig32Z >> -shiftDist
                            | ((sig32Z << (shiftDist & 31)) != 0 ? 1u : 0u);
                }
                else
                {
                    sigZ = sig32Z << shiftDist;
                }
            }

        roundPack:
            return RoundPackToF16(signZ, expZ, sigZ, ref state);

        propagateNaN_ABC:
            uiZ = Specialize.PropagateNaNF16UI(uiA, uiB, ref state);
            goto propagateNaN_ZC;

        infProdArg:
            if (magBits != 0)
            {
                uiZ = PackToF16UI(signProd, 0x1F, 0);
                if (expC != 0x1F)
                {
                    goto uiZ;
                }

                if (sigC != 0)
                {
                    goto propagateNaN_ZC;
                }

                if (signProd == signC)
                {
                    goto uiZ;
                }
            }

            state.ExceptionFlags |= ExceptionFlags.Invalid;
            uiZ = Specialize.DefaultNaNF16UI;

        propagateNaN_ZC:
            uiZ = Specialize.PropagateNaNF16UI(uiZ, uiC, ref state);
            goto uiZ;

        zeroProd:
            // SoftFloat puts the completeCancellation label inside this if and jumps into it;
            // C# cannot jump into a block, so the label sits after it with the same body.
            uiZ = uiC;
            if ((((uint)expC | sigC) == 0) && (signProd != signC))
            {
                goto completeCancellation;
            }

            goto uiZ;

        completeCancellation:
            uiZ = PackToF16UI(state.RoundingMode == RoundingMode.Min, 0, 0);

        uiZ:
            return (ushort)uiZ;
        }
    }
}

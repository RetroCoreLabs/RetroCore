//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/f16_add.c, source/f16_sub.c, source/f16_mul.c, source/f16_div.c,
//   source/f16_sqrt.c, source/f16_mulAdd.c, source/f16_eq.c, source/f16_lt.c,
//   source/f16_le.c, source/f16_eq_signaling.c, source/f16_lt_quiet.c,
//   source/f16_le_quiet.c, source/f16_isSignalingNaN.c, source/f16_to_f32.c,
//   source/f16_to_f64.c, source/f16_to_i32.c, source/f16_to_ui32.c, source/f16_to_i64.c,
//   source/f16_to_ui64.c, source/i32_to_f16.c, source/ui32_to_f16.c, source/i64_to_f16.c,
//   source/ui64_to_f16.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// IEEE 754 binary16 (half precision) operations on raw bit patterns, translated from
    /// Berkeley SoftFloat 3e with the RISC-V specialization.
    /// </summary>
    /// <remarks>
    /// A value is its 16-bit pattern in a <see cref="ushort"/>: sign in bit 15, biased exponent in
    /// bits 14 to 10, fraction in bits 9 to 0. No host floating-point type is used anywhere.
    /// Every operation that can round or raise a flag takes the caller's
    /// <see cref="SoftFloatState"/> by reference: it reads the rounding mode from it and ORs the
    /// flags it raises into it. A NaN result is always the canonical NaN 0x7E00.
    /// The SoftFloat function each method translates is named in its summary.
    /// </remarks>
    public static class F16
    {
        /// <summary>
        /// Adds two values (f16_add).
        /// </summary>
        /// <param name="a">
        /// The first operand.
        /// </param>
        /// <param name="b">
        /// The second operand.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded sum.
        /// </returns>
        public static ushort Add(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.SignF16UI(uiA ^ uiB))
            {
                return Internals.SubMagsF16(uiA, uiB, ref state);
            }
            else
            {
                return Internals.AddMagsF16(uiA, uiB, ref state);
            }
        }

        /// <summary>
        /// Subtracts <paramref name="b"/> from <paramref name="a"/> (f16_sub).
        /// </summary>
        /// <param name="a">
        /// The value subtracted from.
        /// </param>
        /// <param name="b">
        /// The value subtracted.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded difference.
        /// </returns>
        public static ushort Sub(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.SignF16UI(uiA ^ uiB))
            {
                return Internals.AddMagsF16(uiA, uiB, ref state);
            }
            else
            {
                return Internals.SubMagsF16(uiA, uiB, ref state);
            }
        }

        /// <summary>
        /// Multiplies two values (f16_mul).
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded product.
        /// </returns>
        public static ushort Mul(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            bool signA = Internals.SignF16UI(uiA);
            int expA = Internals.ExpF16UI(uiA);
            uint sigA = Internals.FracF16UI(uiA);
            uint uiB = b;
            bool signB = Internals.SignF16UI(uiB);
            int expB = Internals.ExpF16UI(uiB);
            uint sigB = Internals.FracF16UI(uiB);
            bool signZ = signA ^ signB;
            uint magBits;
            Exp8Sig16 normExpSig;

            if (expA == 0x1F)
            {
                if ((sigA != 0) || ((expB == 0x1F) && (sigB != 0)))
                {
                    goto propagateNaN;
                }

                magBits = (uint)expB | sigB;
                goto infArg;
            }

            if (expB == 0x1F)
            {
                if (sigB != 0)
                {
                    goto propagateNaN;
                }

                magBits = (uint)expA | sigA;
                goto infArg;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF16Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF16Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            // The product of a 15-bit and a 16-bit significand fits in 31 bits; its low 16
            // bits are jammed into one sticky bit.
            int expZ = expA + expB - 0xF;
            sigA = (sigA | 0x0400) << 4;
            sigB = (sigB | 0x0400) << 5;
            uint sig32Z = sigA * sigB;
            uint sigZ = sig32Z >> 16;
            if ((sig32Z & 0xFFFF) != 0)
            {
                sigZ |= 1;
            }

            if (sigZ < 0x4000)
            {
                --expZ;
                sigZ <<= 1;
            }

            return Internals.RoundPackToF16(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return (ushort)Specialize.PropagateNaNF16UI(uiA, uiB, ref state);

        infArg:
            if (magBits == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return Specialize.DefaultNaNF16UI;
            }
            else
            {
                return (ushort)Internals.PackToF16UI(signZ, 0x1F, 0);
            }

        zero:
            return (ushort)Internals.PackToF16UI(signZ, 0, 0);
        }

        /// <summary>
        /// Divides <paramref name="a"/> by <paramref name="b"/> (f16_div).
        /// </summary>
        /// <remarks>
        /// The quotient starts from a reciprocal of the divisor looked up in the same two tables
        /// <see cref="Primitives.ApproxRecip32_1"/> uses, with one linear step. One remainder
        /// step refines it, and when it lands close to a rounding boundary the exact remainder
        /// corrects it. This is SoftFloat's code for builds without SOFTFLOAT_FAST_DIV32TO16.
        /// </remarks>
        /// <param name="a">
        /// The dividend.
        /// </param>
        /// <param name="b">
        /// The divisor.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded quotient.
        /// </returns>
        public static ushort Div(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            bool signA = Internals.SignF16UI(uiA);
            int expA = Internals.ExpF16UI(uiA);
            uint sigA = Internals.FracF16UI(uiA);
            uint uiB = b;
            bool signB = Internals.SignF16UI(uiB);
            int expB = Internals.ExpF16UI(uiB);
            uint sigB = Internals.FracF16UI(uiB);
            bool signZ = signA ^ signB;
            Exp8Sig16 normExpSig;

            if (expA == 0x1F)
            {
                if (sigA != 0)
                {
                    goto propagateNaN;
                }

                if (expB == 0x1F)
                {
                    if (sigB != 0)
                    {
                        goto propagateNaN;
                    }

                    goto invalid;
                }

                goto infinity;
            }

            if (expB == 0x1F)
            {
                if (sigB != 0)
                {
                    goto propagateNaN;
                }

                goto zero;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    if (((uint)expA | sigA) == 0)
                    {
                        goto invalid;
                    }

                    state.ExceptionFlags |= ExceptionFlags.Infinite;
                    goto infinity;
                }

                normExpSig = Internals.NormSubnormalF16Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF16Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = expA - expB + 0xE;
            sigA |= 0x0400;
            sigB |= 0x0400;
            if (sigA < sigB)
            {
                --expZ;
                sigA <<= 5;
            }
            else
            {
                sigA <<= 4;
            }

            int index = (int)((sigB >> 6) & 0xF);
            ushort r0 = (ushort)(Primitives.ApproxRecip1k0s[index] - ((Primitives.ApproxRecip1k1s[index] * (sigB & 0x3F)) >> 10));

            // sigZ and rem are uint_fast16_t, 64 bits wide in the x86-64 build the vectors come
            // from; they are kept that wide here so that every bit the C code keeps is kept.
            ulong sigZ = ((ulong)sigA * r0) >> 16;
            ulong rem = ((ulong)sigA << 10) - sigZ * sigB;
            sigZ += (rem * r0) >> 26;

            ++sigZ;
            if ((sigZ & 7) == 0)
            {
                sigZ &= ~1UL;
                rem = ((ulong)sigA << 10) - sigZ * sigB;
                if ((rem & 0x8000) != 0)
                {
                    sigZ -= 2;
                }
                else
                {
                    if (rem != 0)
                    {
                        sigZ |= 1;
                    }
                }
            }

            return Internals.RoundPackToF16(signZ, expZ, (uint)sigZ, ref state);

        propagateNaN:
            return (ushort)Specialize.PropagateNaNF16UI(uiA, uiB, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return Specialize.DefaultNaNF16UI;

        infinity:
            return (ushort)Internals.PackToF16UI(signZ, 0x1F, 0);

        zero:
            return (ushort)Internals.PackToF16UI(signZ, 0, 0);
        }

        /// <summary>
        /// The square root (f16_sqrt). The square root of negative zero is negative zero; of any
        /// other negative value, the canonical NaN with the invalid flag.
        /// </summary>
        /// <remarks>
        /// The root starts from a reciprocal square root looked up in the same two tables
        /// <see cref="Primitives.ApproxRecipSqrt32_1"/> uses, refined by one step, and close to a
        /// rounding boundary is corrected with the sign of the exact remainder.
        /// </remarks>
        /// <param name="a">
        /// The operand.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded square root.
        /// </returns>
        public static ushort Sqrt(ushort a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool signA = Internals.SignF16UI(uiA);
            int expA = Internals.ExpF16UI(uiA);
            uint sigA = Internals.FracF16UI(uiA);
            Exp8Sig16 normExpSig;

            if (expA == 0x1F)
            {
                if (sigA != 0)
                {
                    return (ushort)Specialize.PropagateNaNF16UI(uiA, 0, ref state);
                }

                if (!signA)
                {
                    return a;
                }

                goto invalid;
            }

            if (signA)
            {
                if (((uint)expA | sigA) == 0)
                {
                    return a;
                }

                goto invalid;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    return a;
                }

                normExpSig = Internals.NormSubnormalF16Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = ((expA - 0xF) >> 1) + 0xE;
            expA &= 1;
            sigA |= 0x0400;
            int index = (int)(((sigA >> 6) & 0xE) + (uint)expA);

            // r0, ESqrR0, recipSqrt16 and sigZ are uint_fast16_t and uint_fast32_t, 64 bits wide
            // in the x86-64 build the vectors come from. ESqrR0 times sigA needs more than 32
            // bits; only bits 16 to 31 of it reach sigma0, but it is kept 64 bits wide here as
            // in that build. sigma0 and negRem are uint16_t in SoftFloat and are cut to 16 bits.
            ulong r0 = (ulong)(Primitives.ApproxRecipSqrt1k0s[index] - ((Primitives.ApproxRecipSqrt1k1s[index] * (sigA & 0x7F)) >> 11));
            ulong eSqrR0 = (r0 * r0) >> 1;
            if (expA != 0)
            {
                eSqrR0 >>= 1;
            }

            ushort sigma0 = (ushort)~((eSqrR0 * sigA) >> 16);
            ulong recipSqrt16 = r0 + ((r0 * sigma0) >> 25);
            if ((recipSqrt16 & 0x8000) == 0)
            {
                recipSqrt16 = 0x8000;
            }

            ulong sigZ = ((ulong)(sigA << 5) * recipSqrt16) >> 16;
            if (expA != 0)
            {
                sigZ >>= 1;
            }

            ++sigZ;
            if ((sigZ & 7) == 0)
            {
                ulong shiftedSigZ = sigZ >> 1;
                ushort negRem = (ushort)(shiftedSigZ * shiftedSigZ);
                sigZ &= ~1UL;
                if ((negRem & 0x8000) != 0)
                {
                    sigZ |= 1;
                }
                else
                {
                    if (negRem != 0)
                    {
                        --sigZ;
                    }
                }
            }

            return Internals.RoundPackToF16(false, expZ, (uint)sigZ, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return Specialize.DefaultNaNF16UI;
        }

        /// <summary>
        /// The fused multiply-add: <paramref name="a"/> times <paramref name="b"/> plus
        /// <paramref name="c"/>, rounded once (f16_mulAdd).
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <param name="c">
        /// The addend.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The rounded result.
        /// </returns>
        public static ushort MulAdd(ushort a, ushort b, ushort c, ref SoftFloatState state)
        {
            return Internals.MulAddF16(a, b, c, 0, ref state);
        }

        /// <summary>
        /// Quiet equality (f16_eq): false if either operand is a NaN, raising invalid only for a
        /// signaling NaN. Positive and negative zero are equal.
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
        public static bool Eq(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF16UI(uiA) || Internals.IsNaNF16UI(uiB))
            {
                if (Specialize.IsSigNaNF16UI(uiA) || Specialize.IsSigNaNF16UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            return (uiA == uiB) || (ushort)((uiA | uiB) << 1) == 0;
        }

        /// <summary>
        /// Signaling less-than (f16_lt): false, with the invalid flag, if either operand is any NaN.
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
        public static bool Lt(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF16UI(uiA) || Internals.IsNaNF16UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignF16UI(uiA);
            bool signB = Internals.SignF16UI(uiB);
            return
                (signA != signB)
                    ? signA && ((ushort)((uiA | uiB) << 1) != 0)
                    : (uiA != uiB) && (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Signaling less-than-or-equal (f16_le): false, with the invalid flag, if either operand
        /// is any NaN.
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
        public static bool Le(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF16UI(uiA) || Internals.IsNaNF16UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignF16UI(uiA);
            bool signB = Internals.SignF16UI(uiB);
            return
                (signA != signB)
                    ? signA || (ushort)((uiA | uiB) << 1) == 0
                    : (uiA == uiB) || (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Signaling equality (f16_eq_signaling): false, with the invalid flag, if either operand
        /// is any NaN.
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
        public static bool EqSignaling(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF16UI(uiA) || Internals.IsNaNF16UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            return (uiA == uiB) || (ushort)((uiA | uiB) << 1) == 0;
        }

        /// <summary>
        /// Quiet less-than (f16_lt_quiet): false if either operand is a NaN, raising invalid only
        /// for a signaling NaN.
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
        public static bool LtQuiet(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF16UI(uiA) || Internals.IsNaNF16UI(uiB))
            {
                if (Specialize.IsSigNaNF16UI(uiA) || Specialize.IsSigNaNF16UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignF16UI(uiA);
            bool signB = Internals.SignF16UI(uiB);
            return
                (signA != signB)
                    ? signA && ((ushort)((uiA | uiB) << 1) != 0)
                    : (uiA != uiB) && (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Quiet less-than-or-equal (f16_le_quiet): false if either operand is a NaN, raising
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
        public static bool LeQuiet(ushort a, ushort b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF16UI(uiA) || Internals.IsNaNF16UI(uiB))
            {
                if (Specialize.IsSigNaNF16UI(uiA) || Specialize.IsSigNaNF16UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignF16UI(uiA);
            bool signB = Internals.SignF16UI(uiB);
            return
                (signA != signB)
                    ? signA || (ushort)((uiA | uiB) << 1) == 0
                    : (uiA == uiB) || (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Whether a value is a signaling NaN (f16_isSignalingNaN). Raises no flag.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        public static bool IsSignalingNaN(ushort a)
        {
            return Specialize.IsSigNaNF16UI(a);
        }

        /// <summary>
        /// Converts to binary32 (f16_to_f32). Exact; a NaN becomes the canonical 32-bit NaN, with
        /// the invalid flag if it was signaling.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The binary32 bit pattern.
        /// </returns>
        public static uint ToF32(ushort a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF16UI(uiA);
            int exp = Internals.ExpF16UI(uiA);
            uint frac = Internals.FracF16UI(uiA);

            if (exp == 0x1F)
            {
                if (frac != 0)
                {
                    Specialize.F16UIToCommonNaN(uiA, out CommonNaN commonNaN, ref state);
                    return Specialize.CommonNaNToF32UI(in commonNaN);
                }
                else
                {
                    return Internals.PackToF32UI(sign, 0xFF, 0);
                }
            }

            if (exp == 0)
            {
                if (frac == 0)
                {
                    return Internals.PackToF32UI(sign, 0, 0);
                }

                // The normalized significand keeps its leading 1 in bit 10; one less in the
                // exponent makes that bit add into the exponent field on packing.
                Exp8Sig16 normExpSig = Internals.NormSubnormalF16Sig(frac);
                exp = normExpSig.Exp - 1;
                frac = normExpSig.Sig;
            }

            return Internals.PackToF32UI(sign, exp + 0x70, frac << 13);
        }

        /// <summary>
        /// Converts to binary64 (f16_to_f64). Exact; a NaN becomes the canonical 64-bit NaN, with
        /// the invalid flag if it was signaling.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The binary64 bit pattern.
        /// </returns>
        public static ulong ToF64(ushort a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF16UI(uiA);
            int exp = Internals.ExpF16UI(uiA);
            uint frac = Internals.FracF16UI(uiA);

            if (exp == 0x1F)
            {
                if (frac != 0)
                {
                    Specialize.F16UIToCommonNaN(uiA, out CommonNaN commonNaN, ref state);
                    return Specialize.CommonNaNToF64UI(in commonNaN);
                }
                else
                {
                    return Internals.PackToF64UI(sign, 0x7FF, 0);
                }
            }

            if (exp == 0)
            {
                if (frac == 0)
                {
                    return Internals.PackToF64UI(sign, 0, 0);
                }

                Exp8Sig16 normExpSig = Internals.NormSubnormalF16Sig(frac);
                exp = normExpSig.Exp - 1;
                frac = normExpSig.Sig;
            }

            return Internals.PackToF64UI(sign, exp + 0x3F0, (ulong)frac << 42);
        }

        /// <summary>
        /// Converts to a 32-bit signed integer (f16_to_i32). Infinity or NaN raises invalid and
        /// gives 0x7FFFFFFF for NaN and positive infinity, 0x80000000 for negative infinity (the
        /// RISC-V results); every finite binary16 value fits.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode for this conversion; the state's rounding mode is not used.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag when the value was not an integer.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        public static int ToI32(ushort a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF16UI(uiA);
            int exp = Internals.ExpF16UI(uiA);
            uint frac = Internals.FracF16UI(uiA);

            if (exp == 0x1F)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return
                    frac != 0 ? Specialize.I32FromNaN
                        : sign ? Specialize.I32FromNegOverflow : Specialize.I32FromPosOverflow;
            }

            // A value of 2 to the 10th or more is already an integer and is shifted into place;
            // a smaller one gets 12 fraction bits for the rounding.
            int sig32 = (int)frac;
            if (exp != 0)
            {
                sig32 |= 0x0400;
                int shiftDist = exp - 0x19;
                if (0 <= shiftDist)
                {
                    sig32 <<= shiftDist;
                    return sign ? -sig32 : sig32;
                }

                shiftDist = exp - 0x0D;
                if (0 < shiftDist)
                {
                    sig32 <<= shiftDist;
                }
            }

            return Internals.RoundToI32(sign, (uint)sig32, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 32-bit unsigned integer (f16_to_ui32). Infinity, NaN or a negative value
        /// that does not round to zero raises invalid and gives 0xFFFFFFFF for NaN and positive
        /// infinity, 0 for negative values (the RISC-V results).
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode for this conversion; the state's rounding mode is not used.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag when the value was not an integer.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        public static uint ToUI32(ushort a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF16UI(uiA);
            int exp = Internals.ExpF16UI(uiA);
            uint frac = Internals.FracF16UI(uiA);

            if (exp == 0x1F)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return
                    frac != 0 ? Specialize.UI32FromNaN
                        : sign ? Specialize.UI32FromNegOverflow : Specialize.UI32FromPosOverflow;
            }

            uint sig32 = frac;
            if (exp != 0)
            {
                sig32 |= 0x0400;
                int shiftDist = exp - 0x19;
                if ((0 <= shiftDist) && !sign)
                {
                    return sig32 << shiftDist;
                }

                shiftDist = exp - 0x0D;
                if (0 < shiftDist)
                {
                    sig32 <<= shiftDist;
                }
            }

            return Internals.RoundToUI32(sign, sig32, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 64-bit signed integer (f16_to_i64). Infinity or NaN raises invalid and
        /// gives 0x7FFFFFFFFFFFFFFF for NaN and positive infinity, 0x8000000000000000 for
        /// negative infinity.
        /// </summary>
        /// <remarks>
        /// At this SoftFloat commit f16_to_i64 ends in softfloat_roundToI32, not
        /// softfloat_roundToI64, and its result is widened; the translation does the same. Every
        /// finite binary16 value fits in 32 bits, so that rounding never reports invalid.
        /// </remarks>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode for this conversion; the state's rounding mode is not used.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag when the value was not an integer.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        public static long ToI64(ushort a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF16UI(uiA);
            int exp = Internals.ExpF16UI(uiA);
            uint frac = Internals.FracF16UI(uiA);

            if (exp == 0x1F)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return
                    frac != 0 ? Specialize.I64FromNaN
                        : sign ? Specialize.I64FromNegOverflow : Specialize.I64FromPosOverflow;
            }

            int sig32 = (int)frac;
            if (exp != 0)
            {
                sig32 |= 0x0400;
                int shiftDist = exp - 0x19;
                if (0 <= shiftDist)
                {
                    sig32 <<= shiftDist;
                    return sign ? -sig32 : sig32;
                }

                shiftDist = exp - 0x0D;
                if (0 < shiftDist)
                {
                    sig32 <<= shiftDist;
                }
            }

            return Internals.RoundToI32(sign, (uint)sig32, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 64-bit unsigned integer (f16_to_ui64). Infinity, NaN or a negative value
        /// that does not round to zero raises invalid and gives 0xFFFFFFFFFFFFFFFF for NaN and
        /// positive infinity, 0 for negative values.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode for this conversion; the state's rounding mode is not used.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag when the value was not an integer.
        /// </param>
        /// <param name="state">
        /// The flags to raise.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        public static ulong ToUI64(ushort a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF16UI(uiA);
            int exp = Internals.ExpF16UI(uiA);
            uint frac = Internals.FracF16UI(uiA);

            if (exp == 0x1F)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return
                    frac != 0 ? Specialize.UI64FromNaN
                        : sign ? Specialize.UI64FromNegOverflow : Specialize.UI64FromPosOverflow;
            }

            uint sig32 = frac;
            if (exp != 0)
            {
                sig32 |= 0x0400;
                int shiftDist = exp - 0x19;
                if ((0 <= shiftDist) && !sign)
                {
                    return sig32 << shiftDist;
                }

                shiftDist = exp - 0x0D;
                if (0 < shiftDist)
                {
                    sig32 <<= shiftDist;
                }
            }

            // The integer part above the 12 fraction bits, and the fraction moved to the top of
            // the 64-bit extra word, as softfloat_roundToUI64 takes them.
            return Internals.RoundToUI64(sign, sig32 >> 12, (ulong)sig32 << 52, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts a 32-bit signed integer, rounding with the state's mode (i32_to_f16).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary16 bit pattern.
        /// </returns>
        public static ushort FromI32(int a, ref SoftFloatState state)
        {
            bool sign = a < 0;
            uint absA = sign ? 0u - (uint)a : (uint)a;
            int shiftDist = Primitives.CountLeadingZeros32(absA) - 21;
            if (0 <= shiftDist)
            {
                return
                    a != 0
                        ? (ushort)Internals.PackToF16UI(sign, 0x18 - shiftDist, absA << shiftDist)
                        : (ushort)0;
            }
            else
            {
                shiftDist += 4;
                uint sig =
                    (shiftDist < 0)
                        ? absA >> -shiftDist | ((absA << (shiftDist & 31)) != 0 ? 1u : 0u)
                        : absA << shiftDist;
                return Internals.RoundPackToF16(sign, 0x1C - shiftDist, sig, ref state);
            }
        }

        /// <summary>
        /// Converts a 32-bit unsigned integer, rounding with the state's mode (ui32_to_f16).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary16 bit pattern.
        /// </returns>
        public static ushort FromUI32(uint a, ref SoftFloatState state)
        {
            int shiftDist = Primitives.CountLeadingZeros32(a) - 21;
            if (0 <= shiftDist)
            {
                return
                    a != 0
                        ? (ushort)Internals.PackToF16UI(false, 0x18 - shiftDist, a << shiftDist)
                        : (ushort)0;
            }
            else
            {
                shiftDist += 4;
                uint sig =
                    (shiftDist < 0)
                        ? a >> -shiftDist | ((a << (shiftDist & 31)) != 0 ? 1u : 0u)
                        : a << shiftDist;
                return Internals.RoundPackToF16(false, 0x1C - shiftDist, sig, ref state);
            }
        }

        /// <summary>
        /// Converts a 64-bit signed integer, rounding with the state's mode (i64_to_f16).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary16 bit pattern.
        /// </returns>
        public static ushort FromI64(long a, ref SoftFloatState state)
        {
            bool sign = a < 0;
            ulong absA = sign ? 0UL - (ulong)a : (ulong)a;
            int shiftDist = Primitives.CountLeadingZeros64(absA) - 53;
            if (0 <= shiftDist)
            {
                return
                    a != 0
                        ? (ushort)Internals.PackToF16UI(sign, 0x18 - shiftDist, (uint)absA << shiftDist)
                        : (ushort)0;
            }
            else
            {
                shiftDist += 4;
                uint sig =
                    (shiftDist < 0)
                        ? (uint)Primitives.ShortShiftRightJam64(absA, -shiftDist)
                        : (uint)absA << shiftDist;
                return Internals.RoundPackToF16(sign, 0x1C - shiftDist, sig, ref state);
            }
        }

        /// <summary>
        /// Converts a 64-bit unsigned integer, rounding with the state's mode (ui64_to_f16).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary16 bit pattern.
        /// </returns>
        public static ushort FromUI64(ulong a, ref SoftFloatState state)
        {
            int shiftDist = Primitives.CountLeadingZeros64(a) - 53;
            if (0 <= shiftDist)
            {
                return
                    a != 0
                        ? (ushort)Internals.PackToF16UI(false, 0x18 - shiftDist, (uint)a << shiftDist)
                        : (ushort)0;
            }
            else
            {
                shiftDist += 4;
                uint sig =
                    (shiftDist < 0)
                        ? (uint)Primitives.ShortShiftRightJam64(a, -shiftDist)
                        : (uint)a << shiftDist;
                return Internals.RoundPackToF16(false, 0x1C - shiftDist, sig, ref state);
            }
        }
    }
}

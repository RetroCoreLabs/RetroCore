//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/f32_add.c, source/f32_sub.c, source/f32_mul.c, source/f32_div.c,
//   source/f32_sqrt.c, source/f32_mulAdd.c, source/f32_eq.c, source/f32_lt.c,
//   source/f32_le.c, source/f32_eq_signaling.c, source/f32_lt_quiet.c,
//   source/f32_le_quiet.c, source/f32_isSignalingNaN.c, source/f32_to_f16.c,
//   source/f32_to_f64.c,
//   source/f32_to_i32.c, source/f32_to_ui32.c, source/f32_to_i64.c, source/f32_to_ui64.c,
//   source/i32_to_f32.c, source/ui32_to_f32.c, source/i64_to_f32.c, source/ui64_to_f32.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// IEEE 754 binary32 (single precision) operations on raw bit patterns, translated from
    /// Berkeley SoftFloat 3e with the RISC-V specialization.
    /// </summary>
    /// <remarks>
    /// A value is its 32-bit pattern in a <see cref="uint"/>: sign in bit 31, biased exponent in
    /// bits 30 to 23, fraction in bits 22 to 0. No host floating-point type is used anywhere.
    /// Every operation that can round or raise a flag takes the caller's
    /// <see cref="SoftFloatState"/> by reference: it reads the rounding mode from it and ORs the
    /// flags it raises into it. A NaN result is always the canonical NaN 0x7FC00000.
    /// The SoftFloat function each method translates is named in its summary.
    /// </remarks>
    public static class F32
    {
        /// <summary>
        /// Adds two values (f32_add).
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
        public static uint Add(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.SignF32UI(uiA ^ uiB))
            {
                return Internals.SubMagsF32(uiA, uiB, ref state);
            }
            else
            {
                return Internals.AddMagsF32(uiA, uiB, ref state);
            }
        }

        /// <summary>
        /// Subtracts <paramref name="b"/> from <paramref name="a"/> (f32_sub).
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
        public static uint Sub(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.SignF32UI(uiA ^ uiB))
            {
                return Internals.AddMagsF32(uiA, uiB, ref state);
            }
            else
            {
                return Internals.SubMagsF32(uiA, uiB, ref state);
            }
        }

        /// <summary>
        /// Multiplies two values (f32_mul).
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
        public static uint Mul(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            bool signA = Internals.SignF32UI(uiA);
            int expA = Internals.ExpF32UI(uiA);
            uint sigA = Internals.FracF32UI(uiA);
            uint uiB = b;
            bool signB = Internals.SignF32UI(uiB);
            int expB = Internals.ExpF32UI(uiB);
            uint sigB = Internals.FracF32UI(uiB);
            bool signZ = signA ^ signB;
            uint magBits;
            Exp16Sig32 normExpSig;

            if (expA == 0xFF)
            {
                if ((sigA != 0) || ((expB == 0xFF) && (sigB != 0)))
                {
                    goto propagateNaN;
                }

                magBits = (uint)expB | sigB;
                goto infArg;
            }

            if (expB == 0xFF)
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

                normExpSig = Internals.NormSubnormalF32Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF32Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            int expZ = expA + expB - 0x7F;
            sigA = (sigA | 0x00800000) << 7;
            sigB = (sigB | 0x00800000) << 8;
            uint sigZ = (uint)Primitives.ShortShiftRightJam64((ulong)sigA * sigB, 32);
            if (sigZ < 0x40000000)
            {
                --expZ;
                sigZ <<= 1;
            }

            return Internals.RoundPackToF32(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return Specialize.PropagateNaNF32UI(uiA, uiB, ref state);

        infArg:
            if (magBits == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return Specialize.DefaultNaNF32UI;
            }
            else
            {
                return Internals.PackToF32UI(signZ, 0xFF, 0);
            }

        zero:
            return Internals.PackToF32UI(signZ, 0, 0);
        }

        /// <summary>
        /// Divides <paramref name="a"/> by <paramref name="b"/> (f32_div).
        /// </summary>
        /// <remarks>
        /// The quotient starts from the table-driven reciprocal of the divisor
        /// (<see cref="Primitives.ApproxRecip32_1"/>) and, when it lands close to a rounding
        /// boundary, is corrected with the exact remainder. This is SoftFloat's code for builds
        /// without SOFTFLOAT_FAST_DIV64TO32.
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
        public static uint Div(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            bool signA = Internals.SignF32UI(uiA);
            int expA = Internals.ExpF32UI(uiA);
            uint sigA = Internals.FracF32UI(uiA);
            uint uiB = b;
            bool signB = Internals.SignF32UI(uiB);
            int expB = Internals.ExpF32UI(uiB);
            uint sigB = Internals.FracF32UI(uiB);
            bool signZ = signA ^ signB;
            Exp16Sig32 normExpSig;

            if (expA == 0xFF)
            {
                if (sigA != 0)
                {
                    goto propagateNaN;
                }

                if (expB == 0xFF)
                {
                    if (sigB != 0)
                    {
                        goto propagateNaN;
                    }

                    goto invalid;
                }

                goto infinity;
            }

            if (expB == 0xFF)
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

                normExpSig = Internals.NormSubnormalF32Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF32Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = expA - expB + 0x7E;
            sigA |= 0x00800000;
            sigB |= 0x00800000;
            if (sigA < sigB)
            {
                --expZ;
                sigA <<= 8;
            }
            else
            {
                sigA <<= 7;
            }

            sigB <<= 8;
            uint sigZ = (uint)(((ulong)sigA * Primitives.ApproxRecip32_1(sigB)) >> 32);

            sigZ += 2;
            if ((sigZ & 0x3F) < 2)
            {
                sigZ &= ~3u;
                ulong rem = ((ulong)sigA << 31) - (ulong)sigZ * sigB;
                if ((rem & 0x8000000000000000) != 0)
                {
                    sigZ -= 4;
                }
                else
                {
                    if (rem != 0)
                    {
                        sigZ |= 1;
                    }
                }
            }

            return Internals.RoundPackToF32(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return Specialize.PropagateNaNF32UI(uiA, uiB, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return Specialize.DefaultNaNF32UI;

        infinity:
            return Internals.PackToF32UI(signZ, 0xFF, 0);

        zero:
            return Internals.PackToF32UI(signZ, 0, 0);
        }

        /// <summary>
        /// The square root (f32_sqrt). The square root of negative zero is negative zero; of any
        /// other negative value, the canonical NaN with the invalid flag.
        /// </summary>
        /// <remarks>
        /// The root starts from the table-driven reciprocal square root
        /// (<see cref="Primitives.ApproxRecipSqrt32_1"/>) and, close to a rounding boundary, is
        /// corrected with the sign of the exact remainder.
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
        public static uint Sqrt(uint a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool signA = Internals.SignF32UI(uiA);
            int expA = Internals.ExpF32UI(uiA);
            uint sigA = Internals.FracF32UI(uiA);
            Exp16Sig32 normExpSig;

            if (expA == 0xFF)
            {
                if (sigA != 0)
                {
                    return Specialize.PropagateNaNF32UI(uiA, 0, ref state);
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

                normExpSig = Internals.NormSubnormalF32Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = ((expA - 0x7F) >> 1) + 0x7E;
            expA &= 1;
            sigA = (sigA | 0x00800000) << 8;
            uint sigZ = (uint)(((ulong)sigA * Primitives.ApproxRecipSqrt32_1((uint)expA, sigA)) >> 32);
            if (expA != 0)
            {
                sigZ >>= 1;
            }

            sigZ += 2;
            if ((sigZ & 0x3F) < 2)
            {
                uint shiftedSigZ = sigZ >> 2;
                uint negRem = shiftedSigZ * shiftedSigZ;
                sigZ &= ~3u;
                if ((negRem & 0x80000000) != 0)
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

            return Internals.RoundPackToF32(false, expZ, sigZ, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return Specialize.DefaultNaNF32UI;
        }

        /// <summary>
        /// The fused multiply-add: <paramref name="a"/> times <paramref name="b"/> plus
        /// <paramref name="c"/>, rounded once (f32_mulAdd).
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
        public static uint MulAdd(uint a, uint b, uint c, ref SoftFloatState state)
        {
            return Internals.MulAddF32(a, b, c, 0, ref state);
        }

        /// <summary>
        /// Quiet equality (f32_eq): false if either operand is a NaN, raising invalid only for a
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
        public static bool Eq(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF32UI(uiA) || Internals.IsNaNF32UI(uiB))
            {
                if (Specialize.IsSigNaNF32UI(uiA) || Specialize.IsSigNaNF32UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            return (uiA == uiB) || ((uiA | uiB) << 1) == 0;
        }

        /// <summary>
        /// Signaling less-than (f32_lt): false, with the invalid flag, if either operand is any NaN.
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
        public static bool Lt(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF32UI(uiA) || Internals.IsNaNF32UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignF32UI(uiA);
            bool signB = Internals.SignF32UI(uiB);
            return
                (signA != signB)
                    ? signA && (((uiA | uiB) << 1) != 0)
                    : (uiA != uiB) && (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Signaling less-than-or-equal (f32_le): false, with the invalid flag, if either operand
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
        public static bool Le(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF32UI(uiA) || Internals.IsNaNF32UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignF32UI(uiA);
            bool signB = Internals.SignF32UI(uiB);
            return
                (signA != signB)
                    ? signA || ((uiA | uiB) << 1) == 0
                    : (uiA == uiB) || (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Signaling equality (f32_eq_signaling): false, with the invalid flag, if either operand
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
        public static bool EqSignaling(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF32UI(uiA) || Internals.IsNaNF32UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            return (uiA == uiB) || ((uiA | uiB) << 1) == 0;
        }

        /// <summary>
        /// Quiet less-than (f32_lt_quiet): false if either operand is a NaN, raising invalid only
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
        public static bool LtQuiet(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF32UI(uiA) || Internals.IsNaNF32UI(uiB))
            {
                if (Specialize.IsSigNaNF32UI(uiA) || Specialize.IsSigNaNF32UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignF32UI(uiA);
            bool signB = Internals.SignF32UI(uiB);
            return
                (signA != signB)
                    ? signA && (((uiA | uiB) << 1) != 0)
                    : (uiA != uiB) && (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Quiet less-than-or-equal (f32_le_quiet): false if either operand is a NaN, raising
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
        public static bool LeQuiet(uint a, uint b, ref SoftFloatState state)
        {
            uint uiA = a;
            uint uiB = b;
            if (Internals.IsNaNF32UI(uiA) || Internals.IsNaNF32UI(uiB))
            {
                if (Specialize.IsSigNaNF32UI(uiA) || Specialize.IsSigNaNF32UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignF32UI(uiA);
            bool signB = Internals.SignF32UI(uiB);
            return
                (signA != signB)
                    ? signA || ((uiA | uiB) << 1) == 0
                    : (uiA == uiB) || (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Whether a value is a signaling NaN (f32_isSignalingNaN). Raises no flag.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        public static bool IsSignalingNaN(uint a)
        {
            return Specialize.IsSigNaNF32UI(a);
        }

        /// <summary>
        /// Converts to binary64 (f32_to_f64). Exact; a NaN becomes the canonical 64-bit NaN, with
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
        public static ulong ToF64(uint a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint frac = Internals.FracF32UI(uiA);

            if (exp == 0xFF)
            {
                if (frac != 0)
                {
                    Specialize.F32UIToCommonNaN(uiA, out CommonNaN commonNaN, ref state);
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

                Exp16Sig32 normExpSig = Internals.NormSubnormalF32Sig(frac);
                exp = normExpSig.Exp - 1;
                frac = normExpSig.Sig;
            }

            return Internals.PackToF64UI(sign, exp + 0x380, (ulong)frac << 29);
        }

        /// <summary>
        /// Converts to binary16, rounding with the state's mode (f32_to_f16). A NaN becomes the
        /// canonical 16-bit NaN 0x7E00, with the invalid flag if it was signaling.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary16 bit pattern.
        /// </returns>
        public static ushort ToF16(uint a, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint frac = Internals.FracF32UI(uiA);

            if (exp == 0xFF)
            {
                if (frac != 0)
                {
                    Specialize.F32UIToCommonNaN(uiA, out CommonNaN commonNaN, ref state);
                    return (ushort)Specialize.CommonNaNToF16UI(in commonNaN);
                }
                else
                {
                    return (ushort)Internals.PackToF16UI(sign, 0x1F, 0);
                }
            }

            // The top 14 of the 23 fraction bits are kept; the low 9 are jammed into the lowest
            // kept bit, so rounding still sees that something was lost.
            uint frac16 = frac >> 9 | ((frac & 0x1FF) != 0 ? 1u : 0u);
            if (((uint)exp | frac16) == 0)
            {
                return (ushort)Internals.PackToF16UI(sign, 0, 0);
            }

            return Internals.RoundPackToF16(sign, exp - 0x71, frac16 | 0x4000, ref state);
        }

        /// <summary>
        /// Converts to a 32-bit signed integer (f32_to_i32). Out of range or NaN raises invalid
        /// and gives 0x7FFFFFFF for NaN and large positive values, 0x80000000 for large negative
        /// values (the RISC-V results).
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
        public static int ToI32(uint a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint sig = Internals.FracF32UI(uiA);

            // SoftFloat chooses this at compile time from the specialization: for RISC-V
            // i32_fromNaN equals i32_fromPosOverflow, so a NaN is treated as positive.
            if ((exp == 0xFF) && (sig != 0))
            {
                sign = false;
            }

            if (exp != 0)
            {
                sig |= 0x00800000;
            }

            ulong sig64 = (ulong)sig << 32;
            int shiftDist = 0xAA - exp;
            if (0 < shiftDist)
            {
                sig64 = Primitives.ShiftRightJam64(sig64, (uint)shiftDist);
            }

            return Internals.RoundToI32(sign, sig64, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 32-bit unsigned integer (f32_to_ui32). Out of range or NaN raises
        /// invalid and gives 0xFFFFFFFF for NaN and large positive values, 0 for negative values
        /// (the RISC-V results).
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
        public static uint ToUI32(uint a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint sig = Internals.FracF32UI(uiA);

            // SoftFloat chooses this at compile time from the specialization: for RISC-V
            // ui32_fromNaN equals ui32_fromPosOverflow, so a NaN is treated as positive.
            if ((exp == 0xFF) && (sig != 0))
            {
                sign = false;
            }

            if (exp != 0)
            {
                sig |= 0x00800000;
            }

            ulong sig64 = (ulong)sig << 32;
            int shiftDist = 0xAA - exp;
            if (0 < shiftDist)
            {
                sig64 = Primitives.ShiftRightJam64(sig64, (uint)shiftDist);
            }

            return Internals.RoundToUI32(sign, sig64, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 64-bit signed integer (f32_to_i64). Out of range or NaN raises invalid
        /// and gives 0x7FFFFFFFFFFFFFFF for NaN and large positive values, 0x8000000000000000 for
        /// large negative values.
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
        public static long ToI64(uint a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint sig = Internals.FracF32UI(uiA);

            int shiftDist = 0xBE - exp;
            if (shiftDist < 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return
                    (exp == 0xFF) && (sig != 0) ? Specialize.I64FromNaN
                        : sign ? Specialize.I64FromNegOverflow : Specialize.I64FromPosOverflow;
            }

            if (exp != 0)
            {
                sig |= 0x00800000;
            }

            ulong sig64 = (ulong)sig << 40;
            ulong extra = 0;
            if (shiftDist != 0)
            {
                U64Extra sig64Extra = Primitives.ShiftRightJam64Extra(sig64, 0, (uint)shiftDist);
                sig64 = sig64Extra.V;
                extra = sig64Extra.Extra;
            }

            return Internals.RoundToI64(sign, sig64, extra, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 64-bit unsigned integer (f32_to_ui64). Out of range or NaN raises
        /// invalid and gives 0xFFFFFFFFFFFFFFFF for NaN and large positive values, 0 for negative
        /// values.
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
        public static ulong ToUI64(uint a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint uiA = a;
            bool sign = Internals.SignF32UI(uiA);
            int exp = Internals.ExpF32UI(uiA);
            uint sig = Internals.FracF32UI(uiA);

            int shiftDist = 0xBE - exp;
            if (shiftDist < 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return
                    (exp == 0xFF) && (sig != 0) ? Specialize.UI64FromNaN
                        : sign ? Specialize.UI64FromNegOverflow : Specialize.UI64FromPosOverflow;
            }

            if (exp != 0)
            {
                sig |= 0x00800000;
            }

            ulong sig64 = (ulong)sig << 40;
            ulong extra = 0;
            if (shiftDist != 0)
            {
                U64Extra sig64Extra = Primitives.ShiftRightJam64Extra(sig64, 0, (uint)shiftDist);
                sig64 = sig64Extra.V;
                extra = sig64Extra.Extra;
            }

            return Internals.RoundToUI64(sign, sig64, extra, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts a 32-bit signed integer, rounding with the state's mode (i32_to_f32).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary32 bit pattern.
        /// </returns>
        public static uint FromI32(int a, ref SoftFloatState state)
        {
            bool sign = a < 0;
            if ((a & 0x7FFFFFFF) == 0)
            {
                return sign ? Internals.PackToF32UI(true, 0x9E, 0) : 0;
            }

            uint absA = sign ? 0u - (uint)a : (uint)a;
            return Internals.NormRoundPackToF32(sign, 0x9C, absA, ref state);
        }

        /// <summary>
        /// Converts a 32-bit unsigned integer, rounding with the state's mode (ui32_to_f32).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary32 bit pattern.
        /// </returns>
        public static uint FromUI32(uint a, ref SoftFloatState state)
        {
            if (a == 0)
            {
                return 0;
            }

            if ((a & 0x80000000) != 0)
            {
                return Internals.RoundPackToF32(false, 0x9D, a >> 1 | (a & 1), ref state);
            }
            else
            {
                return Internals.NormRoundPackToF32(false, 0x9C, a, ref state);
            }
        }

        /// <summary>
        /// Converts a 64-bit signed integer, rounding with the state's mode (i64_to_f32).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary32 bit pattern.
        /// </returns>
        public static uint FromI64(long a, ref SoftFloatState state)
        {
            bool sign = a < 0;
            ulong absA = sign ? 0UL - (ulong)a : (ulong)a;
            int shiftDist = Primitives.CountLeadingZeros64(absA) - 40;
            if (0 <= shiftDist)
            {
                return
                    a != 0
                        ? Internals.PackToF32UI(sign, 0x95 - shiftDist, (uint)absA << shiftDist)
                        : 0;
            }
            else
            {
                shiftDist += 7;
                uint sig =
                    (shiftDist < 0)
                        ? (uint)Primitives.ShortShiftRightJam64(absA, -shiftDist)
                        : (uint)absA << shiftDist;
                return Internals.RoundPackToF32(sign, 0x9C - shiftDist, sig, ref state);
            }
        }

        /// <summary>
        /// Converts a 64-bit unsigned integer, rounding with the state's mode (ui64_to_f32).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary32 bit pattern.
        /// </returns>
        public static uint FromUI64(ulong a, ref SoftFloatState state)
        {
            int shiftDist = Primitives.CountLeadingZeros64(a) - 40;
            if (0 <= shiftDist)
            {
                return
                    a != 0
                        ? Internals.PackToF32UI(false, 0x95 - shiftDist, (uint)a << shiftDist)
                        : 0;
            }
            else
            {
                shiftDist += 7;
                uint sig =
                    (shiftDist < 0)
                        ? (uint)Primitives.ShortShiftRightJam64(a, -shiftDist)
                        : (uint)a << shiftDist;
                return Internals.RoundPackToF32(false, 0x9C - shiftDist, sig, ref state);
            }
        }
    }
}

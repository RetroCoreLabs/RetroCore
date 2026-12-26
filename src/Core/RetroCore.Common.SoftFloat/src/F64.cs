//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/f64_add.c, source/f64_sub.c, source/f64_mul.c, source/f64_div.c,
//   source/f64_sqrt.c, source/f64_mulAdd.c, source/f64_eq.c, source/f64_lt.c,
//   source/f64_le.c, source/f64_eq_signaling.c, source/f64_lt_quiet.c,
//   source/f64_le_quiet.c, source/f64_isSignalingNaN.c, source/f64_to_f16.c,
//   source/f64_to_f32.c,
//   source/f64_to_i32.c, source/f64_to_ui32.c, source/f64_to_i64.c, source/f64_to_ui64.c,
//   source/i32_to_f64.c, source/ui32_to_f64.c, source/i64_to_f64.c, source/ui64_to_f64.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// IEEE 754 binary64 (double precision) operations on raw bit patterns, translated from
    /// Berkeley SoftFloat 3e with the RISC-V specialization.
    /// </summary>
    /// <remarks>
    /// A value is its 64-bit pattern in a <see cref="ulong"/>: sign in bit 63, biased exponent in
    /// bits 62 to 52, fraction in bits 51 to 0. No host floating-point type is used anywhere; a
    /// host double could not even carry the intermediate values, which are wider than 53 bits.
    /// Every operation that can round or raise a flag takes the caller's
    /// <see cref="SoftFloatState"/> by reference: it reads the rounding mode from it and ORs the
    /// flags it raises into it. A NaN result is always the canonical NaN 0x7FF8000000000000.
    /// The SoftFloat function each method translates is named in its summary.
    /// </remarks>
    public static class F64
    {
        /// <summary>
        /// Adds two values (f64_add).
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
        public static ulong Add(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool signA = Internals.SignF64UI(uiA);
            ulong uiB = b;
            bool signB = Internals.SignF64UI(uiB);
            if (signA == signB)
            {
                return Internals.AddMagsF64(uiA, uiB, signA, ref state);
            }
            else
            {
                return Internals.SubMagsF64(uiA, uiB, signA, ref state);
            }
        }

        /// <summary>
        /// Subtracts <paramref name="b"/> from <paramref name="a"/> (f64_sub).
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
        public static ulong Sub(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool signA = Internals.SignF64UI(uiA);
            ulong uiB = b;
            bool signB = Internals.SignF64UI(uiB);
            if (signA == signB)
            {
                return Internals.SubMagsF64(uiA, uiB, signA, ref state);
            }
            else
            {
                return Internals.AddMagsF64(uiA, uiB, signA, ref state);
            }
        }

        /// <summary>
        /// Multiplies two values (f64_mul). The 106-bit product is formed whole from 64-bit halves.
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
        public static ulong Mul(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool signA = Internals.SignF64UI(uiA);
            int expA = Internals.ExpF64UI(uiA);
            ulong sigA = Internals.FracF64UI(uiA);
            ulong uiB = b;
            bool signB = Internals.SignF64UI(uiB);
            int expB = Internals.ExpF64UI(uiB);
            ulong sigB = Internals.FracF64UI(uiB);
            bool signZ = signA ^ signB;
            ulong magBits;
            Exp16Sig64 normExpSig;

            if (expA == 0x7FF)
            {
                if ((sigA != 0) || ((expB == 0x7FF) && (sigB != 0)))
                {
                    goto propagateNaN;
                }

                magBits = (ulong)(uint)expB | sigB;
                goto infArg;
            }

            if (expB == 0x7FF)
            {
                if (sigB != 0)
                {
                    goto propagateNaN;
                }

                magBits = (ulong)(uint)expA | sigA;
                goto infArg;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF64Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            if (expB == 0)
            {
                if (sigB == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF64Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            int expZ = expA + expB - 0x3FF;
            sigA = (sigA | 0x0010000000000000) << 10;
            sigB = (sigB | 0x0010000000000000) << 11;
            U128 sig128Z = Primitives.Mul64To128(sigA, sigB);
            ulong sigZ = sig128Z.V64 | (sig128Z.V0 != 0 ? 1UL : 0UL);
            if (sigZ < 0x4000000000000000)
            {
                --expZ;
                sigZ <<= 1;
            }

            return Internals.RoundPackToF64(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return Specialize.PropagateNaNF64UI(uiA, uiB, ref state);

        infArg:
            if (magBits == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return Specialize.DefaultNaNF64UI;
            }
            else
            {
                return Internals.PackToF64UI(signZ, 0x7FF, 0);
            }

        zero:
            return Internals.PackToF64UI(signZ, 0, 0);
        }

        /// <summary>
        /// Divides <paramref name="a"/> by <paramref name="b"/> (f64_div).
        /// </summary>
        /// <remarks>
        /// The quotient is built in two 32-bit steps from the table-driven reciprocal of the top
        /// of the divisor (<see cref="Primitives.ApproxRecip32_1"/>), each step correcting with a
        /// partial remainder; close to a rounding boundary the last step is checked against the
        /// exact remainder.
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
        public static ulong Div(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool signA = Internals.SignF64UI(uiA);
            int expA = Internals.ExpF64UI(uiA);
            ulong sigA = Internals.FracF64UI(uiA);
            ulong uiB = b;
            bool signB = Internals.SignF64UI(uiB);
            int expB = Internals.ExpF64UI(uiB);
            ulong sigB = Internals.FracF64UI(uiB);
            bool signZ = signA ^ signB;
            Exp16Sig64 normExpSig;

            if (expA == 0x7FF)
            {
                if (sigA != 0)
                {
                    goto propagateNaN;
                }

                if (expB == 0x7FF)
                {
                    if (sigB != 0)
                    {
                        goto propagateNaN;
                    }

                    goto invalid;
                }

                goto infinity;
            }

            if (expB == 0x7FF)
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
                    if (((ulong)(uint)expA | sigA) == 0)
                    {
                        goto invalid;
                    }

                    state.ExceptionFlags |= ExceptionFlags.Infinite;
                    goto infinity;
                }

                normExpSig = Internals.NormSubnormalF64Sig(sigB);
                expB = normExpSig.Exp;
                sigB = normExpSig.Sig;
            }

            if (expA == 0)
            {
                if (sigA == 0)
                {
                    goto zero;
                }

                normExpSig = Internals.NormSubnormalF64Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = expA - expB + 0x3FE;
            sigA |= 0x0010000000000000;
            sigB |= 0x0010000000000000;
            if (sigA < sigB)
            {
                --expZ;
                sigA <<= 11;
            }
            else
            {
                sigA <<= 10;
            }

            sigB <<= 11;
            uint recip32 = Primitives.ApproxRecip32_1((uint)(sigB >> 32)) - 2;
            uint sig32Z = (uint)(((uint)(sigA >> 32) * (ulong)recip32) >> 32);
            uint doubleTerm = sig32Z << 1;
            ulong rem =
                ((sigA - (ulong)doubleTerm * (uint)(sigB >> 32)) << 28)
                    - (ulong)doubleTerm * ((uint)sigB >> 4);
            uint q = (uint)((((uint)(rem >> 32) * (ulong)recip32) >> 32) + 4);
            ulong sigZ = ((ulong)sig32Z << 32) + ((ulong)q << 4);

            if ((sigZ & 0x1FF) < 4 << 4)
            {
                q &= ~7u;
                sigZ &= ~(ulong)0x7F;
                doubleTerm = q << 1;
                rem =
                    ((rem - (ulong)doubleTerm * (uint)(sigB >> 32)) << 28)
                        - (ulong)doubleTerm * ((uint)sigB >> 4);
                if ((rem & 0x8000000000000000) != 0)
                {
                    sigZ -= 1 << 7;
                }
                else
                {
                    if (rem != 0)
                    {
                        sigZ |= 1;
                    }
                }
            }

            return Internals.RoundPackToF64(signZ, expZ, sigZ, ref state);

        propagateNaN:
            return Specialize.PropagateNaNF64UI(uiA, uiB, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return Specialize.DefaultNaNF64UI;

        infinity:
            return Internals.PackToF64UI(signZ, 0x7FF, 0);

        zero:
            return Internals.PackToF64UI(signZ, 0, 0);
        }

        /// <summary>
        /// The square root (f64_sqrt). The square root of negative zero is negative zero; of any
        /// other negative value, the canonical NaN with the invalid flag.
        /// </summary>
        /// <remarks>
        /// From the table-driven reciprocal square root
        /// (<see cref="Primitives.ApproxRecipSqrt32_1"/>) of the top 32 bits, sig32Z is a lower
        /// bound on the square root of the top of the operand and so on the square root of the
        /// whole operand. One more step adds the next bits from the remainder; close to a rounding
        /// boundary the sign of the exact remainder decides.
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
        public static ulong Sqrt(ulong a, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool signA = Internals.SignF64UI(uiA);
            int expA = Internals.ExpF64UI(uiA);
            ulong sigA = Internals.FracF64UI(uiA);
            Exp16Sig64 normExpSig;

            if (expA == 0x7FF)
            {
                if (sigA != 0)
                {
                    return Specialize.PropagateNaNF64UI(uiA, 0, ref state);
                }

                if (!signA)
                {
                    return a;
                }

                goto invalid;
            }

            if (signA)
            {
                if (((ulong)(uint)expA | sigA) == 0)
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

                normExpSig = Internals.NormSubnormalF64Sig(sigA);
                expA = normExpSig.Exp;
                sigA = normExpSig.Sig;
            }

            int expZ = ((expA - 0x3FF) >> 1) + 0x3FE;
            expA &= 1;
            sigA |= 0x0010000000000000;
            uint sig32A = (uint)(sigA >> 21);
            uint recipSqrt32 = Primitives.ApproxRecipSqrt32_1((uint)expA, sig32A);
            uint sig32Z = (uint)(((ulong)sig32A * recipSqrt32) >> 32);
            if (expA != 0)
            {
                sigA <<= 8;
                sig32Z >>= 1;
            }
            else
            {
                sigA <<= 9;
            }

            ulong rem = sigA - (ulong)sig32Z * sig32Z;
            uint q = (uint)(((uint)(rem >> 2) * (ulong)recipSqrt32) >> 32);
            ulong sigZ = (((ulong)sig32Z << 32) | (1 << 5)) + ((ulong)q << 3);

            if ((sigZ & 0x1FF) < 0x22)
            {
                sigZ &= ~(ulong)0x3F;
                ulong shiftedSigZ = sigZ >> 6;
                rem = (sigA << 52) - shiftedSigZ * shiftedSigZ;
                if ((rem & 0x8000000000000000) != 0)
                {
                    --sigZ;
                }
                else
                {
                    if (rem != 0)
                    {
                        sigZ |= 1;
                    }
                }
            }

            return Internals.RoundPackToF64(false, expZ, sigZ, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return Specialize.DefaultNaNF64UI;
        }

        /// <summary>
        /// The fused multiply-add: <paramref name="a"/> times <paramref name="b"/> plus
        /// <paramref name="c"/>, rounded once (f64_mulAdd).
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
        public static ulong MulAdd(ulong a, ulong b, ulong c, ref SoftFloatState state)
        {
            return Internals.MulAddF64(a, b, c, 0, ref state);
        }

        /// <summary>
        /// Quiet equality (f64_eq): false if either operand is a NaN, raising invalid only for a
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
        public static bool Eq(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            ulong uiB = b;
            if (Internals.IsNaNF64UI(uiA) || Internals.IsNaNF64UI(uiB))
            {
                if (Specialize.IsSigNaNF64UI(uiA) || Specialize.IsSigNaNF64UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            return (uiA == uiB) || ((uiA | uiB) & 0x7FFFFFFFFFFFFFFF) == 0;
        }

        /// <summary>
        /// Signaling less-than (f64_lt): false, with the invalid flag, if either operand is any NaN.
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
        public static bool Lt(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            ulong uiB = b;
            if (Internals.IsNaNF64UI(uiA) || Internals.IsNaNF64UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignF64UI(uiA);
            bool signB = Internals.SignF64UI(uiB);
            return
                (signA != signB)
                    ? signA && (((uiA | uiB) & 0x7FFFFFFFFFFFFFFF) != 0)
                    : (uiA != uiB) && (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Signaling less-than-or-equal (f64_le): false, with the invalid flag, if either operand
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
        public static bool Le(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            ulong uiB = b;
            if (Internals.IsNaNF64UI(uiA) || Internals.IsNaNF64UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            bool signA = Internals.SignF64UI(uiA);
            bool signB = Internals.SignF64UI(uiB);
            return
                (signA != signB)
                    ? signA || ((uiA | uiB) & 0x7FFFFFFFFFFFFFFF) == 0
                    : (uiA == uiB) || (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Signaling equality (f64_eq_signaling): false, with the invalid flag, if either operand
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
        public static bool EqSignaling(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            ulong uiB = b;
            if (Internals.IsNaNF64UI(uiA) || Internals.IsNaNF64UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                return false;
            }

            return (uiA == uiB) || ((uiA | uiB) & 0x7FFFFFFFFFFFFFFF) == 0;
        }

        /// <summary>
        /// Quiet less-than (f64_lt_quiet): false if either operand is a NaN, raising invalid only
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
        public static bool LtQuiet(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            ulong uiB = b;
            if (Internals.IsNaNF64UI(uiA) || Internals.IsNaNF64UI(uiB))
            {
                if (Specialize.IsSigNaNF64UI(uiA) || Specialize.IsSigNaNF64UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignF64UI(uiA);
            bool signB = Internals.SignF64UI(uiB);
            return
                (signA != signB)
                    ? signA && (((uiA | uiB) & 0x7FFFFFFFFFFFFFFF) != 0)
                    : (uiA != uiB) && (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Quiet less-than-or-equal (f64_le_quiet): false if either operand is a NaN, raising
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
        public static bool LeQuiet(ulong a, ulong b, ref SoftFloatState state)
        {
            ulong uiA = a;
            ulong uiB = b;
            if (Internals.IsNaNF64UI(uiA) || Internals.IsNaNF64UI(uiB))
            {
                if (Specialize.IsSigNaNF64UI(uiA) || Specialize.IsSigNaNF64UI(uiB))
                {
                    state.ExceptionFlags |= ExceptionFlags.Invalid;
                }

                return false;
            }

            bool signA = Internals.SignF64UI(uiA);
            bool signB = Internals.SignF64UI(uiB);
            return
                (signA != signB)
                    ? signA || ((uiA | uiB) & 0x7FFFFFFFFFFFFFFF) == 0
                    : (uiA == uiB) || (signA ^ (uiA < uiB));
        }

        /// <summary>
        /// Whether a value is a signaling NaN (f64_isSignalingNaN). Raises no flag.
        /// </summary>
        /// <param name="a">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        public static bool IsSignalingNaN(ulong a)
        {
            return Specialize.IsSigNaNF64UI(a);
        }

        /// <summary>
        /// Converts to binary32, rounding with the state's mode (f64_to_f32). A NaN becomes the
        /// canonical 32-bit NaN, with the invalid flag if it was signaling.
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
        public static uint ToF32(ulong a, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong frac = Internals.FracF64UI(uiA);

            if (exp == 0x7FF)
            {
                if (frac != 0)
                {
                    Specialize.F64UIToCommonNaN(uiA, out CommonNaN commonNaN, ref state);
                    return Specialize.CommonNaNToF32UI(in commonNaN);
                }
                else
                {
                    return Internals.PackToF32UI(sign, 0xFF, 0);
                }
            }

            uint frac32 = (uint)Primitives.ShortShiftRightJam64(frac, 22);
            if (((uint)exp | frac32) == 0)
            {
                return Internals.PackToF32UI(sign, 0, 0);
            }

            return Internals.RoundPackToF32(sign, exp - 0x381, frac32 | 0x40000000, ref state);
        }

        /// <summary>
        /// Converts to binary16, rounding with the state's mode (f64_to_f16). A NaN becomes the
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
        public static ushort ToF16(ulong a, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong frac = Internals.FracF64UI(uiA);

            if (exp == 0x7FF)
            {
                if (frac != 0)
                {
                    Specialize.F64UIToCommonNaN(uiA, out CommonNaN commonNaN, ref state);
                    return (ushort)Specialize.CommonNaNToF16UI(in commonNaN);
                }
                else
                {
                    return (ushort)Internals.PackToF16UI(sign, 0x1F, 0);
                }
            }

            // The top 14 of the 52 fraction bits, the rest jammed into the lowest of them.
            uint frac16 = (uint)Primitives.ShortShiftRightJam64(frac, 38);
            if (((uint)exp | frac16) == 0)
            {
                return (ushort)Internals.PackToF16UI(sign, 0, 0);
            }

            return Internals.RoundPackToF16(sign, exp - 0x3F1, frac16 | 0x4000, ref state);
        }

        /// <summary>
        /// Converts to a 32-bit signed integer (f64_to_i32). Out of range or NaN raises invalid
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
        public static int ToI32(ulong a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong sig = Internals.FracF64UI(uiA);

            // SoftFloat chooses this at compile time from the specialization: for RISC-V
            // i32_fromNaN equals i32_fromPosOverflow, so a NaN is treated as positive.
            if ((exp == 0x7FF) && (sig != 0))
            {
                sign = false;
            }

            if (exp != 0)
            {
                sig |= 0x0010000000000000;
            }

            int shiftDist = 0x427 - exp;
            if (0 < shiftDist)
            {
                sig = Primitives.ShiftRightJam64(sig, (uint)shiftDist);
            }

            return Internals.RoundToI32(sign, sig, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 32-bit unsigned integer (f64_to_ui32). Out of range or NaN raises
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
        public static uint ToUI32(ulong a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong sig = Internals.FracF64UI(uiA);

            // SoftFloat chooses this at compile time from the specialization: for RISC-V
            // ui32_fromNaN equals ui32_fromPosOverflow, so a NaN is treated as positive.
            if ((exp == 0x7FF) && (sig != 0))
            {
                sign = false;
            }

            if (exp != 0)
            {
                sig |= 0x0010000000000000;
            }

            int shiftDist = 0x427 - exp;
            if (0 < shiftDist)
            {
                sig = Primitives.ShiftRightJam64(sig, (uint)shiftDist);
            }

            return Internals.RoundToUI32(sign, sig, roundingMode, exact, ref state);
        }

        /// <summary>
        /// Converts to a 64-bit signed integer (f64_to_i64). Out of range or NaN raises invalid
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
        public static long ToI64(ulong a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong sig = Internals.FracF64UI(uiA);
            U64Extra sigExtra;

            if (exp != 0)
            {
                sig |= 0x0010000000000000;
            }

            int shiftDist = 0x433 - exp;
            if (shiftDist <= 0)
            {
                if (shiftDist < -11)
                {
                    goto invalid;
                }

                sigExtra.V = sig << -shiftDist;
                sigExtra.Extra = 0;
            }
            else
            {
                sigExtra = Primitives.ShiftRightJam64Extra(sig, 0, (uint)shiftDist);
            }

            return Internals.RoundToI64(sign, sigExtra.V, sigExtra.Extra, roundingMode, exact, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return
                (exp == 0x7FF) && (Internals.FracF64UI(uiA) != 0) ? Specialize.I64FromNaN
                    : sign ? Specialize.I64FromNegOverflow : Specialize.I64FromPosOverflow;
        }

        /// <summary>
        /// Converts to a 64-bit unsigned integer (f64_to_ui64). Out of range or NaN raises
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
        public static ulong ToUI64(ulong a, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            ulong uiA = a;
            bool sign = Internals.SignF64UI(uiA);
            int exp = Internals.ExpF64UI(uiA);
            ulong sig = Internals.FracF64UI(uiA);
            U64Extra sigExtra;

            if (exp != 0)
            {
                sig |= 0x0010000000000000;
            }

            int shiftDist = 0x433 - exp;
            if (shiftDist <= 0)
            {
                if (shiftDist < -11)
                {
                    goto invalid;
                }

                sigExtra.V = sig << -shiftDist;
                sigExtra.Extra = 0;
            }
            else
            {
                sigExtra = Primitives.ShiftRightJam64Extra(sig, 0, (uint)shiftDist);
            }

            return Internals.RoundToUI64(sign, sigExtra.V, sigExtra.Extra, roundingMode, exact, ref state);

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return
                (exp == 0x7FF) && (Internals.FracF64UI(uiA) != 0) ? Specialize.UI64FromNaN
                    : sign ? Specialize.UI64FromNegOverflow : Specialize.UI64FromPosOverflow;
        }

        /// <summary>
        /// Converts a 32-bit signed integer (i32_to_f64). Always exact, so it needs no rounding
        /// mode and raises no flag.
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <returns>
        /// The binary64 bit pattern.
        /// </returns>
        public static ulong FromI32(int a)
        {
            ulong uiZ;
            if (a == 0)
            {
                uiZ = 0;
            }
            else
            {
                bool sign = a < 0;
                uint absA = sign ? 0u - (uint)a : (uint)a;
                int shiftDist = Primitives.CountLeadingZeros32(absA) + 21;
                uiZ = Internals.PackToF64UI(sign, 0x432 - shiftDist, (ulong)absA << shiftDist);
            }

            return uiZ;
        }

        /// <summary>
        /// Converts a 32-bit unsigned integer (ui32_to_f64). Always exact, so it needs no
        /// rounding mode and raises no flag.
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <returns>
        /// The binary64 bit pattern.
        /// </returns>
        public static ulong FromUI32(uint a)
        {
            ulong uiZ;
            if (a == 0)
            {
                uiZ = 0;
            }
            else
            {
                int shiftDist = Primitives.CountLeadingZeros32(a) + 21;
                uiZ = Internals.PackToF64UI(false, 0x432 - shiftDist, (ulong)a << shiftDist);
            }

            return uiZ;
        }

        /// <summary>
        /// Converts a 64-bit signed integer, rounding with the state's mode (i64_to_f64).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary64 bit pattern.
        /// </returns>
        public static ulong FromI64(long a, ref SoftFloatState state)
        {
            bool sign = a < 0;
            if ((a & 0x7FFFFFFFFFFFFFFF) == 0)
            {
                return sign ? Internals.PackToF64UI(true, 0x43E, 0) : 0;
            }

            ulong absA = sign ? 0UL - (ulong)a : (ulong)a;
            return Internals.NormRoundPackToF64(sign, 0x43C, absA, ref state);
        }

        /// <summary>
        /// Converts a 64-bit unsigned integer, rounding with the state's mode (ui64_to_f64).
        /// </summary>
        /// <param name="a">
        /// The integer.
        /// </param>
        /// <param name="state">
        /// The rounding mode, and the flags to raise.
        /// </param>
        /// <returns>
        /// The binary64 bit pattern.
        /// </returns>
        public static ulong FromUI64(ulong a, ref SoftFloatState state)
        {
            if (a == 0)
            {
                return 0;
            }

            if ((a & 0x8000000000000000) != 0)
            {
                return Internals.RoundPackToF64(false, 0x43D, Primitives.ShortShiftRightJam64(a, 1), ref state);
            }
            else
            {
                return Internals.NormRoundPackToF64(false, 0x43C, a, ref state);
            }
        }
    }
}

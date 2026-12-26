//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/include/internals.h, source/s_roundToI32.c, source/s_roundToUI32.c,
//   source/s_roundToI64.c, source/s_roundToUI64.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//
// Widths: SoftFloat's int_fast8_t, int_fast16_t and int_fast32_t are int here, its
// uint_fast16_t and uint_fast32_t are uint and its uint_fast64_t is ulong. SoftFloat is written
// to give the same results whatever width the "fast" types have, as long as it is at least the
// named one. (In the x86-64 GCC build the vectors come from, uint_fast16_t and uint_fast32_t are
// 64 bits wide and int_fast8_t is 8 bits; the few places where that could matter say so.)
//

using System.Runtime.CompilerServices;

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The field macros of internals.h, and the rounding of a fixed-point value to an integer
    /// that every conversion to an integer ends in.
    /// </summary>
    internal static partial class Internals
    {
        /// <summary>
        /// softfloat_mulAdd_subC: the fused multiply-add negates the addend.
        /// </summary>
        internal const byte MulAddSubC = 1;

        /// <summary>
        /// softfloat_mulAdd_subProd: the fused multiply-add negates the product.
        /// </summary>
        internal const byte MulAddSubProd = 2;

        /// <summary>
        /// signF16UI: the sign bit of a 16-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True when negative.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool SignF16UI(uint a) => ((ushort)a >> 15) != 0;

        /// <summary>
        /// expF16UI: the biased exponent field of a 16-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// The exponent field, 0 to 0x1F.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ExpF16UI(uint a) => (int)((a >> 10) & 0x1F);

        /// <summary>
        /// fracF16UI: the fraction field of a 16-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// The 10 fraction bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint FracF16UI(uint a) => a & 0x03FF;

        /// <summary>
        /// packToF16UI: puts sign, exponent and significand together, by addition (see
        /// <see cref="PackToF32UI"/>). SoftFloat casts the sign and the exponent to 16 bits
        /// before shifting them; the result is cut to 16 bits only where it becomes a float16_t.
        /// </summary>
        /// <param name="sign">
        /// The sign.
        /// </param>
        /// <param name="exp">
        /// The exponent.
        /// </param>
        /// <param name="sig">
        /// The significand.
        /// </param>
        /// <returns>
        /// The bit pattern.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PackToF16UI(bool sign, int exp, uint sig)
        {
            return ((sign ? 1u : 0u) << 15) + ((uint)(ushort)exp << 10) + sig;
        }

        /// <summary>
        /// isNaNF16UI: true when a 16-bit pattern is a NaN.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True for a NaN of either kind.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaNF16UI(uint a) => ((~a & 0x7C00) == 0) && ((a & 0x03FF) != 0);

        /// <summary>
        /// signF32UI: the sign bit of a 32-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True when negative.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool SignF32UI(uint a) => (a >> 31) != 0;

        /// <summary>
        /// expF32UI: the biased exponent field of a 32-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// The exponent field, 0 to 0xFF.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ExpF32UI(uint a) => (int)((a >> 23) & 0xFF);

        /// <summary>
        /// fracF32UI: the fraction field of a 32-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// The 23 fraction bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint FracF32UI(uint a) => a & 0x007FFFFF;

        /// <summary>
        /// packToF32UI: puts sign, exponent and significand together. The parts are added, not
        /// ORed, so a significand that carried into bit 23 raises the exponent, as SoftFloat
        /// relies on.
        /// </summary>
        /// <param name="sign">
        /// The sign.
        /// </param>
        /// <param name="exp">
        /// The exponent.
        /// </param>
        /// <param name="sig">
        /// The significand.
        /// </param>
        /// <returns>
        /// The bit pattern.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PackToF32UI(bool sign, int exp, uint sig)
        {
            return ((sign ? 1u : 0u) << 31) + ((uint)exp << 23) + sig;
        }

        /// <summary>
        /// isNaNF32UI: true when a 32-bit pattern is a NaN.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True for a NaN of either kind.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaNF32UI(uint a) => ((~a & 0x7F800000) == 0) && ((a & 0x007FFFFF) != 0);

        /// <summary>
        /// signF64UI: the sign bit of a 64-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True when negative.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool SignF64UI(ulong a) => (a >> 63) != 0;

        /// <summary>
        /// expF64UI: the biased exponent field of a 64-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// The exponent field, 0 to 0x7FF.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ExpF64UI(ulong a) => (int)((a >> 52) & 0x7FF);

        /// <summary>
        /// fracF64UI: the fraction field of a 64-bit pattern.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// The 52 fraction bits.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong FracF64UI(ulong a) => a & 0x000FFFFFFFFFFFFF;

        /// <summary>
        /// packToF64UI: puts sign, exponent and significand together, by addition (see
        /// <see cref="PackToF32UI"/>).
        /// </summary>
        /// <param name="sign">
        /// The sign.
        /// </param>
        /// <param name="exp">
        /// The exponent.
        /// </param>
        /// <param name="sig">
        /// The significand.
        /// </param>
        /// <returns>
        /// The bit pattern.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong PackToF64UI(bool sign, int exp, ulong sig)
        {
            return ((sign ? 1UL : 0UL) << 63) + ((ulong)exp << 52) + sig;
        }

        /// <summary>
        /// isNaNF64UI: true when a 64-bit pattern is a NaN.
        /// </summary>
        /// <param name="a">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True for a NaN of either kind.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaNF64UI(ulong a) => ((~a & 0x7FF0000000000000) == 0) && ((a & 0x000FFFFFFFFFFFFF) != 0);

        /// <summary>
        /// Rounds a fixed-point value with 12 fraction bits to a 32-bit signed integer
        /// (softfloat_roundToI32), raising invalid if it does not fit and, when
        /// <paramref name="exact"/> is set, inexact if fraction bits were lost.
        /// </summary>
        /// <param name="sign">
        /// The sign of the value.
        /// </param>
        /// <param name="sig">
        /// The magnitude, with 12 fraction bits.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        internal static int RoundToI32(bool sign, ulong sig, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            return RoundToI32(sign, sig, roundingMode, exact, Specialize.I32FromNegOverflow, Specialize.I32FromPosOverflow, ref state);
        }

        /// <summary>
        /// softfloat_roundToI32 with the invalid results given by the caller, so that one
        /// translation serves both specializations: the RISC-V one (<see cref="Specialize"/>) and
        /// the 8086 one (<see cref="Specialize8086"/>), whose i32_fromNegOverflow and
        /// i32_fromPosOverflow differ.
        /// </summary>
        /// <param name="sign">
        /// The sign of the value.
        /// </param>
        /// <param name="sig">
        /// The magnitude, with 12 fraction bits.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="fromNegOverflow">
        /// The result for a negative value that does not fit (i32_fromNegOverflow).
        /// </param>
        /// <param name="fromPosOverflow">
        /// The result for a positive value that does not fit (i32_fromPosOverflow).
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        internal static int RoundToI32(bool sign, ulong sig, RoundingMode roundingMode, bool exact, int fromNegOverflow, int fromPosOverflow, ref SoftFloatState state)
        {
            uint roundIncrement = 0x800;
            if ((roundingMode != RoundingMode.NearMaxMag) && (roundingMode != RoundingMode.NearEven))
            {
                roundIncrement = 0;
                // SoftFloat also takes round_odd here when built with it; no RISC-V mode is odd.
                if (sign ? (roundingMode == RoundingMode.Min) : (roundingMode == RoundingMode.Max))
                {
                    roundIncrement = 0xFFF;
                }
            }

            uint roundBits = (uint)(sig & 0xFFF);
            sig += roundIncrement;
            if ((sig & 0xFFFFF00000000000) != 0)
            {
                goto invalid;
            }

            uint sig32 = (uint)(sig >> 12);
            if ((roundBits == 0x800) && (roundingMode == RoundingMode.NearEven))
            {
                sig32 &= ~1u;
            }

            uint ui = sign ? 0u - sig32 : sig32;
            int z = (int)ui;
            if ((z != 0) && ((z < 0) ^ sign))
            {
                goto invalid;
            }

            if (roundBits != 0)
            {
                if (exact)
                {
                    state.ExceptionFlags |= ExceptionFlags.Inexact;
                }
            }

            return z;

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return sign ? fromNegOverflow : fromPosOverflow;
        }

        /// <summary>
        /// Rounds a fixed-point value with 12 fraction bits to a 32-bit unsigned integer
        /// (softfloat_roundToUI32), raising invalid if it does not fit and, when
        /// <paramref name="exact"/> is set, inexact if fraction bits were lost.
        /// </summary>
        /// <param name="sign">
        /// The sign of the value.
        /// </param>
        /// <param name="sig">
        /// The magnitude, with 12 fraction bits.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        internal static uint RoundToUI32(bool sign, ulong sig, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            uint roundIncrement = 0x800;
            if ((roundingMode != RoundingMode.NearMaxMag) && (roundingMode != RoundingMode.NearEven))
            {
                roundIncrement = 0;
                if (sign)
                {
                    if (sig == 0)
                    {
                        return 0;
                    }

                    // SoftFloat also goes to invalid for round_odd; no RISC-V mode is odd.
                    if (roundingMode == RoundingMode.Min)
                    {
                        goto invalid;
                    }
                }
                else
                {
                    if (roundingMode == RoundingMode.Max)
                    {
                        roundIncrement = 0xFFF;
                    }
                }
            }

            uint roundBits = (uint)(sig & 0xFFF);
            sig += roundIncrement;
            if ((sig & 0xFFFFF00000000000) != 0)
            {
                goto invalid;
            }

            uint z = (uint)(sig >> 12);
            if ((roundBits == 0x800) && (roundingMode == RoundingMode.NearEven))
            {
                z &= ~1u;
            }

            if (sign && (z != 0))
            {
                goto invalid;
            }

            if (roundBits != 0)
            {
                if (exact)
                {
                    state.ExceptionFlags |= ExceptionFlags.Inexact;
                }
            }

            return z;

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return sign ? Specialize.UI32FromNegOverflow : Specialize.UI32FromPosOverflow;
        }

        /// <summary>
        /// Rounds a 64-bit integer part plus 64 bits of fraction (<paramref name="sigExtra"/>, as
        /// <see cref="Primitives.ShiftRightJam64Extra"/> makes it) to a 64-bit signed integer
        /// (softfloat_roundToI64), raising invalid if it does not fit and, when
        /// <paramref name="exact"/> is set, inexact if the fraction was not zero.
        /// </summary>
        /// <param name="sign">
        /// The sign of the value.
        /// </param>
        /// <param name="sig">
        /// The integer part of the magnitude.
        /// </param>
        /// <param name="sigExtra">
        /// The fraction part of the magnitude.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        internal static long RoundToI64(bool sign, ulong sig, ulong sigExtra, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            return RoundToI64(sign, sig, sigExtra, roundingMode, exact, Specialize.I64FromNegOverflow, Specialize.I64FromPosOverflow, ref state);
        }

        /// <summary>
        /// softfloat_roundToI64 with the invalid results given by the caller, so that one
        /// translation serves both specializations: the RISC-V one (<see cref="Specialize"/>) and
        /// the 8086 one (<see cref="Specialize8086"/>), whose i64_fromNegOverflow and
        /// i64_fromPosOverflow differ.
        /// </summary>
        /// <param name="sign">
        /// The sign of the value.
        /// </param>
        /// <param name="sig">
        /// The integer part of the magnitude.
        /// </param>
        /// <param name="sigExtra">
        /// The fraction part of the magnitude.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="fromNegOverflow">
        /// The result for a negative value that does not fit (i64_fromNegOverflow).
        /// </param>
        /// <param name="fromPosOverflow">
        /// The result for a positive value that does not fit (i64_fromPosOverflow).
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        internal static long RoundToI64(bool sign, ulong sig, ulong sigExtra, RoundingMode roundingMode, bool exact, long fromNegOverflow, long fromPosOverflow, ref SoftFloatState state)
        {
            // SoftFloat jumps into the increment block from the nearest-mode test; C# cannot
            // jump into a block, so the two ways in are folded into one condition. The steps
            // and their order are the same.
            bool increment;
            if ((roundingMode == RoundingMode.NearMaxMag) || (roundingMode == RoundingMode.NearEven))
            {
                increment = 0x8000000000000000 <= sigExtra;
            }
            else
            {
                // SoftFloat also takes round_odd for a negative value; no RISC-V mode is odd.
                increment =
                    (sigExtra != 0)
                        && (sign ? (roundingMode == RoundingMode.Min) : (roundingMode == RoundingMode.Max));
            }

            if (increment)
            {
                ++sig;
                if (sig == 0)
                {
                    goto invalid;
                }

                if ((sigExtra == 0x8000000000000000) && (roundingMode == RoundingMode.NearEven))
                {
                    sig &= ~1UL;
                }
            }

            ulong ui = sign ? 0UL - sig : sig;
            long z = (long)ui;
            if ((z != 0) && ((z < 0) ^ sign))
            {
                goto invalid;
            }

            if (sigExtra != 0)
            {
                if (exact)
                {
                    state.ExceptionFlags |= ExceptionFlags.Inexact;
                }
            }

            return z;

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return sign ? fromNegOverflow : fromPosOverflow;
        }

        /// <summary>
        /// Rounds a 64-bit integer part plus 64 bits of fraction to a 64-bit unsigned integer
        /// (softfloat_roundToUI64), raising invalid if it does not fit and, when
        /// <paramref name="exact"/> is set, inexact if the fraction was not zero.
        /// </summary>
        /// <param name="sign">
        /// The sign of the value.
        /// </param>
        /// <param name="sig">
        /// The integer part of the magnitude.
        /// </param>
        /// <param name="sigExtra">
        /// The fraction part of the magnitude.
        /// </param>
        /// <param name="roundingMode">
        /// The rounding mode.
        /// </param>
        /// <param name="exact">
        /// Whether to raise the inexact flag.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The integer.
        /// </returns>
        internal static ulong RoundToUI64(bool sign, ulong sig, ulong sigExtra, RoundingMode roundingMode, bool exact, ref SoftFloatState state)
        {
            // As in RoundToI64, SoftFloat's jump into the increment block becomes a condition.
            bool increment = false;
            if ((roundingMode == RoundingMode.NearMaxMag) || (roundingMode == RoundingMode.NearEven))
            {
                if (0x8000000000000000 <= sigExtra)
                {
                    increment = true;
                }
            }
            else
            {
                if (sign)
                {
                    if ((sig | sigExtra) == 0)
                    {
                        return 0;
                    }

                    // SoftFloat also goes to invalid for round_odd; no RISC-V mode is odd.
                    if (roundingMode == RoundingMode.Min)
                    {
                        goto invalid;
                    }
                }
                else
                {
                    if ((roundingMode == RoundingMode.Max) && (sigExtra != 0))
                    {
                        increment = true;
                    }
                }
            }

            if (increment)
            {
                ++sig;
                if (sig == 0)
                {
                    goto invalid;
                }

                if ((sigExtra == 0x8000000000000000) && (roundingMode == RoundingMode.NearEven))
                {
                    sig &= ~1UL;
                }
            }

            if (sign && (sig != 0))
            {
                goto invalid;
            }

            if (sigExtra != 0)
            {
                if (exact)
                {
                    state.ExceptionFlags |= ExceptionFlags.Inexact;
                }
            }

            return sig;

        invalid:
            state.ExceptionFlags |= ExceptionFlags.Invalid;
            return sign ? Specialize.UI64FromNegOverflow : Specialize.UI64FromPosOverflow;
        }
    }

    /// <summary>
    /// An exponent and a 16-bit significand (SoftFloat's struct exp8_sig16).
    /// </summary>
    internal struct Exp8Sig16
    {
        /// <summary>
        /// The exponent.
        /// </summary>
        public int Exp;

        /// <summary>
        /// The significand.
        /// </summary>
        public uint Sig;
    }

    /// <summary>
    /// An exponent and a 32-bit significand (SoftFloat's struct exp16_sig32).
    /// </summary>
    internal struct Exp16Sig32
    {
        /// <summary>
        /// The exponent.
        /// </summary>
        public int Exp;

        /// <summary>
        /// The significand.
        /// </summary>
        public uint Sig;
    }

    /// <summary>
    /// An exponent and a 64-bit significand (SoftFloat's struct exp16_sig64).
    /// </summary>
    internal struct Exp16Sig64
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

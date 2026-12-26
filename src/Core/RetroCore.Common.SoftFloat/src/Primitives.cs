//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/include/primitiveTypes.h, source/include/primitives.h,
//   source/s_shortShiftRightJam64.c, source/s_shiftRightJam32.c, source/s_shiftRightJam64.c,
//   source/s_countLeadingZeros16.c, source/s_countLeadingZeros32.c,
//   source/s_countLeadingZeros64.c,
//   source/s_shortShiftLeft128.c, source/s_shortShiftRightJam128.c,
//   source/s_shiftRightJam64Extra.c, source/s_shortShiftRightJam64Extra.c,
//   source/s_shiftRightJam128.c, source/s_le128.c, source/s_lt128.c,
//   source/s_mul64ByShifted32To128.c,
//   source/s_add128.c, source/s_sub128.c, source/s_mul64To128.c,
//   source/s_approxRecip_1Ks.c, source/s_approxRecip32_1.c,
//   source/s_approxRecipSqrt_1Ks.c, source/s_approxRecipSqrt32_1.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//
// The SoftFloat build these files follow is the one build/Linux-x86_64-GCC makes with
// SOFTFLOAT_FAST_INT64 defined and SOFTFLOAT_FAST_DIV64TO32 not defined, so the 64-bit
// helpers are used and softfloat_approxRecip32_1 is the table-driven function, not a host
// 64-by-32 division. src/eng/scripts/riscv/build-guests.sh builds the TestFloat generator the
// same way.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The integer helpers SoftFloat builds its operations from: shifts that "jam" lost bits
    /// into the lowest bit, leading-zero counts, 128-bit add, subtract and multiply made from
    /// 64-bit halves, and the reciprocal approximations with their tables.
    /// </summary>
    internal static class Primitives
    {
        /// <summary>
        /// Gets the first table of softfloat_approxRecip32_1 (softfloat_approxRecip_1k0s).
        /// </summary>
        internal static ReadOnlySpan<ushort> ApproxRecip1k0s => new ushort[]
        {
            0xFFC4, 0xF0BE, 0xE363, 0xD76F, 0xCCAD, 0xC2F0, 0xBA16, 0xB201,
            0xAA97, 0xA3C6, 0x9D7A, 0x97A6, 0x923C, 0x8D32, 0x887E, 0x8417,
        };

        /// <summary>
        /// Gets the second table of softfloat_approxRecip32_1 (softfloat_approxRecip_1k1s).
        /// </summary>
        internal static ReadOnlySpan<ushort> ApproxRecip1k1s => new ushort[]
        {
            0xF0F1, 0xD62C, 0xBFA1, 0xAC77, 0x9C0A, 0x8DDB, 0x8185, 0x76BA,
            0x6D3B, 0x64D4, 0x5D5C, 0x56B1, 0x50B6, 0x4B55, 0x4679, 0x4211,
        };

        /// <summary>
        /// Gets the first table of softfloat_approxRecipSqrt32_1 (softfloat_approxRecipSqrt_1k0s).
        /// </summary>
        internal static ReadOnlySpan<ushort> ApproxRecipSqrt1k0s => new ushort[]
        {
            0xB4C9, 0xFFAB, 0xAA7D, 0xF11C, 0xA1C5, 0xE4C7, 0x9A43, 0xDA29,
            0x93B5, 0xD0E5, 0x8DED, 0xC8B7, 0x88C6, 0xC16D, 0x8424, 0xBAE1,
        };

        /// <summary>
        /// Gets the second table of softfloat_approxRecipSqrt32_1 (softfloat_approxRecipSqrt_1k1s).
        /// </summary>
        internal static ReadOnlySpan<ushort> ApproxRecipSqrt1k1s => new ushort[]
        {
            0xA5A5, 0xEA42, 0x8C21, 0xC62D, 0x788F, 0xAA7F, 0x6928, 0x94B6,
            0x5CC7, 0x8335, 0x52A6, 0x74E2, 0x4A3E, 0x68FE, 0x432B, 0x5EFD,
        };

        /// <summary>
        /// Shifts <paramref name="a"/> right by <paramref name="dist"/>, which must be in the range
        /// 1 to 63. If any nonzero bits are shifted off, they are "jammed" into the least
        /// significant bit of the shifted value by setting that bit to 1
        /// (softfloat_shortShiftRightJam64).
        /// </summary>
        /// <param name="a">
        /// The value to shift.
        /// </param>
        /// <param name="dist">
        /// The shift distance, 1 to 63.
        /// </param>
        /// <returns>
        /// The shifted and jammed value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong ShortShiftRightJam64(ulong a, int dist)
        {
            return a >> dist | ((a & ((1UL << dist) - 1)) != 0 ? 1UL : 0UL);
        }

        /// <summary>
        /// Shifts <paramref name="a"/> right by <paramref name="dist"/>, which must not be zero,
        /// jamming any nonzero bits shifted off into the least significant bit
        /// (softfloat_shiftRightJam32). The distance can be arbitrarily large: past 32 the result
        /// is 0 or 1, depending on whether <paramref name="a"/> is zero.
        /// </summary>
        /// <param name="a">
        /// The value to shift.
        /// </param>
        /// <param name="dist">
        /// The shift distance, not zero.
        /// </param>
        /// <returns>
        /// The shifted and jammed value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint ShiftRightJam32(uint a, uint dist)
        {
            return
                (dist < 31)
                    ? a >> (int)dist | ((a << (-(int)dist & 31)) != 0 ? 1u : 0u)
                    : (a != 0 ? 1u : 0u);
        }

        /// <summary>
        /// Shifts <paramref name="a"/> right by <paramref name="dist"/>, which must not be zero,
        /// jamming any nonzero bits shifted off into the least significant bit
        /// (softfloat_shiftRightJam64). The distance can be arbitrarily large: past 64 the result
        /// is 0 or 1, depending on whether <paramref name="a"/> is zero.
        /// </summary>
        /// <param name="a">
        /// The value to shift.
        /// </param>
        /// <param name="dist">
        /// The shift distance, not zero.
        /// </param>
        /// <returns>
        /// The shifted and jammed value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong ShiftRightJam64(ulong a, uint dist)
        {
            return
                (dist < 63)
                    ? a >> (int)dist | ((a << (-(int)dist & 63)) != 0 ? 1UL : 0UL)
                    : (a != 0 ? 1UL : 0UL);
        }

        /// <summary>
        /// Returns the number of leading 0 bits before the most significant 1 bit of
        /// <paramref name="a"/>, or 16 if <paramref name="a"/> is zero
        /// (softfloat_countLeadingZeros16).
        /// </summary>
        /// <remarks>
        /// SoftFloat counts with a 256-entry table; the processor's count instruction on the
        /// value widened to 32 bits, less the 16 zero bits the widening adds, gives the same
        /// exact integer.
        /// </remarks>
        /// <param name="a">
        /// The value to count in.
        /// </param>
        /// <returns>
        /// The count, 0 to 16.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CountLeadingZeros16(ushort a)
        {
            return BitOperations.LeadingZeroCount((uint)a) - 16;
        }

        /// <summary>
        /// Returns the number of leading 0 bits before the most significant 1 bit of
        /// <paramref name="a"/>, or 32 if <paramref name="a"/> is zero
        /// (softfloat_countLeadingZeros32).
        /// </summary>
        /// <remarks>
        /// SoftFloat counts with a 256-entry table; the processor's count instruction gives the
        /// same exact integer.
        /// </remarks>
        /// <param name="a">
        /// The value to count in.
        /// </param>
        /// <returns>
        /// The count, 0 to 32.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CountLeadingZeros32(uint a)
        {
            return BitOperations.LeadingZeroCount(a);
        }

        /// <summary>
        /// Returns the number of leading 0 bits before the most significant 1 bit of
        /// <paramref name="a"/>, or 64 if <paramref name="a"/> is zero
        /// (softfloat_countLeadingZeros64).
        /// </summary>
        /// <remarks>
        /// SoftFloat counts with a 256-entry table; the processor's count instruction gives the
        /// same exact integer.
        /// </remarks>
        /// <param name="a">
        /// The value to count in.
        /// </param>
        /// <returns>
        /// The count, 0 to 64.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CountLeadingZeros64(ulong a)
        {
            return BitOperations.LeadingZeroCount(a);
        }

        /// <summary>
        /// Returns an approximation to the reciprocal of the number represented by
        /// <paramref name="a"/> (softfloat_approxRecip32_1).
        /// </summary>
        /// <remarks>
        /// <paramref name="a"/> is an unsigned fixed-point number with one integer bit and 31
        /// fraction bits, and must be normalized: bit 31 set, so 1 is at most A and A is below 2.
        /// The result is a pure fraction with 32 fraction bits. It is never greater than the true
        /// reciprocal 1/A and differs from it by at most 2.006 units in the last place.
        /// A table gives a first guess from the top four fraction bits, a linear term refines it,
        /// and one more step squares the remaining error away.
        /// </remarks>
        /// <param name="a">
        /// The normalized divisor.
        /// </param>
        /// <returns>
        /// The approximate reciprocal.
        /// </returns>
        internal static uint ApproxRecip32_1(uint a)
        {
            int index = (int)((a >> 27) & 0xF);
            ushort eps = (ushort)(a >> 11);
            ushort r0 = (ushort)(ApproxRecip1k0s[index] - ((ApproxRecip1k1s[index] * (uint)eps) >> 20));
            uint sigma0 = ~(uint)((r0 * (ulong)a) >> 7);
            uint r = ((uint)r0 << 16) + (uint)((r0 * (ulong)sigma0) >> 24);
            uint sqrSigma0 = (uint)(((ulong)sigma0 * sigma0) >> 32);
            r += (uint)(((ulong)r * sqrSigma0) >> 48);
            return r;
        }

        /// <summary>
        /// Returns an approximation to the reciprocal of the square root of the number represented
        /// by <paramref name="a"/> (softfloat_approxRecipSqrt32_1).
        /// </summary>
        /// <remarks>
        /// <paramref name="a"/> is an unsigned fixed-point number with one integer bit and 31
        /// fraction bits when <paramref name="oddExpA"/> is 1, or with two integer bits and 30
        /// fraction bits when it is 0, and bit 31 must be set. So A is from 1 up to 2 when
        /// <paramref name="oddExpA"/> is 1, and from 2 up to 4 when it is 0.
        /// The result is a pure fraction with 32 fraction bits, never greater than the true
        /// 1/sqrt(A), within 2.06 units in the last place of it, and always from 0.5 up to 1, so
        /// its most significant bit is always set.
        /// </remarks>
        /// <param name="oddExpA">
        /// 1 if the exponent of the operand is odd, otherwise 0.
        /// </param>
        /// <param name="a">
        /// The normalized operand.
        /// </param>
        /// <returns>
        /// The approximate reciprocal square root.
        /// </returns>
        internal static uint ApproxRecipSqrt32_1(uint oddExpA, uint a)
        {
            int index = (int)(((a >> 27) & 0xE) + oddExpA);
            ushort eps = (ushort)(a >> 12);
            ushort r0 = (ushort)(ApproxRecipSqrt1k0s[index] - ((ApproxRecipSqrt1k1s[index] * (uint)eps) >> 20));
            uint eSqrR0 = (uint)r0 * r0;
            if (oddExpA == 0)
            {
                eSqrR0 <<= 1;
            }

            uint sigma0 = ~(uint)(((ulong)eSqrR0 * a) >> 23);
            uint r = ((uint)r0 << 16) + (uint)((r0 * (ulong)sigma0) >> 25);
            uint sqrSigma0 = (uint)(((ulong)sigma0 * sigma0) >> 32);
            r += (uint)(((ulong)((r >> 1) + (r >> 3) - ((uint)r0 << 14)) * sqrSigma0) >> 48);
            if ((r & 0x80000000) == 0)
            {
                r = 0x80000000;
            }

            return r;
        }

        /// <summary>
        /// Shifts the 128 bits formed by <paramref name="a64"/> and <paramref name="a0"/> left by
        /// <paramref name="dist"/>, which must be in the range 1 to 63
        /// (softfloat_shortShiftLeft128).
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits.
        /// </param>
        /// <param name="dist">
        /// The shift distance, 1 to 63.
        /// </param>
        /// <returns>
        /// The shifted value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U128 ShortShiftLeft128(ulong a64, ulong a0, int dist)
        {
            U128 z;
            z.V64 = a64 << dist | a0 >> (-dist & 63);
            z.V0 = a0 << dist;
            return z;
        }

        /// <summary>
        /// Shifts the 128 bits formed by <paramref name="a64"/> and <paramref name="a0"/> right by
        /// <paramref name="dist"/>, which must be in the range 1 to 63, jamming any nonzero bits
        /// shifted off into the least significant bit (softfloat_shortShiftRightJam128).
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits.
        /// </param>
        /// <param name="dist">
        /// The shift distance, 1 to 63.
        /// </param>
        /// <returns>
        /// The shifted and jammed value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U128 ShortShiftRightJam128(ulong a64, ulong a0, int dist)
        {
            int negDist = -dist;
            U128 z;
            z.V64 = a64 >> dist;
            z.V0 =
                a64 << (negDist & 63) | a0 >> dist
                    | ((a0 << (negDist & 63)) != 0 ? 1UL : 0UL);
            return z;
        }

        /// <summary>
        /// Shifts the 128 bits formed by <paramref name="a"/> and <paramref name="extra"/> right by
        /// 64 plus <paramref name="dist"/>, which must not be zero (softfloat_shiftRightJam64Extra).
        /// </summary>
        /// <remarks>
        /// The shifted value, at most 64 nonzero bits, is returned in V. Extra is formed from the
        /// bits shifted off: the last bit shifted off is its most significant bit, and its other
        /// 63 bits are all zero only if all but the last bits shifted off were zero. Seen as a
        /// fixed-point number with the binary point between <paramref name="a"/> and
        /// <paramref name="extra"/>, V is the integer part after the shift and Extra the fraction.
        /// </remarks>
        /// <param name="a">
        /// The upper 64 bits, the integer part.
        /// </param>
        /// <param name="extra">
        /// The lower 64 bits, the fraction.
        /// </param>
        /// <param name="dist">
        /// The shift distance, not zero.
        /// </param>
        /// <returns>
        /// The shifted integer part and the jammed fraction.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U64Extra ShiftRightJam64Extra(ulong a, ulong extra, uint dist)
        {
            U64Extra z;
            if (dist < 64)
            {
                z.V = a >> (int)dist;
                z.Extra = a << (-(int)dist & 63);
            }
            else
            {
                z.V = 0;
                z.Extra = (dist == 64) ? a : (a != 0 ? 1UL : 0UL);
            }

            z.Extra |= extra != 0 ? 1UL : 0UL;
            return z;
        }

        /// <summary>
        /// The same as <see cref="ShiftRightJam64Extra"/>, except that <paramref name="dist"/> must
        /// be in the range 1 to 63 (softfloat_shortShiftRightJam64Extra).
        /// </summary>
        /// <param name="a">
        /// The upper 64 bits, the integer part.
        /// </param>
        /// <param name="extra">
        /// The lower 64 bits, the fraction.
        /// </param>
        /// <param name="dist">
        /// The shift distance, 1 to 63.
        /// </param>
        /// <returns>
        /// The shifted integer part and the jammed fraction.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U64Extra ShortShiftRightJam64Extra(ulong a, ulong extra, int dist)
        {
            U64Extra z;
            z.V = a >> dist;
            z.Extra = a << (-dist & 63) | (extra != 0 ? 1UL : 0UL);
            return z;
        }

        /// <summary>
        /// Returns true if the 128 bits formed by <paramref name="a64"/> and <paramref name="a0"/>
        /// are less than or equal to the 128 bits formed by <paramref name="b64"/> and
        /// <paramref name="b0"/>, as unsigned integers (softfloat_le128).
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits of the first value.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits of the first value.
        /// </param>
        /// <param name="b64">
        /// The upper 64 bits of the second value.
        /// </param>
        /// <param name="b0">
        /// The lower 64 bits of the second value.
        /// </param>
        /// <returns>
        /// True when the first value is less than or equal to the second.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Le128(ulong a64, ulong a0, ulong b64, ulong b0)
        {
            return (a64 < b64) || ((a64 == b64) && (a0 <= b0));
        }

        /// <summary>
        /// Returns true if the 128 bits formed by <paramref name="a64"/> and <paramref name="a0"/>
        /// are less than the 128 bits formed by <paramref name="b64"/> and <paramref name="b0"/>,
        /// as unsigned integers (softfloat_lt128).
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits of the first value.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits of the first value.
        /// </param>
        /// <param name="b64">
        /// The upper 64 bits of the second value.
        /// </param>
        /// <param name="b0">
        /// The lower 64 bits of the second value.
        /// </param>
        /// <returns>
        /// True when the first value is less than the second.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Lt128(ulong a64, ulong a0, ulong b64, ulong b0)
        {
            return (a64 < b64) || ((a64 == b64) && (a0 < b0));
        }

        /// <summary>
        /// Returns the 128-bit product of <paramref name="a"/>, <paramref name="b"/> and 2 to the
        /// 32nd (softfloat_mul64ByShifted32To128), built from two 32-by-32-bit products.
        /// </summary>
        /// <param name="a">
        /// The 64-bit factor.
        /// </param>
        /// <param name="b">
        /// The 32-bit factor, taken as shifted left by 32.
        /// </param>
        /// <returns>
        /// The product.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U128 Mul64ByShifted32To128(ulong a, uint b)
        {
            ulong mid = (ulong)(uint)a * b;
            U128 z;
            z.V0 = mid << 32;
            z.V64 = (ulong)(uint)(a >> 32) * b + (mid >> 32);
            return z;
        }

        /// <summary>
        /// Shifts the 128 bits formed by <paramref name="a64"/> and <paramref name="a0"/> right by
        /// <paramref name="dist"/>, which must not be zero, jamming any nonzero bits shifted off
        /// into the least significant bit (softfloat_shiftRightJam128). The distance can be
        /// arbitrarily large: past 128 the result is 0 or 1, depending on whether the 128 bits
        /// were all zero.
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits.
        /// </param>
        /// <param name="dist">
        /// The shift distance, not zero.
        /// </param>
        /// <returns>
        /// The shifted and jammed value.
        /// </returns>
        internal static U128 ShiftRightJam128(ulong a64, ulong a0, uint dist)
        {
            U128 z;
            if (dist < 64)
            {
                // uint_fast8_t u8NegDist = -dist: only its low six bits are used.
                int u8NegDist = (int)((0u - dist) & 0xFF);
                z.V64 = a64 >> (int)dist;
                z.V0 =
                    a64 << (u8NegDist & 63) | a0 >> (int)dist
                        | ((a0 << (u8NegDist & 63)) != 0 ? 1UL : 0UL);
            }
            else
            {
                z.V64 = 0;
                z.V0 =
                    (dist < 127)
                        ? a64 >> (int)(dist & 63)
                              | ((((a64 & ((1UL << (int)(dist & 63)) - 1)) | a0) != 0) ? 1UL : 0UL)
                        : ((a64 | a0) != 0 ? 1UL : 0UL);
            }

            return z;
        }

        /// <summary>
        /// Returns the sum of two 128-bit integers, modulo 2 to the 128th, so any carry out is
        /// lost (softfloat_add128).
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits of the first value.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits of the first value.
        /// </param>
        /// <param name="b64">
        /// The upper 64 bits of the second value.
        /// </param>
        /// <param name="b0">
        /// The lower 64 bits of the second value.
        /// </param>
        /// <returns>
        /// The sum.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U128 Add128(ulong a64, ulong a0, ulong b64, ulong b0)
        {
            U128 z;
            z.V0 = a0 + b0;
            z.V64 = a64 + b64 + (z.V0 < a0 ? 1UL : 0UL);
            return z;
        }

        /// <summary>
        /// Returns the difference of two 128-bit integers, modulo 2 to the 128th, so any borrow
        /// out is lost (softfloat_sub128).
        /// </summary>
        /// <param name="a64">
        /// The upper 64 bits of the value subtracted from.
        /// </param>
        /// <param name="a0">
        /// The lower 64 bits of the value subtracted from.
        /// </param>
        /// <param name="b64">
        /// The upper 64 bits of the value subtracted.
        /// </param>
        /// <param name="b0">
        /// The lower 64 bits of the value subtracted.
        /// </param>
        /// <returns>
        /// The difference.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U128 Sub128(ulong a64, ulong a0, ulong b64, ulong b0)
        {
            U128 z;
            z.V0 = a0 - b0;
            z.V64 = a64 - b64;
            z.V64 -= a0 < b0 ? 1UL : 0UL;
            return z;
        }

        /// <summary>
        /// Returns the 128-bit product of <paramref name="a"/> and <paramref name="b"/>, built from
        /// four 32-by-32-bit products (softfloat_mul64To128).
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <returns>
        /// The product.
        /// </returns>
        internal static U128 Mul64To128(ulong a, ulong b)
        {
            uint a32 = (uint)(a >> 32);
            uint a0 = (uint)a;
            uint b32 = (uint)(b >> 32);
            uint b0 = (uint)b;
            U128 z;
            z.V0 = (ulong)a0 * b0;
            ulong mid1 = (ulong)a32 * b0;
            ulong mid = mid1 + (ulong)a0 * b32;
            z.V64 = (ulong)a32 * b32;
            z.V64 += ((mid < mid1 ? 1UL : 0UL) << 32) | mid >> 32;
            mid <<= 32;
            z.V0 += mid;
            z.V64 += z.V0 < mid ? 1UL : 0UL;
            return z;
        }
    }

    /// <summary>
    /// A 128-bit unsigned integer as two 64-bit halves (SoftFloat's struct uint128).
    /// </summary>
    internal struct U128
    {
        /// <summary>
        /// The upper 64 bits.
        /// </summary>
        public ulong V64;

        /// <summary>
        /// The lower 64 bits.
        /// </summary>
        public ulong V0;
    }

    /// <summary>
    /// A 64-bit value with 64 more bits below it that record what was shifted off
    /// (SoftFloat's struct uint64_extra).
    /// </summary>
    internal struct U64Extra
    {
        /// <summary>
        /// The value.
        /// </summary>
        public ulong V;

        /// <summary>
        /// The bits below the value.
        /// </summary>
        public ulong Extra;
    }
}

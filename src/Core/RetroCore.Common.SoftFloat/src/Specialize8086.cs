//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29), the 8086
// specialization:
//   source/8086/specialize.h, source/8086/s_extF80UIToCommonNaN.c,
//   source/8086/s_commonNaNToExtF80UI.c, source/8086/s_propagateNaNExtF80UI.c,
//   source/8086/s_f32UIToCommonNaN.c, source/8086/s_f64UIToCommonNaN.c,
//   source/8086/s_commonNaNToF32UI.c, source/8086/s_commonNaNToF64UI.c,
//   source/8086/softfloat_raiseFlags.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

using System.Runtime.CompilerServices;

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The Intel 8086/8087 choices the IEEE standard leaves open, used by the 80-bit extended
    /// operations (<see cref="ExtF80"/>) and by their conversions to and from binary32 and
    /// binary64: when tininess is detected, which NaN an operation returns, and which integer a
    /// conversion returns when it is invalid.
    /// </summary>
    /// <remarks>
    /// Unlike RISC-V (<see cref="Specialize"/>, which binary16, binary32 and binary64 keep
    /// using), the 8086 passes a NaN's sign and payload on: a signaling NaN is made quiet by
    /// setting its quiet bit, and when both operands are NaNs the one with the larger significand
    /// wins. A NaN the operation makes itself is the "real indefinite": negative, quiet, payload
    /// zero. Every invalid conversion to a signed integer gives the "integer indefinite", the
    /// smallest integer.
    /// </remarks>
    internal static class Specialize8086
    {
        /// <summary>
        /// When underflow tininess is detected (init_detectTininess): after rounding, the same as
        /// RISC-V, so the binary32 and binary64 rounding (which reads
        /// <see cref="Specialize.DetectTininess"/>) behaves the same under either specialization.
        /// </summary>
        internal const byte DetectTininess = Specialize.TininessAfterRounding;

        /// <summary>
        /// The result of an invalid conversion to a 32-bit signed integer from a large positive
        /// value (i32_fromPosOverflow).
        /// </summary>
        internal const int I32FromPosOverflow = -0x7FFFFFFF - 1;

        /// <summary>
        /// The result of an invalid conversion to a 32-bit signed integer from a large negative
        /// value (i32_fromNegOverflow).
        /// </summary>
        internal const int I32FromNegOverflow = -0x7FFFFFFF - 1;

        /// <summary>
        /// The result of converting a NaN to a 32-bit signed integer (i32_fromNaN).
        /// </summary>
        internal const int I32FromNaN = -0x7FFFFFFF - 1;

        /// <summary>
        /// The result of an invalid conversion to a 64-bit signed integer from a large positive
        /// value (i64_fromPosOverflow).
        /// </summary>
        internal const long I64FromPosOverflow = -0x7FFFFFFFFFFFFFFF - 1;

        /// <summary>
        /// The result of an invalid conversion to a 64-bit signed integer from a large negative
        /// value (i64_fromNegOverflow).
        /// </summary>
        internal const long I64FromNegOverflow = -0x7FFFFFFFFFFFFFFF - 1;

        /// <summary>
        /// The result of converting a NaN to a 64-bit signed integer (i64_fromNaN).
        /// </summary>
        internal const long I64FromNaN = -0x7FFFFFFFFFFFFFFF - 1;

        /// <summary>
        /// The bit pattern of the NaN a 32-bit operation generates (defaultNaNF32UI).
        /// </summary>
        internal const uint DefaultNaNF32UI = 0xFFC00000;

        /// <summary>
        /// The bit pattern of the NaN a 64-bit operation generates (defaultNaNF64UI).
        /// </summary>
        internal const ulong DefaultNaNF64UI = 0xFFF8000000000000;

        /// <summary>
        /// The sign and exponent field of the NaN an 80-bit operation generates
        /// (defaultNaNExtF80UI64).
        /// </summary>
        internal const ushort DefaultNaNExtF80UI64 = 0xFFFF;

        /// <summary>
        /// The significand of the NaN an 80-bit operation generates (defaultNaNExtF80UI0), with
        /// the explicit integer bit and the quiet bit set.
        /// </summary>
        internal const ulong DefaultNaNExtF80UI0 = 0xC000000000000000;

        /// <summary>
        /// Returns true when the 80 bits formed by <paramref name="uiA64"/> and
        /// <paramref name="uiA0"/> are the bit pattern of an 80-bit signaling NaN
        /// (softfloat_isSigNaNExtF80UI): exponent all ones, quiet bit (bit 62) clear, and some
        /// other fraction bit set. The explicit integer bit (bit 63) is not looked at.
        /// </summary>
        /// <param name="uiA64">
        /// The sign and exponent field.
        /// </param>
        /// <param name="uiA0">
        /// The significand.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsSigNaNExtF80UI(uint uiA64, ulong uiA0)
        {
            return
                ((uiA64 & 0x7FFF) == 0x7FFF)
                    && ((uiA0 & 0x4000000000000000) == 0)
                    && ((uiA0 & 0x3FFFFFFFFFFFFFFF) != 0);
        }

        /// <summary>
        /// Converts the 32-bit NaN <paramref name="uiA"/> to the common NaN form, keeping its sign
        /// and payload, and raises the invalid flag if it is a signaling NaN
        /// (softfloat_f32UIToCommonNaN).
        /// </summary>
        /// <remarks>
        /// The signaling-NaN test (softfloat_isSigNaNF32UI) is the same macro in the 8086 and the
        /// RISC-V specializations, so <see cref="Specialize.IsSigNaNF32UI"/> is used for both.
        /// </remarks>
        /// <param name="uiA">
        /// The bit pattern, which must be a NaN.
        /// </param>
        /// <param name="z">
        /// The common NaN.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        internal static void F32UIToCommonNaN(uint uiA, out CommonNaN8086 z, ref SoftFloatState state)
        {
            if (Specialize.IsSigNaNF32UI(uiA))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }

            z.Sign = (uiA >> 31) != 0;
            z.V64 = (ulong)uiA << 41;
            z.V0 = 0;
        }

        /// <summary>
        /// Converts the 64-bit NaN <paramref name="uiA"/> to the common NaN form, keeping its sign
        /// and payload, and raises the invalid flag if it is a signaling NaN
        /// (softfloat_f64UIToCommonNaN).
        /// </summary>
        /// <remarks>
        /// The signaling-NaN test (softfloat_isSigNaNF64UI) is the same macro in the 8086 and the
        /// RISC-V specializations, so <see cref="Specialize.IsSigNaNF64UI"/> is used for both.
        /// </remarks>
        /// <param name="uiA">
        /// The bit pattern, which must be a NaN.
        /// </param>
        /// <param name="z">
        /// The common NaN.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        internal static void F64UIToCommonNaN(ulong uiA, out CommonNaN8086 z, ref SoftFloatState state)
        {
            if (Specialize.IsSigNaNF64UI(uiA))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }

            z.Sign = (uiA >> 63) != 0;
            z.V64 = uiA << 12;
            z.V0 = 0;
        }

        /// <summary>
        /// Converts the 80-bit NaN formed by <paramref name="uiA64"/> and <paramref name="uiA0"/>
        /// to the common NaN form, keeping its sign and payload, and raises the invalid flag if it
        /// is a signaling NaN (softfloat_extF80UIToCommonNaN). The explicit integer bit is
        /// shifted out.
        /// </summary>
        /// <param name="uiA64">
        /// The sign and exponent field.
        /// </param>
        /// <param name="uiA0">
        /// The significand.
        /// </param>
        /// <param name="z">
        /// The common NaN.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        internal static void ExtF80UIToCommonNaN(uint uiA64, ulong uiA0, out CommonNaN8086 z, ref SoftFloatState state)
        {
            if (IsSigNaNExtF80UI(uiA64, uiA0))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }

            // SoftFloat: zPtr->sign = uiA64>>15. uiA64 is a 16-bit field here, so bit 15 is the
            // sign.
            z.Sign = ((uiA64 >> 15) & 1) != 0;
            z.V64 = uiA0 << 1;
            z.V0 = 0;
        }

        /// <summary>
        /// Converts a common NaN to a quiet 32-bit NaN with the same sign and the top 22 bits of
        /// the payload (softfloat_commonNaNToF32UI).
        /// </summary>
        /// <param name="a">
        /// The common NaN.
        /// </param>
        /// <returns>
        /// The bit pattern of the 32-bit NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint CommonNaNToF32UI(in CommonNaN8086 a)
        {
            return (uint)(((a.Sign ? 1UL : 0UL) << 31) | 0x7FC00000 | (a.V64 >> 41));
        }

        /// <summary>
        /// Converts a common NaN to a quiet 64-bit NaN with the same sign and the top 51 bits of
        /// the payload (softfloat_commonNaNToF64UI).
        /// </summary>
        /// <param name="a">
        /// The common NaN.
        /// </param>
        /// <returns>
        /// The bit pattern of the 64-bit NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong CommonNaNToF64UI(in CommonNaN8086 a)
        {
            return ((a.Sign ? 1UL : 0UL) << 63) | 0x7FF8000000000000 | (a.V64 >> 12);
        }

        /// <summary>
        /// Converts a common NaN to a quiet 80-bit NaN with the same sign and payload, and the
        /// explicit integer bit and the quiet bit set (softfloat_commonNaNToExtF80UI).
        /// </summary>
        /// <param name="a">
        /// The common NaN.
        /// </param>
        /// <returns>
        /// The 80-bit NaN: the sign and exponent field in V64, the significand in V0.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static U128 CommonNaNToExtF80UI(in CommonNaN8086 a)
        {
            U128 uiZ;
            uiZ.V64 = ((a.Sign ? 1UL : 0UL) << 15) | 0x7FFF;
            uiZ.V0 = 0xC000000000000000 | (a.V64 >> 1);
            return uiZ;
        }

        /// <summary>
        /// Returns the NaN result of an 80-bit operation with operands A and B, at least one of
        /// which is a NaN, raising the invalid flag if either is a signaling NaN
        /// (softfloat_propagateNaNExtF80UI).
        /// </summary>
        /// <remarks>
        /// Both NaNs are made quiet by setting the integer bit and the quiet bit. When only one
        /// operand is a signaling NaN, the other operand wins if it is a NaN, else the signaling
        /// one does. Otherwise (both signaling, or both quiet NaNs, or one quiet NaN and a number)
        /// the operand with the larger magnitude wins: the larger exponent field, then the larger
        /// significand, and on a tie the one with the sign bit clear. The winner is returned with
        /// its integer and quiet bits set, so if a non-NaN operand wins that comparison (an
        /// infinity against a NaN whose significand is smaller), the result is still a NaN.
        /// </remarks>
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
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The NaN result: the sign and exponent field in V64, the significand in V0.
        /// </returns>
        internal static U128 PropagateNaNExtF80UI(uint uiA64, ulong uiA0, uint uiB64, ulong uiB0, ref SoftFloatState state)
        {
            bool isSigNaNA = IsSigNaNExtF80UI(uiA64, uiA0);
            bool isSigNaNB = IsSigNaNExtF80UI(uiB64, uiB0);

            // Make NaNs non-signaling.
            ulong uiNonsigA0 = uiA0 | 0xC000000000000000;
            ulong uiNonsigB0 = uiB0 | 0xC000000000000000;
            uint uiMagA64;
            uint uiMagB64;
            U128 uiZ;

            if (isSigNaNA | isSigNaNB)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
                if (isSigNaNA)
                {
                    if (isSigNaNB)
                    {
                        goto returnLargerMag;
                    }

                    if (Internals.IsNaNExtF80UI(uiB64, uiB0))
                    {
                        goto returnB;
                    }

                    goto returnA;
                }
                else
                {
                    if (Internals.IsNaNExtF80UI(uiA64, uiA0))
                    {
                        goto returnA;
                    }

                    goto returnB;
                }
            }

        returnLargerMag:
            uiMagA64 = uiA64 & 0x7FFF;
            uiMagB64 = uiB64 & 0x7FFF;
            if (uiMagA64 < uiMagB64)
            {
                goto returnB;
            }

            if (uiMagB64 < uiMagA64)
            {
                goto returnA;
            }

            if (uiA0 < uiB0)
            {
                goto returnB;
            }

            if (uiB0 < uiA0)
            {
                goto returnA;
            }

            if (uiA64 < uiB64)
            {
                goto returnA;
            }

        returnB:
            uiZ.V64 = uiB64;
            uiZ.V0 = uiNonsigB0;
            return uiZ;

        returnA:
            uiZ.V64 = uiA64;
            uiZ.V0 = uiNonsigA0;
            return uiZ;
        }
    }

    /// <summary>
    /// The form a NaN takes while it moves between formats under the 8086 specialization
    /// (SoftFloat's struct commonNaN in source/8086/specialize.h): the sign, and the payload
    /// left-aligned in 128 bits with the integer and quiet bits shifted out.
    /// </summary>
    internal struct CommonNaN8086
    {
        /// <summary>
        /// The sign of the NaN.
        /// </summary>
        public bool Sign;

        /// <summary>
        /// The upper 64 bits of the payload, left-aligned.
        /// </summary>
        public ulong V64;

        /// <summary>
        /// The lower 64 bits of the payload (always zero for the formats translated here).
        /// </summary>
        public ulong V0;
    }
}

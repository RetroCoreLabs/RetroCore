//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29), the RISC-V
// specialization:
//   source/RISCV/specialize.h, source/RISCV/s_propagateNaNF16UI.c,
//   source/RISCV/s_propagateNaNF32UI.c,
//   source/RISCV/s_propagateNaNF64UI.c, source/RISCV/s_f32UIToCommonNaN.c,
//   source/RISCV/s_f64UIToCommonNaN.c, source/RISCV/s_commonNaNToF32UI.c,
//   source/RISCV/s_commonNaNToF64UI.c, source/RISCV/softfloat_raiseFlags.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

using System.Runtime.CompilerServices;

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The RISC-V choices the IEEE standard leaves open: when tininess is detected, which NaN
    /// an operation returns, and which integer a conversion returns when it is invalid.
    /// </summary>
    /// <remarks>
    /// RISC-V never passes a NaN's payload on: every NaN result is the canonical NaN (positive,
    /// quiet, no payload), and a signaling NaN operand raises the invalid flag (RISC-V
    /// unprivileged specification, section "NaN Generation and Propagation").
    /// </remarks>
    internal static class Specialize
    {
        /// <summary>
        /// softfloat_tininess_beforeRounding.
        /// </summary>
        internal const byte TininessBeforeRounding = 0;

        /// <summary>
        /// softfloat_tininess_afterRounding.
        /// </summary>
        internal const byte TininessAfterRounding = 1;

        /// <summary>
        /// When underflow tininess is detected (init_detectTininess): after rounding.
        /// </summary>
        internal const byte DetectTininess = TininessAfterRounding;

        /// <summary>
        /// The result of an invalid conversion to a 32-bit unsigned integer from a large positive
        /// value (ui32_fromPosOverflow).
        /// </summary>
        internal const uint UI32FromPosOverflow = 0xFFFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 32-bit unsigned integer from a negative value
        /// (ui32_fromNegOverflow).
        /// </summary>
        internal const uint UI32FromNegOverflow = 0;

        /// <summary>
        /// The result of converting a NaN to a 32-bit unsigned integer (ui32_fromNaN).
        /// </summary>
        internal const uint UI32FromNaN = 0xFFFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 32-bit signed integer from a large positive
        /// value (i32_fromPosOverflow).
        /// </summary>
        internal const int I32FromPosOverflow = 0x7FFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 32-bit signed integer from a large negative
        /// value (i32_fromNegOverflow).
        /// </summary>
        internal const int I32FromNegOverflow = -0x7FFFFFFF - 1;

        /// <summary>
        /// The result of converting a NaN to a 32-bit signed integer (i32_fromNaN).
        /// </summary>
        internal const int I32FromNaN = 0x7FFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 64-bit unsigned integer from a large positive
        /// value (ui64_fromPosOverflow).
        /// </summary>
        internal const ulong UI64FromPosOverflow = 0xFFFFFFFFFFFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 64-bit unsigned integer from a negative value
        /// (ui64_fromNegOverflow).
        /// </summary>
        internal const ulong UI64FromNegOverflow = 0;

        /// <summary>
        /// The result of converting a NaN to a 64-bit unsigned integer (ui64_fromNaN).
        /// </summary>
        internal const ulong UI64FromNaN = 0xFFFFFFFFFFFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 64-bit signed integer from a large positive
        /// value (i64_fromPosOverflow).
        /// </summary>
        internal const long I64FromPosOverflow = 0x7FFFFFFFFFFFFFFF;

        /// <summary>
        /// The result of an invalid conversion to a 64-bit signed integer from a large negative
        /// value (i64_fromNegOverflow).
        /// </summary>
        internal const long I64FromNegOverflow = -0x7FFFFFFFFFFFFFFF - 1;

        /// <summary>
        /// The result of converting a NaN to a 64-bit signed integer (i64_fromNaN).
        /// </summary>
        internal const long I64FromNaN = 0x7FFFFFFFFFFFFFFF;

        /// <summary>
        /// The bit pattern of the NaN a 16-bit operation generates (defaultNaNF16UI): the RISC-V
        /// canonical NaN.
        /// </summary>
        internal const ushort DefaultNaNF16UI = 0x7E00;

        /// <summary>
        /// The bit pattern of the NaN a 32-bit operation generates (defaultNaNF32UI): the RISC-V
        /// canonical NaN.
        /// </summary>
        internal const uint DefaultNaNF32UI = 0x7FC00000;

        /// <summary>
        /// The bit pattern of the NaN a 64-bit operation generates (defaultNaNF64UI): the RISC-V
        /// canonical NaN.
        /// </summary>
        internal const ulong DefaultNaNF64UI = 0x7FF8000000000000;

        /// <summary>
        /// Returns true when <paramref name="uiA"/> is the bit pattern of a 16-bit signaling NaN
        /// (softfloat_isSigNaNF16UI).
        /// </summary>
        /// <param name="uiA">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsSigNaNF16UI(uint uiA)
        {
            return ((uiA & 0x7E00) == 0x7C00) && ((uiA & 0x01FF) != 0);
        }

        /// <summary>
        /// Returns true when <paramref name="uiA"/> is the bit pattern of a 32-bit signaling NaN
        /// (softfloat_isSigNaNF32UI).
        /// </summary>
        /// <param name="uiA">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsSigNaNF32UI(uint uiA)
        {
            return ((uiA & 0x7FC00000) == 0x7F800000) && ((uiA & 0x003FFFFF) != 0);
        }

        /// <summary>
        /// Returns true when <paramref name="uiA"/> is the bit pattern of a 64-bit signaling NaN
        /// (softfloat_isSigNaNF64UI).
        /// </summary>
        /// <param name="uiA">
        /// The bit pattern.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsSigNaNF64UI(ulong uiA)
        {
            return ((uiA & 0x7FF8000000000000) == 0x7FF0000000000000) && ((uiA & 0x0007FFFFFFFFFFFF) != 0);
        }

        /// <summary>
        /// Converts the 16-bit NaN <paramref name="uiA"/> to the common NaN form, raising the
        /// invalid flag if it is a signaling NaN (softfloat_f16UIToCommonNaN). RISC-V keeps
        /// nothing of the NaN, so the common form is empty.
        /// </summary>
        /// <param name="uiA">
        /// The bit pattern, which must be a NaN.
        /// </param>
        /// <param name="z">
        /// The common NaN.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void F16UIToCommonNaN(uint uiA, out CommonNaN z, ref SoftFloatState state)
        {
            z = default;
            if ((uiA & 0x0200) == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }
        }

        /// <summary>
        /// Converts the 32-bit NaN <paramref name="uiA"/> to the common NaN form, raising the
        /// invalid flag if it is a signaling NaN (softfloat_f32UIToCommonNaN). RISC-V keeps
        /// nothing of the NaN, so the common form is empty.
        /// </summary>
        /// <param name="uiA">
        /// The bit pattern, which must be a NaN.
        /// </param>
        /// <param name="z">
        /// The common NaN.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void F32UIToCommonNaN(uint uiA, out CommonNaN z, ref SoftFloatState state)
        {
            z = default;
            if ((uiA & 0x00400000) == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }
        }

        /// <summary>
        /// Converts the 64-bit NaN <paramref name="uiA"/> to the common NaN form, raising the
        /// invalid flag if it is a signaling NaN (softfloat_f64UIToCommonNaN). RISC-V keeps
        /// nothing of the NaN, so the common form is empty.
        /// </summary>
        /// <param name="uiA">
        /// The bit pattern, which must be a NaN.
        /// </param>
        /// <param name="z">
        /// The common NaN.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void F64UIToCommonNaN(ulong uiA, out CommonNaN z, ref SoftFloatState state)
        {
            z = default;
            if ((uiA & 0x0008000000000000) == 0)
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }
        }

        /// <summary>
        /// Converts a common NaN to a 16-bit NaN (softfloat_commonNaNToF16UI): always the
        /// canonical NaN.
        /// </summary>
        /// <param name="a">
        /// The common NaN.
        /// </param>
        /// <returns>
        /// The bit pattern of the 16-bit NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint CommonNaNToF16UI(in CommonNaN a)
        {
            return DefaultNaNF16UI;
        }

        /// <summary>
        /// Converts a common NaN to a 32-bit NaN (softfloat_commonNaNToF32UI): always the
        /// canonical NaN.
        /// </summary>
        /// <param name="a">
        /// The common NaN.
        /// </param>
        /// <returns>
        /// The bit pattern of the 32-bit NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint CommonNaNToF32UI(in CommonNaN a)
        {
            return DefaultNaNF32UI;
        }

        /// <summary>
        /// Converts a common NaN to a 64-bit NaN (softfloat_commonNaNToF64UI): always the
        /// canonical NaN.
        /// </summary>
        /// <param name="a">
        /// The common NaN.
        /// </param>
        /// <returns>
        /// The bit pattern of the 64-bit NaN.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong CommonNaNToF64UI(in CommonNaN a)
        {
            return DefaultNaNF64UI;
        }

        /// <summary>
        /// Returns the NaN result of a 16-bit operation with operands <paramref name="uiA"/> and
        /// <paramref name="uiB"/>, at least one of which is a NaN, raising the invalid flag if
        /// either is a signaling NaN (softfloat_propagateNaNF16UI). The result is always the
        /// canonical NaN.
        /// </summary>
        /// <param name="uiA">
        /// The first operand's bit pattern.
        /// </param>
        /// <param name="uiB">
        /// The second operand's bit pattern.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The bit pattern of the NaN result.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PropagateNaNF16UI(uint uiA, uint uiB, ref SoftFloatState state)
        {
            if (IsSigNaNF16UI(uiA) || IsSigNaNF16UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }

            return DefaultNaNF16UI;
        }

        /// <summary>
        /// Returns the NaN result of a 32-bit operation with operands <paramref name="uiA"/> and
        /// <paramref name="uiB"/>, at least one of which is a NaN, raising the invalid flag if
        /// either is a signaling NaN (softfloat_propagateNaNF32UI). The result is always the
        /// canonical NaN.
        /// </summary>
        /// <param name="uiA">
        /// The first operand's bit pattern.
        /// </param>
        /// <param name="uiB">
        /// The second operand's bit pattern.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The bit pattern of the NaN result.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PropagateNaNF32UI(uint uiA, uint uiB, ref SoftFloatState state)
        {
            if (IsSigNaNF32UI(uiA) || IsSigNaNF32UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }

            return DefaultNaNF32UI;
        }

        /// <summary>
        /// Returns the NaN result of a 64-bit operation with operands <paramref name="uiA"/> and
        /// <paramref name="uiB"/>, at least one of which is a NaN, raising the invalid flag if
        /// either is a signaling NaN (softfloat_propagateNaNF64UI). The result is always the
        /// canonical NaN.
        /// </summary>
        /// <param name="uiA">
        /// The first operand's bit pattern.
        /// </param>
        /// <param name="uiB">
        /// The second operand's bit pattern.
        /// </param>
        /// <param name="state">
        /// The state whose flags are raised.
        /// </param>
        /// <returns>
        /// The bit pattern of the NaN result.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong PropagateNaNF64UI(ulong uiA, ulong uiB, ref SoftFloatState state)
        {
            if (IsSigNaNF64UI(uiA) || IsSigNaNF64UI(uiB))
            {
                state.ExceptionFlags |= ExceptionFlags.Invalid;
            }

            return DefaultNaNF64UI;
        }
    }

    /// <summary>
    /// The form a NaN takes while it moves between formats (SoftFloat's struct commonNaN).
    /// The RISC-V specialization keeps nothing of the NaN, so it is empty.
    /// </summary>
    internal struct CommonNaN
    {
    }
}

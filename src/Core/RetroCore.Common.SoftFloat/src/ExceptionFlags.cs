//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/include/softfloat.h (the softfloat_flag_* values)
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The five IEEE 754 exception flags, one bit each, with SoftFloat's bit numbers.
    /// </summary>
    /// <remarks>
    /// The bits are the same as the RISC-V fflags field (NX bit 0, UF bit 1, OF bit 2, DZ bit 3,
    /// NV bit 4) and the same as the flags column of a TestFloat vector file.
    /// </remarks>
    [Flags]
    public enum ExceptionFlags : byte
    {
        /// <summary>
        /// No flag raised.
        /// </summary>
        None = 0,

        /// <summary>
        /// The rounded result differs from the exact result (softfloat_flag_inexact).
        /// </summary>
        Inexact = 1 << 0,

        /// <summary>
        /// The result is tiny and inexact (softfloat_flag_underflow). Tininess is detected after
        /// rounding, as RISC-V does.
        /// </summary>
        Underflow = 1 << 1,

        /// <summary>
        /// The rounded result is too large for the format (softfloat_flag_overflow).
        /// </summary>
        Overflow = 1 << 2,

        /// <summary>
        /// An exact infinity from finite operands, such as division by zero (softfloat_flag_infinite).
        /// </summary>
        Infinite = 1 << 3,

        /// <summary>
        /// The operation has no useful result, such as zero times infinity, or an operand is a
        /// signaling NaN (softfloat_flag_invalid).
        /// </summary>
        Invalid = 1 << 4,
    }
}

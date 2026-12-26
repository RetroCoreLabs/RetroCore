//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/softfloat_state.c, source/RISCV/softfloat_raiseFlags.c,
//   source/8086/softfloat_raiseFlags.c
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The rounding mode and the exception flags that SoftFloat keeps in global variables
    /// (softfloat_roundingMode and softfloat_exceptionFlags), held by the caller instead and
    /// passed to every operation by reference.
    /// </summary>
    /// <remarks>
    /// Operations read <see cref="RoundingMode"/> and only ever set bits in
    /// <see cref="ExceptionFlags"/>; they never clear one, so the flags collect until the caller
    /// clears them, as the RISC-V fflags field does. The tininess setting
    /// (softfloat_detectTininess) is not here: the RISC-V specialization fixes it to after
    /// rounding, and so does the 8086 specialization the 80-bit operations use. The default value
    /// of this struct rounds to nearest even with no flags set, and rounds 80-bit results to the
    /// full 64-bit significand.
    /// </remarks>
    public struct SoftFloatState
    {
        /// <summary>
        /// The rounding mode the operations use (softfloat_roundingMode). The conversions to an
        /// integer take their rounding mode as an argument instead, as in SoftFloat.
        /// </summary>
        public RoundingMode RoundingMode;

        /// <summary>
        /// The exception flags raised so far (softfloat_exceptionFlags).
        /// </summary>
        public ExceptionFlags ExceptionFlags;

        /// <summary>
        /// The precision the 80-bit add, subtract, multiply, divide and square root round their
        /// result to (extF80_roundingPrecision): 32 rounds the significand to 24 bits, 64 to 53
        /// bits, and 80 to the full 64 bits.
        /// </summary>
        /// <remarks>
        /// SoftFloat's variable starts at 80. Here 0 also means 80, so that the default value of
        /// this struct keeps full precision: the value is passed to softfloat_roundPackToExtF80
        /// unchanged, and that function rounds to 80 bits for any value that is not 32 or 64.
        /// </remarks>
        public byte ExtF80RoundingPrecision;

        /// <summary>
        /// Set to true when a rounding made the magnitude of the result larger than the magnitude
        /// of the exact result, that is, when the significand was rounded up. This is not part of
        /// SoftFloat; it is our addition, for the x87 status bit C1.
        /// </summary>
        /// <remarks>
        /// It is set by the rounding of every 80-bit result (softfloat_roundPackToExtF80, at all
        /// three precisions) and by the binary32 and binary64 rounding
        /// (softfloat_roundPackToF32 and softfloat_roundPackToF64), so also by
        /// <see cref="ExtF80.ToF32"/> and <see cref="ExtF80.ToF64"/>. An overflow that gives
        /// infinity counts as rounded up; one that gives the largest finite value does not.
        /// Operations only ever set it, never clear it: the caller clears it before each
        /// operation, as it does the flags. Setting it changes no result and no flag.
        /// </remarks>
        public bool RoundedUp;

        /// <summary>
        /// The 80-bit range exceptions whose x87 "unmasked response" the 80-bit rounding
        /// delivers: <see cref="ExceptionFlags.Overflow"/> and/or
        /// <see cref="ExceptionFlags.Underflow"/>. Not part of SoftFloat; our addition for the
        /// x87 math unit. The default (none) keeps SoftFloat's own behaviour.
        /// </summary>
        /// <remarks>
        /// <para>i486 Programmer's Reference Manual (1992), sections 16.2.5.1 and 16.2.5.2: with
        /// the exception unmasked and the result going to the stack, the true result is divided
        /// (overflow) or multiplied (underflow) by 2^24576 and then rounded to the precision
        /// control's width. An unmasked underflow is signalled when the result is tiny, whether
        /// or not it is exact. When the result is still out of range after the bias, the
        /// response is the masked round-to-nearest one: a signed infinity or a signed zero.</para>
        /// <para>Only softfloat_roundPackToExtF80 reads this, so it changes the 80-bit add,
        /// subtract, multiply, divide and square root, and nothing that rounds to binary32 or
        /// binary64. The caller sets it only when the destination is a register.</para>
        /// </remarks>
        public ExceptionFlags ExtF80UnmaskedRangeExceptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="SoftFloatState"/> struct with the given
        /// rounding mode and no flags set.
        /// </summary>
        /// <param name="roundingMode">
        /// The rounding mode the operations use.
        /// </param>
        public SoftFloatState(RoundingMode roundingMode)
        {
            RoundingMode = roundingMode;
            ExceptionFlags = ExceptionFlags.None;
            ExtF80RoundingPrecision = 0;
            RoundedUp = false;
            ExtF80UnmaskedRangeExceptions = ExceptionFlags.None;
        }
    }
}

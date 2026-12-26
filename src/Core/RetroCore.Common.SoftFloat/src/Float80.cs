//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/include/softfloat_types.h (struct extFloat80M, extFloat80_t)
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// An 80-bit extended precision value, as its two raw fields (SoftFloat's extFloat80_t).
    /// </summary>
    /// <remarks>
    /// This is the Intel x87 register format: <see cref="SignExp"/> holds the sign in bit 15 and
    /// the biased exponent (bias 0x3FFF) in bits 14 to 0, and <see cref="Significand"/> holds the
    /// whole 64-bit significand with its integer bit 63 stored explicitly, not implied. The
    /// fields are kept exactly as stored, so the formats the x87 treats specially (unnormals,
    /// pseudo-denormals, pseudo-NaNs, pseudo-infinities: a nonzero exponent with bit 63 clear,
    /// or a zero exponent with bit 63 set) pass through unchanged, and each operation treats
    /// them as SoftFloat does.
    /// </remarks>
    public readonly struct Float80
    {
        /// <summary>
        /// The sign (bit 15) and the biased exponent (bits 14 to 0) (SoftFloat's signExp).
        /// </summary>
        public readonly ushort SignExp;

        /// <summary>
        /// The 64-bit significand, with the integer bit in bit 63 (SoftFloat's signif).
        /// </summary>
        public readonly ulong Significand;

        /// <summary>
        /// Initializes a new instance of the <see cref="Float80"/> struct from its two raw fields.
        /// </summary>
        /// <param name="signExp">
        /// The sign in bit 15 and the biased exponent in bits 14 to 0.
        /// </param>
        /// <param name="significand">
        /// The 64-bit significand with the explicit integer bit in bit 63.
        /// </param>
        public Float80(ushort signExp, ulong significand)
        {
            SignExp = signExp;
            Significand = significand;
        }
    }
}

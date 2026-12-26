//
// SPDX-License-Identifier: BSD-3-Clause
// C# translation copyright (c) 2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Translated from Berkeley SoftFloat Release 3e by John R. Hauser
// (https://github.com/ucb-bar/berkeley-softfloat-3, commit 0a5ad29):
//   source/include/softfloat.h (the softfloat_round_* values)
// Copyright 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018 The Regents of the
// University of California. All rights reserved. BSD-3-Clause, see LICENSE.
//

namespace RetroCore.Common.SoftFloat
{
    /// <summary>
    /// The rounding modes, with SoftFloat's numbers for them.
    /// </summary>
    /// <remarks>
    /// These are the five modes of IEEE 754-2008 section 4.3 that RISC-V offers. SoftFloat's
    /// sixth mode, round to odd (6), is not offered: no RISC-V instruction uses it.
    /// The numbers are SoftFloat's, not the RISC-V frm encoding (RNE 0, RTZ 1, RDN 2, RUP 3,
    /// RMM 4), although the two happen to agree.
    /// </remarks>
    public enum RoundingMode : byte
    {
        /// <summary>
        /// Round to nearest, ties to even (softfloat_round_near_even).
        /// </summary>
        NearEven = 0,

        /// <summary>
        /// Round toward zero (softfloat_round_minMag).
        /// </summary>
        MinMag = 1,

        /// <summary>
        /// Round down, toward negative infinity (softfloat_round_min).
        /// </summary>
        Min = 2,

        /// <summary>
        /// Round up, toward positive infinity (softfloat_round_max).
        /// </summary>
        Max = 3,

        /// <summary>
        /// Round to nearest, ties away from zero (softfloat_round_near_maxMag).
        /// </summary>
        NearMaxMag = 4,
    }
}

//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The guest reached a part of the CL-GD5428 that is not built yet: the chip stops loudly
    /// instead of answering with a made-up value or drawing a wrong picture.
    /// </summary>
    /// <remarks>
    /// Every case is listed in Nuget/BUGS.md under the CL-GD5428 rows.
    /// </remarks>
    public sealed class CirrusNotModeledException : Exception
    {
        /// <summary>
        /// Builds the exception.
        /// </summary>
        /// <param name="what">
        /// What was reached, in plain words.
        /// </param>
        public CirrusNotModeledException(string what)
            : base("Cirrus Logic CL-GD5428: not modeled yet: " + what)
        {
        }
    }
}

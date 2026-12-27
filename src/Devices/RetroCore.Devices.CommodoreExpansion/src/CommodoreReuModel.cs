//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>The three RAM Expansion Units Commodore made; they differ in how much RAM is fitted.</summary>
    /// <remarks>
    /// Source: "Programming the Commodore RAM Expansion Units (REUs)" by Richard Hable, Commodore
    /// Hacking issue 8, section 1: "the 1700, 1764 and 1750 with 128, 256 and 512 KBytes built in RAM".
    /// </remarks>
    public enum CommodoreReuModel
    {
        /// <summary>Commodore 1700: 128 KB, two 64 KB banks.</summary>
        Reu1700,

        /// <summary>Commodore 1764: 256 KB, four 64 KB banks.</summary>
        Reu1764,

        /// <summary>Commodore 1750: 512 KB, eight 64 KB banks.</summary>
        Reu1750,
    }
}

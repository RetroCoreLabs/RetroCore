//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The interrupt flags of $D019 as numbers. The same bits have names in <see cref="Vic2InterruptBits"/>.
    /// </summary>
    public static class Vic2Constants
    {
        /// <summary>
        /// IMMC: two sprites touched ([B] 3.12).
        /// </summary>
        public const byte INT_IMMC = (byte)Vic2InterruptBits.MMC;
    }
}

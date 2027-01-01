//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The interrupt flags of $D019 as numbers. The same bits have names in <see cref="InterruptBits"/>.
    /// </summary>
    public static class VicConstants
    {
        /// <summary>
        /// IRST: the interrupt line was reached ([B] 3.12).
        /// </summary>
        public const byte INT_IRST = (byte)InterruptBits.RST;

        /// <summary>
        /// IMBC: a sprite touched the foreground ([B] 3.12).
        /// </summary>
        public const byte INT_IMBC = (byte)InterruptBits.MBC;

        /// <summary>
        /// IMMC: two sprites touched ([B] 3.12).
        /// </summary>
        public const byte INT_IMMC = (byte)InterruptBits.MMC;

        /// <summary>
        /// ILP: the light pen saw the beam ([B] 3.12).
        /// </summary>
        public const byte INT_ILP = (byte)InterruptBits.LP;
    }
}

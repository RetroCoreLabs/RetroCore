//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.SPI
{
    /// <summary>
    /// The four SPI clock modes, named by the CPOL and CPHA pair.
    /// </summary>
    /// <remarks>
    /// The numbering is the usual one, also printed in the 65SPI/B datasheet (Rev 4/B 1.1, "CPOL and CPHA Timing
    /// Reference"): mode 0 = CPOL 0 CPHA 0, mode 1 = CPOL 0 CPHA 1, mode 2 = CPOL 1 CPHA 0, mode 3 = CPOL 1 CPHA 1.
    /// The master passes the mode with every byte so a slave that only works in some modes can refuse the others
    /// instead of returning a byte the real part would not produce.
    /// </remarks>
    public enum SpiMode : byte
    {
        /// <summary>
        /// CPOL 0, CPHA 0: clock idles low, data is sampled on the rising edge.
        /// </summary>
        Mode0 = 0,

        /// <summary>
        /// CPOL 0, CPHA 1: clock idles low, data is sampled on the falling edge.
        /// </summary>
        Mode1 = 1,

        /// <summary>
        /// CPOL 1, CPHA 0: clock idles high, data is sampled on the falling edge.
        /// </summary>
        Mode2 = 2,

        /// <summary>
        /// CPOL 1, CPHA 1: clock idles high, data is sampled on the rising edge.
        /// </summary>
        Mode3 = 3,
    }
}

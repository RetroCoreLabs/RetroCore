//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// Which chip: the ULA of the 48K, the ULA of the 128K, or the gate array that Amstrad put in the +2A and the +3.
    /// </summary>
    /// <remarks>
    /// The numbers are in <see cref="UlaTiming"/> and <see cref="UlaContention"/>, with their sources.
    /// </remarks>
    public enum UlaVariant
    {
        /// <summary>
        /// The ULA of the 48K: 312 lines of 224 T-states, 50.08 frames in a second at 3.5 MHz.
        /// </summary>
        Ula48K,

        /// <summary>
        /// The ULA of the 128K: 311 lines of 228 T-states, 50.02 frames in a second at 3.5469 MHz.
        /// </summary>
        Ula128K,

        /// <summary>
        /// The gate array of the +2A and the +3 (IC1, Amstrad part 40077, in the circuit diagram of the "Spectrum +3
        /// Service Manual"): lines and frames as the ULA of the 128K, but it holds the processor in other T-states and
        /// for other memory banks, it puts nothing on the data bus for a port that no device answers, and bit 6 of
        /// port $FE does not follow the loudspeaker bit.
        /// </summary>
        /// <remarks>
        /// Source: comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "ZX Spectrum +2A / +3",
        /// https://worldofspectrum.org/faq/reference/128kreference.htm.
        /// </remarks>
        GateArray40077
    }
}

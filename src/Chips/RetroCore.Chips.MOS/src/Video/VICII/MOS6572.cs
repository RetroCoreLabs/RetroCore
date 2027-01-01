//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The VIC-II for PAL-N, the television of Argentina: 312 lines of 65 clocks. Its line is that of the 6567R8: a
    /// real 6572R0 gave the same results in three programs about its reads, sprites and stolen clocks ([T] phi1timing,
    /// spriteenable, spritesteal).
    /// </summary>
    [Chip(1023445,
        Name = "MOS 6572 VIC-II",
        Description = "Video Interface Chip (VIC-II), PAL-N: 65 clocks a line, 312 lines",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6572",
        Year = 1983)]
    [ChipRegisterMap(typeof(Vic2Register))]
    public sealed class MOS6572 : Vic2Base
    {
        /// <summary>
        /// Makes the chip.
        /// </summary>
        /// <param name="startAddress">
        /// Address of the first register, $D000 on the C64.
        /// </param>
        /// <param name="name">
        /// The name shown to the user.
        /// </param>
        public MOS6572(uint startAddress = 0xD000, string name = "MOS6572")
            : base(startAddress, Vic2Timing.PalN(), name)
        {
        }
    }
}

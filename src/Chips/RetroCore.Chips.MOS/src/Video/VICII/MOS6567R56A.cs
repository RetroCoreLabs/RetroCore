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
    /// The first NTSC VIC-II, 6567R56A: 262 lines of 64 clocks ([B] 3.4).
    /// </summary>
    [Chip(1022727,
        Name = "MOS 6567R56A VIC-II",
        Description = "Video Interface Chip (VIC-II), first NTSC version: 64 clocks a line, 262 lines",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6567R56A",
        Year = 1982)]
    [ChipRegisterMap(typeof(Vic2Register))]
    public sealed class MOS6567R56A : Vic2Base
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
        public MOS6567R56A(uint startAddress = 0xD000, string name = "MOS6567R56A")
            : base(startAddress, Vic2Timing.OldNtsc(), name)
        {
        }
    }
}

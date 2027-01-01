//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The 8520: a 6526 with an event counter of 24 bits in place of the time of day. <see cref="CiaModel"/> lists all
    /// the differences.
    /// </summary>
    [Chip(1_000_000,
        Name = "MOS 8520 CIA",
        Description = "Complex Interface Adapter (CIA) of the Amiga: two ports, two timers, 24-bit event counter, serial shift register",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS8520")]
    [ChipRegisterMap(typeof(Mos8520Register))]
    [ChipIndirectRegisterMap(typeof(CiaWrittenRegister), RegionName = "Written")]
    public class MOS8520 : MOS6526
    {
        /// <summary>
        /// Makes an 8520.
        /// </summary>
        /// <param name="name">Name of this chip in the machine.</param>
        public MOS8520(string name = "MOS8520")
            : base(name, DeviceType.CIA8520)
        {
        }
    }
}

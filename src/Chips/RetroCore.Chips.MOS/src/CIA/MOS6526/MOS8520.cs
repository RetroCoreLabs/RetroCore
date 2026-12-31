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
    /// The MOS 8520 of the Amiga: a 6526 with a 24-bit event counter in place of the clock of day.
    /// </summary>
    /// <remarks>
    /// The three differences (Amiga Hardware Reference Manual, appendix F) are in <see cref="MOS6526"/>, which works as an
    /// 8520 when its part is <see cref="DeviceType.CIA8520"/>. This class gives that part its own name and register list.
    /// </remarks>
    [Chip(1000000,
        Name = "MOS 8520 CIA",
        Description = "Complex Interface Adapter (CIA) of the Amiga: two ports, two timers, 24-bit event counter, serial shift register",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS8520")]
    [ChipRegisterMap(typeof(Mos8520Register))]
    [ChipIndirectRegisterMap(typeof(CiaWrittenRegister), RegionName = "Written")]
    public class MOS8520 : MOS6526
    {
        /// <summary>
        /// Makes the chip.
        /// </summary>
        /// <param name="name">
        /// Diagnostic name shown in logs and in the chip tools.
        /// </param>
        public MOS8520(string name = "MOS8520")
            : base(name, DeviceType.CIA8520)
        {
        }
    }
}

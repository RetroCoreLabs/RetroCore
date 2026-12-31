//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Am79C90 CMOS Local Area Network Controller for Ethernet, section Register Description
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Ethernet
{
    /// <summary>
    /// The two registers of the LANCE as the processor sees them.
    /// </summary>
    public enum SunLanceWideRegister
    {
        /// <summary>
        /// RDP: the control register that the address port has chosen.
        /// </summary>
        [Description("RDP: the control register that the address port has chosen")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DataPort = 0x0,

        /// <summary>
        /// RAP: number of the control register to reach, 0 to 3.
        /// </summary>
        [Description("RAP: number of the control register to reach, 0 to 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AddressPort = 0x2,
    }
}

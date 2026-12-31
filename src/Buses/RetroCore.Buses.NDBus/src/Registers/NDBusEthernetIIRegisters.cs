//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-12.055.1 Ethernet II Controller: sec 2.4.6, Ethernet control register (page 44) and Ethernet status register (page 45)
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the Ethernet II controller, as the ND-100 sees them.
    /// </summary>
    public enum NDBusEthernetIIRegister
    {
        /// <summary>
        /// Read Ethernet status register.
        /// </summary>
        [Description("IOX base+0: read Ethernet status register")]
        [ChipRegisterBits(typeof(EthStatusReg), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 0,

        /// <summary>
        /// Load Ethernet control register.
        /// </summary>
        [Description("IOX base+1: load Ethernet control register")]
        [ChipRegisterBits(typeof(EthControlWord), Access = RegisterAccess.WriteOnly)]
        LoadControl = 1,

        /// <summary>
        /// Read Ethernet status register.
        /// </summary>
        [Description("IOX base+2: read Ethernet status register; the same register as base+0")]
        [ChipRegisterBits(typeof(EthStatusReg), Access = RegisterAccess.ReadOnly)]
        ReadStatusAgain = 2,

        /// <summary>
        /// Load Ethernet control register.
        /// </summary>
        [Description("IOX base+3: load Ethernet control register; the same register as base+1")]
        [ChipRegisterBits(typeof(EthControlWord), Access = RegisterAccess.WriteOnly)]
        LoadControlAgain = 3,
    }
}

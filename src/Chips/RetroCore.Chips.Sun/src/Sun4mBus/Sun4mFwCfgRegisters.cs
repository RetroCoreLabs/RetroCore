//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   fw_cfg interface specification of the boot firmware project (selector 16 bits, data 8 bits, big-endian), as cited in Sun4mFwCfg.cs
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Registers of the firmware settings device.
    /// </summary>
    public enum Sun4mFwCfgRegister
    {
        /// <summary>
        /// Number of the setting to read.
        /// </summary>
        [Description("Number of the setting to read")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(2)]
        Selector = 0x0,

        /// <summary>
        /// Next byte of that setting; a read steps on.
        /// </summary>
        [Description("Next byte of that setting; a read steps on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x2,
    }
}

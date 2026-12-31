//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 210891 LAN Components User's Manual, chapter on the 82586
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel
{
    /// <summary>
    /// The two bytes that stand for the CA and RESET pins.
    /// </summary>
    public enum Intel82586Strobe
    {
        /// <summary>
        /// Any write is a pulse on the CA pin: look in memory for work.
        /// </summary>
        [Description("Any write is a pulse on the CA pin: look in memory for work")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ChannelAttention = 0,

        /// <summary>
        /// The RESET pin: any value but 0 resets the chip, 0 lets the pin go.
        /// </summary>
        [Description("The RESET pin: any value but 0 resets the chip, 0 lets the pin go")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Reset = 1,
    }
}

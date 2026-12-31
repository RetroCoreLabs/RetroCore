//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Yamaha, YM3812 Application Manual, LSI-2438124, June 1994, Table 2-1 p.6 (A0) and p.23 (status byte), as cited in the YM3812 class; not read again for this list
//   Creative Labs, Sound Blaster Series Hardware Programming Guide, appendix A: FM music also at 388h (status, register) and 389h (data)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The two ports of the AdLib card, by their offset from the base port 388h.
    /// </summary>
    public enum AdLibCardRegister
    {
        /// <summary>
        /// YM3812 status.
        /// </summary>
        [Description("YM3812 status (read) / Register select (write)")]
        [ChipRegisterBits(typeof(AdLibStatusBits), Access = RegisterAccess.ReadWrite)]
        StatusAddress = 0,

        /// <summary>
        /// YM3812 data, for the register selected before.
        /// </summary>
        [Description("YM3812 data, for the register selected before")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Data = 1,
    }

    /// <summary>
    /// The status byte of the YM3812.
    /// </summary>
    [Flags]
    public enum AdLibStatusBits : byte
    {
        /// <summary>
        /// Timer 2 has run out.
        /// </summary>
        [Description("Timer 2 has run out")]
        Timer2 = 1 << 5,

        /// <summary>
        /// Timer 1 has run out.
        /// </summary>
        [Description("Timer 1 has run out")]
        Timer1 = 1 << 6,

        /// <summary>
        /// One of the timers has run out and asks for an interrupt.
        /// </summary>
        [Description("One of the timers has run out and asks for an interrupt")]
        Interrupt = 1 << 7,
    }
}

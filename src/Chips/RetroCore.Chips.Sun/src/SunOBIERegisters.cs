//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, section 5.14 "Ethernet Interface"
//   Intel 210891 LAN Components User's Manual: the 82586 has no register the processor can reach, it is driven through memory
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Ethernet
{
    /// <summary>
    /// The one register of the Ethernet interface with the Intel 82586.
    /// </summary>
    public enum SunOBIERegister
    {
        /// <summary>
        /// Reset, loopback, start signal, interrupt and error.
        /// </summary>
        [Description("Reset, loopback, start signal, interrupt and error")]
        [ChipRegisterBits(typeof(SunOBIEControlBits), Access = RegisterAccess.ReadWrite)]
        ControlStatus = 0x0,
    }

    /// <summary>
    /// Bits of the control and status register.
    /// </summary>
    [Flags]
    public enum SunOBIEControlBits : ushort
    {
        /// <summary>
        /// The Ethernet chip asks for an interrupt (read only).
        /// </summary>
        [Description("The Ethernet chip asks for an interrupt (read only)")]
        Interrupt = 1 << 8,

        /// <summary>
        /// A memory access of the Ethernet chip failed (read only).
        /// </summary>
        [Description("A memory access of the Ethernet chip failed (read only)")]
        Error = 1 << 9,

        /// <summary>
        /// The interrupt reaches the processor.
        /// </summary>
        [Description("The interrupt reaches the processor")]
        InterruptEnable = 1 << 12,

        /// <summary>
        /// Tells the Ethernet chip to look in memory for work.
        /// </summary>
        [Description("Tells the Ethernet chip to look in memory for work")]
        ChannelAttention = 1 << 13,

        /// <summary>
        /// 0 = data come back without going out on the cable.
        /// </summary>
        [Description("0 = data come back without going out on the cable")]
        NoLoopback = 1 << 14,

        /// <summary>
        /// 0 holds the Ethernet chip in reset.
        /// </summary>
        [Description("0 holds the Ethernet chip in reset")]
        NoReset = 1 << 15,
    }
}

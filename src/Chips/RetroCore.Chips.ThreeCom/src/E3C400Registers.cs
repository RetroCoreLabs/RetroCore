//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   3Com, Model 3C400 Multibus Ethernet Controller Reference Manual, May 1982 with addendum October 1982, chapter 4, as cited in E3C400.cs; the manual itself was NOT found again for this list
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.ThreeCom
{
    /// <summary>
    /// The control and status register.
    /// </summary>
    [Flags]
    public enum E3C400CsrBits : ushort
    {
        /// <summary>
        /// PA3-PA0.
        /// </summary>
        [Description("PA3-PA0: which packets the board takes")]
        AddressMode = 15 << 0,

        /// <summary>
        /// JINT.
        /// </summary>
        [Description("JINT: interrupt on a collision")]
        JamInterruptEnable = 1 << 4,

        /// <summary>
        /// TINT.
        /// </summary>
        [Description("TINT: interrupt when the transmit buffer is free")]
        TransmitInterruptEnable = 1 << 5,

        /// <summary>
        /// AINT.
        /// </summary>
        [Description("AINT: interrupt when buffer A holds a packet")]
        BufferAInterruptEnable = 1 << 6,

        /// <summary>
        /// BINT.
        /// </summary>
        [Description("BINT: interrupt when buffer B holds a packet")]
        BufferBInterruptEnable = 1 << 7,

        /// <summary>
        /// RESET.
        /// </summary>
        [Description("RESET: writing 1 resets the board; reads 0")]
        Reset = 1 << 8,

        /// <summary>
        /// RBBA.
        /// </summary>
        [Description("RBBA: buffer B was filled before buffer A")]
        BufferBBeforeA = 1 << 10,

        /// <summary>
        /// AMSW.
        /// </summary>
        [Description("AMSW: the board compares with the address in its address RAM")]
        AddressRamInUse = 1 << 11,

        /// <summary>
        /// JAM.
        /// </summary>
        [Description("JAM: a collision, the software has to set the wait and clear it")]
        Jam = 1 << 12,

        /// <summary>
        /// TBSW.
        /// </summary>
        [Description("TBSW: the transmit buffer belongs to the board, a packet is being sent")]
        TransmitBufferInUse = 1 << 13,

        /// <summary>
        /// ABSW.
        /// </summary>
        [Description("ABSW: receive buffer A belongs to the board")]
        BufferAInUse = 1 << 14,

        /// <summary>
        /// BBSW.
        /// </summary>
        [Description("BBSW: receive buffer B belongs to the board")]
        BufferBInUse = 1 << 15,
    }
}

//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   3Com, Model 3C400 Multibus Ethernet (ME) Controller Reference Manual, 800-0393, May 1982 with the addendum of July 1982,
//   chapter 4 as revised on 27 October 1982: figure 4-2 on page 4-3 (MECSR), figure 4-4 on page 4-6 (receive buffer headers)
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
        /// JINTEN.
        /// </summary>
        [Description("JINTEN: interrupt on a collision")]
        JamInterruptEnable = 1 << 4,

        /// <summary>
        /// TINTEN.
        /// </summary>
        [Description("TINTEN: interrupt while TBSW is 0: the transmit buffer is free")]
        TransmitInterruptEnable = 1 << 5,

        /// <summary>
        /// AINTEN.
        /// </summary>
        [Description("AINTEN: interrupt while ABSW is 0: buffer A holds a packet, or was not given to the board yet")]
        BufferAInterruptEnable = 1 << 6,

        /// <summary>
        /// BINTEN.
        /// </summary>
        [Description("BINTEN: interrupt while BBSW is 0: buffer B holds a packet, or was not given to the board yet")]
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
        [Description("AMSW: the address RAM belongs to the board, until a reset")]
        AddressRamInUse = 1 << 11,

        /// <summary>
        /// JAM.
        /// </summary>
        [Description("JAM: a collision; the software writes the wait to MEBACK, then 1 here to clear it")]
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

    /// <summary>
    /// The header word the board writes in front of a received packet, MEAHDR and MEBHDR.
    /// </summary>
    [Flags]
    public enum E3C400ReceiveStatusBits : ushort
    {
        /// <summary>
        /// First free byte.
        /// </summary>
        [Description("first free byte: offset in the buffer of the first byte after the packet")]
        FirstFreeByte = 0x7FF << 0,

        /// <summary>
        /// Framing error.
        /// </summary>
        [Description("framing error: the packet has an alignment error")]
        FramingError = 1 << 11,

        /// <summary>
        /// Address match, which is 0 for a match (note on page 4-6).
        /// </summary>
        [Description("address match, inverted: 0 when the packet is for the station address, 1 when it is not")]
        NotStationAddress = 1 << 12,

        /// <summary>
        /// Range error.
        /// </summary>
        [Description("range error: the packet is too short or too long")]
        RangeError = 1 << 13,

        /// <summary>
        /// Broadcast, which is 0 for a broadcast (note on page 4-7).
        /// </summary>
        [Description("broadcast, inverted: 0 when the packet is a broadcast, 1 when it is not")]
        NotBroadcast = 1 << 14,

        /// <summary>
        /// FCS error.
        /// </summary>
        [Description("fcs error: the check bytes of the packet are wrong")]
        FcsError = 1 << 15,
    }
}

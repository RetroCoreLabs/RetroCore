//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/am79c90.cpp
//   license:BSD-3-Clause, copyright-holders:Patrick Mackinlay
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
// References:
//   Am79C90 CMOS Local Area Network Controller for Ethernet, sections CSR0 to CSR3
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// Bits of CSR0. Causes and errors are cleared by writing 1.
    /// </summary>
    [Flags]
    public enum Am7990Csr0Bits : ushort
    {
        /// <summary>
        /// Reads the start-up block.
        /// </summary>
        [Description("Reads the start-up block")]
        INIT = 1 << 0,

        /// <summary>
        /// Starts sending and receiving.
        /// </summary>
        [Description("Starts sending and receiving")]
        STRT = 1 << 1,

        /// <summary>
        /// Stops all work on the network and the bus.
        /// </summary>
        [Description("Stops all work on the network and the bus")]
        STOP = 1 << 2,

        /// <summary>
        /// Looks for a packet to send at once.
        /// </summary>
        [Description("Looks for a packet to send at once")]
        TDMD = 1 << 3,

        /// <summary>
        /// The sender is on (read only).
        /// </summary>
        [Description("The sender is on (read only)")]
        TXON = 1 << 4,

        /// <summary>
        /// The receiver is on (read only).
        /// </summary>
        [Description("The receiver is on (read only)")]
        RXON = 1 << 5,

        /// <summary>
        /// Interrupts are allowed.
        /// </summary>
        [Description("Interrupts are allowed")]
        INEA = 1 << 6,

        /// <summary>
        /// An interrupt is being asked for (read only).
        /// </summary>
        [Description("An interrupt is being asked for (read only)")]
        INTR = 1 << 7,

        /// <summary>
        /// The start-up block has been read.
        /// </summary>
        [Description("The start-up block has been read")]
        IDON = 1 << 8,

        /// <summary>
        /// A packet has been sent.
        /// </summary>
        [Description("A packet has been sent")]
        TINT = 1 << 9,

        /// <summary>
        /// A packet has been received.
        /// </summary>
        [Description("A packet has been received")]
        RINT = 1 << 10,

        /// <summary>
        /// Memory did not answer.
        /// </summary>
        [Description("Memory did not answer")]
        MERR = 1 << 11,

        /// <summary>
        /// A packet was lost: no free buffer.
        /// </summary>
        [Description("A packet was lost: no free buffer")]
        MISS = 1 << 12,

        /// <summary>
        /// No collision test signal after a packet.
        /// </summary>
        [Description("No collision test signal after a packet")]
        CERR = 1 << 13,

        /// <summary>
        /// A packet was too long to send.
        /// </summary>
        [Description("A packet was too long to send")]
        BABL = 1 << 14,

        /// <summary>
        /// One of the four errors above (read only).
        /// </summary>
        [Description("One of the four errors above (read only)")]
        ERR = 1 << 15,
    }

    /// <summary>
    /// Bits of CSR1.
    /// </summary>
    [Flags]
    public enum Am7990Csr1Bits : ushort
    {
        /// <summary>
        /// Address bits 15 to 0; bit 0 must be 0.
        /// </summary>
        [Description("Address bits 15 to 0; bit 0 must be 0")]
        AddressLow = 0xFFFF,
    }

    /// <summary>
    /// Bits of CSR2.
    /// </summary>
    [Flags]
    public enum Am7990Csr2Bits : ushort
    {
        /// <summary>
        /// Address bits 23 to 16.
        /// </summary>
        [Description("Address bits 23 to 16")]
        AddressHigh = 0x00FF,
    }

    /// <summary>
    /// Bits of CSR3; the data sheet has no others.
    /// </summary>
    [Flags]
    public enum Am7990Csr3Bits : ushort
    {
        /// <summary>
        /// What the two byte pins mean.
        /// </summary>
        [Description("What the two byte pins mean")]
        ByteControl = 1 << 0,

        /// <summary>
        /// Shape of the address strobe.
        /// </summary>
        [Description("Shape of the address strobe")]
        AddressStrobe = 1 << 1,

        /// <summary>
        /// Data bytes are swapped, for processors that put the high byte first.
        /// </summary>
        [Description("Data bytes are swapped, for processors that put the high byte first")]
        ByteSwap = 1 << 2,
    }
}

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

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Amd
{
    internal enum LANCERegisters
    {
        RegisterDataPort = 0,      // RDP - 0xEF00A0
        RegisterAddressPort = 2    // RAP - 0xEF00A2
    }

    /// <summary>
    /// LANCE logical CSR registers (CSR0..3), selected indirectly via the RAP
    /// (Register Address Port) and read/written through the RDP. Each CSR is
    /// 16-bit — see <see cref="ChipIndirectRegisterMapAttribute.RegisterWidthBytes"/>.
    /// </summary>
    public enum CSRAddress
    {
        /// <summary>CSR0 — control and status (start/stop/init + interrupt flags).</summary>
        [System.ComponentModel.Description("State, start and stop, interrupts and errors")]
        [ChipRegisterBits(typeof(Am7990Csr0Bits), Access = RegisterAccess.ReadWrite)]
        CSR0 = 0,
        /// <summary>CSR1 — initialisation-block address, low word.</summary>
        [System.ComponentModel.Description("Address of the start-up block in memory, bits 15 to 0")]
        [ChipRegisterBits(typeof(Am7990Csr1Bits), Access = RegisterAccess.ReadWrite)]
        CSR1 = 1,
        /// <summary>CSR2 — initialisation-block address, high bits.</summary>
        [System.ComponentModel.Description("Address of the start-up block in memory, bits 23 to 16")]
        [ChipRegisterBits(typeof(Am7990Csr2Bits), Access = RegisterAccess.ReadWrite)]
        CSR2 = 2,
        /// <summary>CSR3 — bus master interface + interrupt masks.</summary>
        [System.ComponentModel.Description("How the chip uses the bus")]
        [ChipRegisterBits(typeof(Am7990Csr3Bits), Access = RegisterAccess.ReadWrite)]
        CSR3 = 3
    }

    /// <summary>
    /// CSR0 (Control and Status Register 0) bit definitions for AMD Am7990 LANCE.
    /// </summary>
    /// <remarks>
    /// Main control register for chip operation and interrupt status.
    /// </remarks>
    [Flags]
    public enum CSR0Flags : ushort
    {
        /// <summary>Initialize - starts initialization sequence.</summary>
        INIT = 1 << 0,

        /// <summary>Start - enables transmitter and receiver.</summary>
        STRT = 1 << 1,

        /// <summary>Stop - disables all activity.</summary>
        STOP = 1 << 2,

        /// <summary>Transmit Demand - request immediate transmit poll.</summary>
        TDMD = 1 << 3,

        /// <summary>Transmitter On - read-only status.</summary>
        TXON = 1 << 4,

        /// <summary>Receiver On - read-only status.</summary>
        RXON = 1 << 5,

        /// <summary>Interrupt Enable - master interrupt enable.</summary>
        INEA = 1 << 6,

        /// <summary>Interrupt Flag - set when any interrupt pending.</summary>
        INTR = 1 << 7,

        /// <summary>Initialization Done - set when init complete.</summary>
        IDON = 1 << 8,

        /// <summary>Transmit Interrupt - packet transmitted.</summary>
        TINT = 1 << 9,

        /// <summary>Receive Interrupt - packet received.</summary>
        RINT = 1 << 10,

        /// <summary>Memory Error - DMA bus error.</summary>
        MERR = 1 << 11,

        /// <summary>Missed Packet - no receive buffer available.</summary>
        MISS = 1 << 12,

        /// <summary>Collision Error - late collision detected.</summary>
        CERR = 1 << 13,

        /// <summary>Babble - transmitter timeout (more than 1518 bytes).</summary>
        BABL = 1 << 14,

        /// <summary>Error - set when any error bit is active (bit 15).</summary>
        ERR = 1 << 15,

        /// <summary>Mask for all interrupt-causing flags.</summary>
        ANY_INTR = BABL | MISS | MERR | RINT | TINT | IDON,

        /// <summary>Mask for all error flags.</summary>
        ANY_ERR = BABL | CERR | MISS | MERR
    }

    /// <summary>
    /// CSR3 (Bus Master Interface and Interrupt Masks) bit definitions for AMD Am7990 LANCE.
    /// </summary>
    /// <remarks>
    /// Controls byte order, ALE timing for DMA transfers, and interrupt masking.
    /// </remarks>
    [Flags]
    public enum CSR3Flags : ushort
    {
        /// <summary>Byte Control - controls byte lane for 8-bit DMA.</summary>
        BCON = 1 << 0,

        /// <summary>ALE Control - ALE signal timing.</summary>
        ACON = 1 << 1,

        /// <summary>Byte Swap - swaps byte order for big-endian systems.</summary>
        BSWP = 1 << 2,

        /// <summary>Initialization Done Mask - masks IDON interrupt.</summary>
        IDONM = 1 << 8,

        /// <summary>Transmit Interrupt Mask - masks TINT interrupt.</summary>
        TINTM = 1 << 9,

        /// <summary>Receive Interrupt Mask - masks RINT interrupt.</summary>
        RINTM = 1 << 10,

        /// <summary>Memory Error Mask - masks MERR interrupt.</summary>
        MERRM = 1 << 11,

        /// <summary>Missed Packet Mask - masks MISS interrupt.</summary>
        MISSM = 1 << 12,

        /// <summary>Collision Error Mask - masks CERR interrupt.</summary>
        CERRM = 1 << 13,

        /// <summary>Babble Mask - masks BABL interrupt.</summary>
        BABLM = 1 << 14,

        /// <summary>Valid bits mask for lower control bits.</summary>
        MASK = 0x0007
    }

    /// <summary>
    /// Mode register flags from the LANCE initialization block.
    /// </summary>
    /// <remarks>
    /// Controls receiver/transmitter enable, loopback, and promiscuous mode.
    /// </remarks>
    [Flags]
    internal enum ModeFlags : ushort
    {
        /// <summary>Disable the receiver.</summary>
        DRX = 1 << 0,

        /// <summary>Disable the transmitter.</summary>
        DTX = 1 << 1,

        /// <summary>Loopback mode.</summary>
        LOOP = 1 << 2,

        /// <summary>Disable transmit CRC generation.</summary>
        DTCR = 1 << 3,

        /// <summary>Force collision (for testing).</summary>
        COLL = 1 << 4,

        /// <summary>Disable retry on collision.</summary>
        DRTY = 1 << 5,

        /// <summary>Internal loopback (no external connection).</summary>
        INTL = 1 << 6,

        /// <summary>Enable modified back-off algorithm (C-LANCE only).</summary>
        EMBA = 1 << 7,

        /// <summary>Promiscuous mode - receive all packets.</summary>
        PROM = 1 << 15
    }

    /// <summary>
    /// Transmit Message Descriptor 1 (TMD1) flags for AMD Am7990 LANCE.
    /// </summary>
    /// <remarks>
    /// Packet boundary, ownership, and error status for transmit ring.
    /// </remarks>
    [Flags]
    internal enum TMD1Flags : ushort
    {
        /// <summary>High order address bits (bits 0-7).</summary>
        HADR = 0x00FF,

        /// <summary>End of packet - last buffer of packet.</summary>
        ENP = 1 << 8,

        /// <summary>Start of packet - first buffer of packet.</summary>
        STP = 1 << 9,

        /// <summary>Deferred - transmission deferred due to traffic.</summary>
        DEF = 1 << 10,

        /// <summary>One retry was needed.</summary>
        ONE = 1 << 11,

        /// <summary>More than one retry was needed.</summary>
        MORE = 1 << 12,

        /// <summary>Append FCS (C-LANCE only).</summary>
        ADD_FCS = 1 << 13,

        /// <summary>Error occurred during transmission.</summary>
        ERR = 1 << 14,

        /// <summary>Owned by LANCE - LANCE can use this descriptor.</summary>
        OWN = 1 << 15
    }

    /// <summary>
    /// Transmit Message Descriptor 3 (TMD3) flags for AMD Am7990 LANCE.
    /// </summary>
    /// <remarks>
    /// Transmit error details including retry, carrier loss, and underflow.
    /// </remarks>
    [Flags]
    internal enum TMD3Flags : ushort
    {
        /// <summary>Time Domain Reflectometry count (bits 0-9).</summary>
        TDR = 0x03FF,

        /// <summary>Retry error - maximum retries exceeded.</summary>
        RTRY = 1 << 10,

        /// <summary>Loss of carrier during transmission.</summary>
        LCAR = 1 << 11,

        /// <summary>Late collision detected.</summary>
        LCOL = 1 << 12,

        /// <summary>Underflow error - FIFO underrun.</summary>
        UFLO = 1 << 14,

        /// <summary>Buffer error - no ENP with OWN=0 in next descriptor.</summary>
        BUFF = 1 << 15
    }

    /// <summary>
    /// Receive Message Descriptor 1 (RMD1) flags for AMD Am7990 LANCE.
    /// </summary>
    /// <remarks>
    /// Packet boundary, ownership, and error status for receive ring.
    /// </remarks>
    [Flags]
    internal enum RMD1Flags : ushort
    {
        /// <summary>High order address bits (bits 0-7).</summary>
        HADR = 0x00FF,

        /// <summary>End of packet - last buffer of packet.</summary>
        ENP = 1 << 8,

        /// <summary>Start of packet - first buffer of packet.</summary>
        STP = 1 << 9,

        /// <summary>Buffer error - no buffer available.</summary>
        BUFF = 1 << 10,

        /// <summary>CRC error in received packet.</summary>
        CRC = 1 << 11,

        /// <summary>Overflow error - FIFO overrun.</summary>
        OFLO = 1 << 12,

        /// <summary>Framing error - non-integer number of bytes.</summary>
        FRAM = 1 << 13,

        /// <summary>Error occurred during reception.</summary>
        ERR = 1 << 14,

        /// <summary>Owned by LANCE - LANCE can use this descriptor.</summary>
        OWN = 1 << 15
    }

    /// <summary>
    /// Receive Message Descriptor 3 (RMD3) - message byte count mask.
    /// </summary>
    internal enum RMD3Flags : ushort
    {
        /// <summary>Message byte count (bits 0-11).</summary>
        MCNT = 0x0FFF
    }
}

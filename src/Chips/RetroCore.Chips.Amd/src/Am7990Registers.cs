//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Am7990 LANCE Technical Manual (AMD, 1986), section 1.9.2
//   Am79C90 CMOS Local Area Network Controller for Ethernet, sections CSR0 to CSR3
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// LANCE logical CSR registers (CSR0..3), selected indirectly via the RAP
    /// (Register Address Port) and read/written through the RDP. Each CSR is
    /// 16-bit — see <see cref="ChipIndirectRegisterMapAttribute.RegisterWidthBytes"/>.
    /// </summary>
    public enum CSRAddress
    {
        /// <summary>
        /// CSR0 — control and status (start/stop/init + interrupt flags).
        /// </summary>
        [Description("State, start and stop, interrupts and errors")]
        [ChipRegisterBits(typeof(Am7990Csr0Bits), Access = RegisterAccess.ReadWrite)]
        CSR0 = 0,

        /// <summary>
        /// CSR1 — initialisation-block address, low word.
        /// </summary>
        [Description("Address of the start-up block in memory, bits 15 to 0")]
        [ChipRegisterBits(typeof(Am7990Csr1Bits), Access = RegisterAccess.ReadWrite)]
        CSR1 = 1,

        /// <summary>
        /// CSR2 — initialisation-block address, high bits.
        /// </summary>
        [Description("Address of the start-up block in memory, bits 23 to 16")]
        [ChipRegisterBits(typeof(Am7990Csr2Bits), Access = RegisterAccess.ReadWrite)]
        CSR2 = 2,

        /// <summary>
        /// CSR3 — bus master interface.
        /// </summary>
        [Description("How the chip uses the bus")]
        [ChipRegisterBits(typeof(Am7990Csr3Bits), Access = RegisterAccess.ReadWrite)]
        CSR3 = 3
    }

    /// <summary>
    /// Bits of CSR0. Causes and errors are cleared by writing 1.
    /// </summary>
    [Flags]
    public enum Am7990Csr0Bits : ushort
    {
        /// <summary>
        /// Initialize: reads the initialization block. The chip must be stopped; the bit clears STOP.
        /// </summary>
        [Description("Reads the start-up block")]
        INIT = 1 << 0,

        /// <summary>
        /// Start: turns the receiver and the transmitter on, unless DRX or DTX in MODE says no. The bit clears STOP.
        /// </summary>
        [Description("Starts sending and receiving")]
        STRT = 1 << 1,

        /// <summary>
        /// Stop: ends all work and clears the chip, as the RESET pin does. It wins over INIT and STRT.
        /// </summary>
        [Description("Stops all work on the network and the bus")]
        STOP = 1 << 2,

        /// <summary>
        /// Transmit demand: the chip looks at the transmit ring at once and not at the next 1.6 ms poll. Cleared when it has looked.
        /// </summary>
        [Description("Looks for a packet to send at once")]
        TDMD = 1 << 3,

        /// <summary>
        /// Transmitter on (read only). A memory error or a buffer error while sending turns it off.
        /// </summary>
        [Description("The sender is on (read only)")]
        TXON = 1 << 4,

        /// <summary>
        /// Receiver on (read only). A memory error turns it off.
        /// </summary>
        [Description("The receiver is on (read only)")]
        RXON = 1 << 5,

        /// <summary>
        /// Interrupt enable: lets INTR out on the interrupt pin. It cannot be set while STOP is set.
        /// </summary>
        [Description("Interrupts are allowed")]
        INEA = 1 << 6,

        /// <summary>
        /// Interrupt flag (read only): one of BABL, MISS, MERR, RINT, TINT and IDON is set.
        /// </summary>
        [Description("An interrupt is being asked for (read only)")]
        INTR = 1 << 7,

        /// <summary>
        /// Initialization done: the initialization block has been read.
        /// </summary>
        [Description("The start-up block has been read")]
        IDON = 1 << 8,

        /// <summary>
        /// Transmitter interrupt: the last buffer of a packet was sent, or sending stopped on an error.
        /// </summary>
        [Description("A packet has been sent")]
        TINT = 1 << 9,

        /// <summary>
        /// Receiver interrupt: the ring entry of the last buffer of a packet has been written.
        /// </summary>
        [Description("A packet has been received")]
        RINT = 1 << 10,

        /// <summary>
        /// Memory error: READY did not come within 25.6 us. The receiver and the transmitter go off.
        /// </summary>
        [Description("Memory did not answer")]
        MERR = 1 << 11,

        /// <summary>
        /// Missed packet: a packet came and the chip owned no buffer for it.
        /// </summary>
        [Description("A packet was lost: no free buffer")]
        MISS = 1 << 12,

        /// <summary>
        /// Collision error: no collision test signal within 2 us after a packet was sent. It asks for no interrupt.
        /// </summary>
        [Description("No collision test signal after a packet")]
        CERR = 1 << 13,

        /// <summary>
        /// Babble: more bytes were sent than the longest packet has.
        /// </summary>
        [Description("A packet was too long to send")]
        BABL = 1 << 14,

        /// <summary>
        /// Error (read only): one of BABL, CERR, MISS and MERR is set.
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
        IADR = 0xFFFF,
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
        IADR = 0x00FF,
    }

    /// <summary>
    /// Bits of CSR3; the data sheet has no others.
    /// </summary>
    [Flags]
    public enum Am7990Csr3Bits : ushort
    {
        /// <summary>
        /// Byte control. 0: pins 15, 16 and 17 are BM0, BM1 and HOLD. 1: they are BYTE, BUSAKO and BUSRQ.
        /// </summary>
        [Description("What the two byte pins mean")]
        BCON = 1 << 0,

        /// <summary>
        /// ALE control. 0: the address strobe is high when asserted. 1: it is low.
        /// </summary>
        [Description("Shape of the address strobe")]
        ACON = 1 << 1,

        /// <summary>
        /// Byte swap. 1: the byte at an even address is on data lines 15 to 8. Packet data only; the initialization block and the
        /// descriptor rings are never swapped.
        /// </summary>
        [Description("Data bytes are swapped, for processors that put the high byte first")]
        BSWP = 1 << 2,
    }
}

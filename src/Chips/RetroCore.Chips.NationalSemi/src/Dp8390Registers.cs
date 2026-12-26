//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// The DP8390's registers as the chip browser reads them: the number is the register page
    /// times 16 plus the register address RA0-RA3, and the name is what a READ of that address
    /// on that page returns (DP8390D data sheet section 10.2, pages 17-18).
    /// </summary>
    /// <remarks>
    /// The chip has 16 register addresses and the page select bits PS1 and PS0 of the command
    /// register choose which of three pages they reach, so the bus offset alone does not pick a
    /// register. Registers that can only be written (TBCR, RSAR, RBCR) have no entry: no page
    /// reads them back. Page 2 addresses 06h and 07h (the address counter) are not modelled and
    /// have no entry either.
    /// </remarks>
    public enum Dp8390Register
    {
        /// <summary>
        /// Command register, page 0 address 00h (the same register on every page).
        /// </summary>
        [System.ComponentModel.Description("Command register: page select, remote DMA command, transmit, start, stop")]
        [ChipRegisterBits(typeof(Dp8390CommandBits), Access = RegisterAccess.ReadWrite)]
        Cr = 0x00,

        /// <summary>
        /// Current local DMA address, low byte (page 0, 01h, read).
        /// </summary>
        [System.ComponentModel.Description("CLDA0: current local DMA address, bits 7-0")]
        Clda0 = 0x01,

        /// <summary>
        /// Current local DMA address, high byte (page 0, 02h, read).
        /// </summary>
        [System.ComponentModel.Description("CLDA1: current local DMA address, bits 15-8")]
        Clda1 = 0x02,

        /// <summary>
        /// Boundary pointer (page 0, 03h).
        /// </summary>
        [System.ComponentModel.Description("BNRY: boundary pointer, the receive ring page the host has not read yet")]
        Bnry = 0x03,

        /// <summary>
        /// Transmit status register (page 0, 04h, read).
        /// </summary>
        [System.ComponentModel.Description("TSR: transmit status of the last transmission")]
        [ChipRegisterBits(typeof(Dp8390TransmitStatusBits), Access = RegisterAccess.ReadOnly)]
        Tsr = 0x04,

        /// <summary>
        /// Number of collisions register (page 0, 05h, read).
        /// </summary>
        [System.ComponentModel.Description("NCR: collisions during the last transmission")]
        Ncr = 0x05,

        /// <summary>
        /// FIFO (page 0, 06h, read; only in loopback).
        /// </summary>
        [System.ComponentModel.Description("FIFO: the last 8 bytes of a loopback packet; a read advances the FIFO")]
        [ChipRegisterBits(typeof(Dp8390NoBits), Access = RegisterAccess.ReadHasSideEffects)]
        Fifo = 0x06,

        /// <summary>
        /// Interrupt status register (page 0, 07h).
        /// </summary>
        [System.ComponentModel.Description("ISR: interrupt status; a 1 written to a bit clears it")]
        [ChipRegisterBits(typeof(Dp8390InterruptBits), Access = RegisterAccess.ReadWrite)]
        Isr = 0x07,

        /// <summary>
        /// Current remote DMA address, low byte (page 0, 08h, read).
        /// </summary>
        [System.ComponentModel.Description("CRDA0: current remote DMA address, bits 7-0")]
        Crda0 = 0x08,

        /// <summary>
        /// Current remote DMA address, high byte (page 0, 09h, read).
        /// </summary>
        [System.ComponentModel.Description("CRDA1: current remote DMA address, bits 15-8")]
        Crda1 = 0x09,

        /// <summary>
        /// Receive status register (page 0, 0Ch, read).
        /// </summary>
        [System.ComponentModel.Description("RSR: receive status of the last packet")]
        [ChipRegisterBits(typeof(Dp8390ReceiveStatusBits), Access = RegisterAccess.ReadOnly)]
        Rsr = 0x0C,

        /// <summary>
        /// Tally counter 0, frame alignment errors (page 0, 0Dh, read).
        /// </summary>
        [System.ComponentModel.Description("CNTR0: frame alignment error tally; a read clears it")]
        [ChipRegisterBits(typeof(Dp8390NoBits), Access = RegisterAccess.ReadHasSideEffects)]
        Cntr0 = 0x0D,

        /// <summary>
        /// Tally counter 1, CRC errors (page 0, 0Eh, read).
        /// </summary>
        [System.ComponentModel.Description("CNTR1: CRC error tally; a read clears it")]
        [ChipRegisterBits(typeof(Dp8390NoBits), Access = RegisterAccess.ReadHasSideEffects)]
        Cntr1 = 0x0E,

        /// <summary>
        /// Tally counter 2, missed packets (page 0, 0Fh, read).
        /// </summary>
        [System.ComponentModel.Description("CNTR2: missed packet tally; a read clears it")]
        [ChipRegisterBits(typeof(Dp8390NoBits), Access = RegisterAccess.ReadHasSideEffects)]
        Cntr2 = 0x0F,

        /// <summary>
        /// Physical address register 0 (page 1, 01h).
        /// </summary>
        [System.ComponentModel.Description("PAR0: station address, first byte")]
        Par0 = 0x11,

        /// <summary>
        /// Physical address register 1 (page 1, 02h).
        /// </summary>
        [System.ComponentModel.Description("PAR1: station address, second byte")]
        Par1 = 0x12,

        /// <summary>
        /// Physical address register 2 (page 1, 03h).
        /// </summary>
        [System.ComponentModel.Description("PAR2: station address, third byte")]
        Par2 = 0x13,

        /// <summary>
        /// Physical address register 3 (page 1, 04h).
        /// </summary>
        [System.ComponentModel.Description("PAR3: station address, fourth byte")]
        Par3 = 0x14,

        /// <summary>
        /// Physical address register 4 (page 1, 05h).
        /// </summary>
        [System.ComponentModel.Description("PAR4: station address, fifth byte")]
        Par4 = 0x15,

        /// <summary>
        /// Physical address register 5 (page 1, 06h).
        /// </summary>
        [System.ComponentModel.Description("PAR5: station address, sixth byte")]
        Par5 = 0x16,

        /// <summary>
        /// Current page register (page 1, 07h).
        /// </summary>
        [System.ComponentModel.Description("CURR: the receive ring page the next packet goes to")]
        Curr = 0x17,

        /// <summary>
        /// Multicast address register 0 (page 1, 08h).
        /// </summary>
        [System.ComponentModel.Description("MAR0: multicast filter bits 7-0")]
        Mar0 = 0x18,

        /// <summary>
        /// Multicast address register 1 (page 1, 09h).
        /// </summary>
        [System.ComponentModel.Description("MAR1: multicast filter bits 15-8")]
        Mar1 = 0x19,

        /// <summary>
        /// Multicast address register 2 (page 1, 0Ah).
        /// </summary>
        [System.ComponentModel.Description("MAR2: multicast filter bits 23-16")]
        Mar2 = 0x1A,

        /// <summary>
        /// Multicast address register 3 (page 1, 0Bh).
        /// </summary>
        [System.ComponentModel.Description("MAR3: multicast filter bits 31-24")]
        Mar3 = 0x1B,

        /// <summary>
        /// Multicast address register 4 (page 1, 0Ch).
        /// </summary>
        [System.ComponentModel.Description("MAR4: multicast filter bits 39-32")]
        Mar4 = 0x1C,

        /// <summary>
        /// Multicast address register 5 (page 1, 0Dh).
        /// </summary>
        [System.ComponentModel.Description("MAR5: multicast filter bits 47-40")]
        Mar5 = 0x1D,

        /// <summary>
        /// Multicast address register 6 (page 1, 0Eh).
        /// </summary>
        [System.ComponentModel.Description("MAR6: multicast filter bits 55-48")]
        Mar6 = 0x1E,

        /// <summary>
        /// Multicast address register 7 (page 1, 0Fh).
        /// </summary>
        [System.ComponentModel.Description("MAR7: multicast filter bits 63-56")]
        Mar7 = 0x1F,

        /// <summary>
        /// Page start register read back (page 2, 01h).
        /// </summary>
        [System.ComponentModel.Description("PSTART: first page of the receive ring")]
        Pstart = 0x21,

        /// <summary>
        /// Page stop register read back (page 2, 02h).
        /// </summary>
        [System.ComponentModel.Description("PSTOP: the page after the last page of the receive ring")]
        Pstop = 0x22,

        /// <summary>
        /// Remote next packet pointer (page 2, 03h).
        /// </summary>
        [System.ComponentModel.Description("Remote next packet pointer: the page the send packet command moves BNRY to")]
        RemoteNextPacket = 0x23,

        /// <summary>
        /// Transmit page start register read back (page 2, 04h).
        /// </summary>
        [System.ComponentModel.Description("TPSR: first page of the packet to transmit")]
        Tpsr = 0x24,

        /// <summary>
        /// Local next packet pointer (page 2, 05h).
        /// </summary>
        [System.ComponentModel.Description("Local next packet pointer: the page after the last received packet")]
        LocalNextPacket = 0x25,

        /// <summary>
        /// Receive configuration register read back (page 2, 0Ch).
        /// </summary>
        [System.ComponentModel.Description("RCR: what the receiver accepts")]
        [ChipRegisterBits(typeof(Dp8390ReceiveConfigBits), Access = RegisterAccess.ReadOnly)]
        Rcr = 0x2C,

        /// <summary>
        /// Transmit configuration register read back (page 2, 0Dh).
        /// </summary>
        [System.ComponentModel.Description("TCR: CRC, loopback mode, auto transmit disable, collision offset")]
        [ChipRegisterBits(typeof(Dp8390TransmitConfigBits), Access = RegisterAccess.ReadOnly)]
        Tcr = 0x2D,

        /// <summary>
        /// Data configuration register read back (page 2, 0Eh).
        /// </summary>
        [System.ComponentModel.Description("DCR: byte or word transfers, byte order, loopback select, send packet enable, FIFO threshold")]
        [ChipRegisterBits(typeof(Dp8390DataConfigBits), Access = RegisterAccess.ReadOnly)]
        Dcr = 0x2E,

        /// <summary>
        /// Interrupt mask register read back (page 2, 0Fh).
        /// </summary>
        [System.ComponentModel.Description("IMR: which interrupt status bits drive the INT pin")]
        [ChipRegisterBits(typeof(Dp8390InterruptBits), Access = RegisterAccess.ReadOnly)]
        Imr = 0x2F,
    }

    /// <summary>
    /// An empty bit enum, for registers that hold a number but need an access mark.
    /// </summary>
    [Flags]
    public enum Dp8390NoBits : byte
    {
        /// <summary>
        /// No bits.
        /// </summary>
        None = 0,
    }

    /// <summary>
    /// Command register (CR) bits (data sheet page 19).
    /// </summary>
    [Flags]
    public enum Dp8390CommandBits : byte
    {
        /// <summary>
        /// STP: stop, software reset.
        /// </summary>
        [System.ComponentModel.Description("STP: stop; the chip goes offline once a packet on the wire is finished")]
        Stop = 1 << 0,

        /// <summary>
        /// STA: start.
        /// </summary>
        [System.ComponentModel.Description("STA: start; the chip leaves the reset state")]
        Start = 1 << 1,

        /// <summary>
        /// TXP: transmit packet.
        /// </summary>
        [System.ComponentModel.Description("TXP: transmit the packet TPSR and TBCR point at; clears itself when done")]
        TransmitPacket = 1 << 2,

        /// <summary>
        /// RD0: remote DMA command bit 0.
        /// </summary>
        [System.ComponentModel.Description("RD0: remote DMA command bit 0 (001 read, 010 write, 011 send packet)")]
        RemoteDma0 = 1 << 3,

        /// <summary>
        /// RD1: remote DMA command bit 1.
        /// </summary>
        [System.ComponentModel.Description("RD1: remote DMA command bit 1")]
        RemoteDma1 = 1 << 4,

        /// <summary>
        /// RD2: abort or complete remote DMA.
        /// </summary>
        [System.ComponentModel.Description("RD2: abort or complete remote DMA")]
        RemoteDma2 = 1 << 5,

        /// <summary>
        /// PS0: page select bit 0.
        /// </summary>
        [System.ComponentModel.Description("PS0: register page select bit 0")]
        PageSelect0 = 1 << 6,

        /// <summary>
        /// PS1: page select bit 1.
        /// </summary>
        [System.ComponentModel.Description("PS1: register page select bit 1")]
        PageSelect1 = 1 << 7,
    }

    /// <summary>
    /// Interrupt status (ISR) and interrupt mask (IMR) bits (data sheet pages 20-21). The mask
    /// register has the same layout with bit 7 reserved.
    /// </summary>
    [Flags]
    public enum Dp8390InterruptBits : byte
    {
        /// <summary>
        /// PRX: packet received.
        /// </summary>
        [System.ComponentModel.Description("PRX: a packet was received with no errors")]
        PacketReceived = 1 << 0,

        /// <summary>
        /// PTX: packet transmitted.
        /// </summary>
        [System.ComponentModel.Description("PTX: a packet was transmitted with no errors")]
        PacketTransmitted = 1 << 1,

        /// <summary>
        /// RXE: receive error.
        /// </summary>
        [System.ComponentModel.Description("RXE: a packet had a CRC or alignment error, a FIFO overrun, or was missed")]
        ReceiveError = 1 << 2,

        /// <summary>
        /// TXE: transmit error.
        /// </summary>
        [System.ComponentModel.Description("TXE: a transmission was aborted (excessive collisions or FIFO underrun)")]
        TransmitError = 1 << 3,

        /// <summary>
        /// OVW: overwrite warning.
        /// </summary>
        [System.ComponentModel.Description("OVW: the receive ring is full; the local DMA reached BNRY")]
        Overwrite = 1 << 4,

        /// <summary>
        /// CNT: counter overflow.
        /// </summary>
        [System.ComponentModel.Description("CNT: the top bit of a tally counter is set")]
        CounterOverflow = 1 << 5,

        /// <summary>
        /// RDC: remote DMA complete.
        /// </summary>
        [System.ComponentModel.Description("RDC: the remote DMA transfer is complete")]
        RemoteDmaComplete = 1 << 6,

        /// <summary>
        /// RST: reset status (never drives INT).
        /// </summary>
        [System.ComponentModel.Description("RST: the chip is in the reset state, or the receive ring overflowed (no interrupt)")]
        Reset = 1 << 7,
    }

    /// <summary>
    /// Data configuration register (DCR) bits (data sheet page 22).
    /// </summary>
    [Flags]
    public enum Dp8390DataConfigBits : byte
    {
        /// <summary>
        /// WTS: word transfer select.
        /// </summary>
        [System.ComponentModel.Description("WTS: 1 = word-wide DMA transfers, 0 = byte-wide")]
        WordTransfer = 1 << 0,

        /// <summary>
        /// BOS: byte order select.
        /// </summary>
        [System.ComponentModel.Description("BOS: 1 = 68000 byte order in word mode, 0 = 8086 byte order")]
        ByteOrder = 1 << 1,

        /// <summary>
        /// LAS: long address select.
        /// </summary>
        [System.ComponentModel.Description("LAS: 1 = single 32-bit DMA address, 0 = two 16-bit DMA channels")]
        LongAddress = 1 << 2,

        /// <summary>
        /// LS: loopback select.
        /// </summary>
        [System.ComponentModel.Description("LS: 0 = loopback selected (with TCR LB1 LB0), 1 = normal operation")]
        LoopbackSelect = 1 << 3,

        /// <summary>
        /// AR: auto-initialize remote.
        /// </summary>
        [System.ComponentModel.Description("AR: 1 = the send packet command is carried out")]
        AutoRemote = 1 << 4,

        /// <summary>
        /// FT0: FIFO threshold bit 0.
        /// </summary>
        [System.ComponentModel.Description("FT0: FIFO threshold bit 0")]
        FifoThreshold0 = 1 << 5,

        /// <summary>
        /// FT1: FIFO threshold bit 1.
        /// </summary>
        [System.ComponentModel.Description("FT1: FIFO threshold bit 1 (00 = 2 bytes, 01 = 4, 10 = 8, 11 = 12)")]
        FifoThreshold1 = 1 << 6,
    }

    /// <summary>
    /// Transmit configuration register (TCR) bits (data sheet page 23).
    /// </summary>
    [Flags]
    public enum Dp8390TransmitConfigBits : byte
    {
        /// <summary>
        /// CRC: inhibit CRC.
        /// </summary>
        [System.ComponentModel.Description("CRC: 1 = the transmitter appends no CRC")]
        InhibitCrc = 1 << 0,

        /// <summary>
        /// LB0: loopback control bit 0.
        /// </summary>
        [System.ComponentModel.Description("LB0: loopback mode bit 0 (01 internal, 10 through the SNI, 11 to the coax)")]
        Loopback0 = 1 << 1,

        /// <summary>
        /// LB1: loopback control bit 1.
        /// </summary>
        [System.ComponentModel.Description("LB1: loopback mode bit 1")]
        Loopback1 = 1 << 2,

        /// <summary>
        /// ATD: auto transmit disable.
        /// </summary>
        [System.ComponentModel.Description("ATD: a multicast hashing to bit 62 stops the transmitter, one to bit 63 starts it")]
        AutoTransmitDisable = 1 << 3,

        /// <summary>
        /// OFST: collision offset enable.
        /// </summary>
        [System.ComponentModel.Description("OFST: low priority backoff after a collision")]
        CollisionOffset = 1 << 4,
    }

    /// <summary>
    /// Transmit status register (TSR) bits (data sheet page 24).
    /// </summary>
    [Flags]
    public enum Dp8390TransmitStatusBits : byte
    {
        /// <summary>
        /// PTX: packet transmitted.
        /// </summary>
        [System.ComponentModel.Description("PTX: transmitted without excessive collisions or FIFO underrun")]
        PacketTransmitted = 1 << 0,

        /// <summary>
        /// Bit 1: reserved in the DP8390D data sheet.
        /// </summary>
        [System.ComponentModel.Description("Bit 1: reserved in the DP8390D data sheet; set in every result table on pages 31-32")]
        Bit1 = 1 << 1,

        /// <summary>
        /// COL: transmit collided.
        /// </summary>
        [System.ComponentModel.Description("COL: the transmission collided at least once")]
        Collided = 1 << 2,

        /// <summary>
        /// ABT: transmit aborted.
        /// </summary>
        [System.ComponentModel.Description("ABT: aborted after 16 collisions")]
        Aborted = 1 << 3,

        /// <summary>
        /// CRS: carrier sense lost.
        /// </summary>
        [System.ComponentModel.Description("CRS: carrier was lost during the transmission")]
        CarrierLost = 1 << 4,

        /// <summary>
        /// FU: FIFO underrun.
        /// </summary>
        [System.ComponentModel.Description("FU: FIFO underrun")]
        FifoUnderrun = 1 << 5,

        /// <summary>
        /// CDH: CD heartbeat failure.
        /// </summary>
        [System.ComponentModel.Description("CDH: the transceiver sent no collision heartbeat after the packet")]
        HeartbeatFailure = 1 << 6,

        /// <summary>
        /// OWC: out of window collision.
        /// </summary>
        [System.ComponentModel.Description("OWC: a collision after the slot time")]
        OutOfWindowCollision = 1 << 7,
    }

    /// <summary>
    /// Receive configuration register (RCR) bits (data sheet page 25).
    /// </summary>
    [Flags]
    public enum Dp8390ReceiveConfigBits : byte
    {
        /// <summary>
        /// SEP: save errored packets.
        /// </summary>
        [System.ComponentModel.Description("SEP: keep packets with CRC or alignment errors")]
        SaveErrored = 1 << 0,

        /// <summary>
        /// AR: accept runt packets.
        /// </summary>
        [System.ComponentModel.Description("AR: accept packets shorter than 64 bytes (at least 8)")]
        AcceptRunt = 1 << 1,

        /// <summary>
        /// AB: accept broadcast.
        /// </summary>
        [System.ComponentModel.Description("AB: accept packets sent to the broadcast address")]
        AcceptBroadcast = 1 << 2,

        /// <summary>
        /// AM: accept multicast.
        /// </summary>
        [System.ComponentModel.Description("AM: accept multicast packets whose hash bit is set")]
        AcceptMulticast = 1 << 3,

        /// <summary>
        /// PRO: promiscuous physical.
        /// </summary>
        [System.ComponentModel.Description("PRO: accept every physical address")]
        Promiscuous = 1 << 4,

        /// <summary>
        /// MON: monitor mode.
        /// </summary>
        [System.ComponentModel.Description("MON: check addresses and count them, but store nothing")]
        Monitor = 1 << 5,
    }

    /// <summary>
    /// Receive status register (RSR) bits (data sheet page 26).
    /// </summary>
    [Flags]
    public enum Dp8390ReceiveStatusBits : byte
    {
        /// <summary>
        /// PRX: packet received intact.
        /// </summary>
        [System.ComponentModel.Description("PRX: received without error")]
        PacketReceived = 1 << 0,

        /// <summary>
        /// CRC: CRC error.
        /// </summary>
        [System.ComponentModel.Description("CRC: CRC error")]
        CrcError = 1 << 1,

        /// <summary>
        /// FAE: frame alignment error.
        /// </summary>
        [System.ComponentModel.Description("FAE: frame alignment error")]
        FrameAlignmentError = 1 << 2,

        /// <summary>
        /// FO: FIFO overrun.
        /// </summary>
        [System.ComponentModel.Description("FO: FIFO overrun")]
        FifoOverrun = 1 << 3,

        /// <summary>
        /// MPA: missed packet.
        /// </summary>
        [System.ComponentModel.Description("MPA: missed: no receive buffer, or monitor mode")]
        MissedPacket = 1 << 4,

        /// <summary>
        /// PHY: physical or multicast address.
        /// </summary>
        [System.ComponentModel.Description("PHY: 1 = multicast or broadcast match, 0 = own address")]
        MulticastOrBroadcast = 1 << 5,

        /// <summary>
        /// DIS: receiver disabled.
        /// </summary>
        [System.ComponentModel.Description("DIS: the receiver is in monitor mode")]
        ReceiverDisabled = 1 << 6,

        /// <summary>
        /// DFR: deferring.
        /// </summary>
        [System.ComponentModel.Description("DFR: carrier or collision is active on the wire")]
        Deferring = 1 << 7,
    }
}

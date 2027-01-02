//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The bits of the words the Am7990 shares with its host in memory. The names are the ones in the manual.
//
// References:
//   Am7990 LANCE Technical Manual (AMD, 1986), section 1.9.3 (initialization block) and 1.9.4 (descriptors)
//

using System;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// MODE, the first word of the initialization block. All bits clear is normal work.
    /// </summary>
    [Flags]
    internal enum Am7990ModeBits : ushort
    {
        /// <summary>
        /// Disable the receiver: every incoming packet is refused and the receive ring is not read.
        /// </summary>
        DRX = 1 << 0,

        /// <summary>
        /// Disable the transmitter: the transmit ring is not read.
        /// </summary>
        DTX = 1 << 1,

        /// <summary>
        /// Loopback: the chip receives what it sends. <see cref="INTL"/> says where the packet turns round.
        /// </summary>
        LOOP = 1 << 2,

        /// <summary>
        /// Disable transmit CRC: the program puts the check sequence in its buffer itself. In loopback the receiver then
        /// checks it.
        /// </summary>
        DTCR = 1 << 3,

        /// <summary>
        /// Force collision: every attempt to send collides. It counts in internal loopback only.
        /// </summary>
        COLL = 1 << 4,

        /// <summary>
        /// Disable retry: a collision ends the packet after one attempt, not sixteen.
        /// </summary>
        DRTY = 1 << 5,

        /// <summary>
        /// Internal loopback: with <see cref="LOOP"/>, the packet turns round inside the chip and nothing is taken from
        /// the cable. Without LOOP it means nothing.
        /// </summary>
        INTL = 1 << 6,

        /// <summary>
        /// Promiscuous: every packet is accepted, whatever its address.
        /// </summary>
        PROM = 1 << 15,
    }

    /// <summary>
    /// RMD1, the status word of a receive descriptor. Its low byte holds address bits 23 to 16 of the buffer.
    /// </summary>
    [Flags]
    internal enum Am7990ReceiveStatusBits : ushort
    {
        /// <summary>
        /// Address bits 23 to 16 of the buffer. The host writes them and the chip leaves them.
        /// </summary>
        HADR = 0x00FF,

        /// <summary>
        /// End of packet: the last buffer of a packet.
        /// </summary>
        ENP = 1 << 8,

        /// <summary>
        /// Start of packet: the first buffer of a packet.
        /// </summary>
        STP = 1 << 9,

        /// <summary>
        /// Buffer error: the packet goes on, and the chip does not own the next buffer.
        /// </summary>
        BUFF = 1 << 10,

        /// <summary>
        /// The check sequence of the packet is wrong.
        /// </summary>
        CRC = 1 << 11,

        /// <summary>
        /// Overflow: the silo filled up because memory was too slow. Never set here, memory answers at once.
        /// </summary>
        OFLO = 1 << 12,

        /// <summary>
        /// Framing error: the packet did not end on a whole byte. Never set here, a host network has whole bytes only.
        /// </summary>
        FRAM = 1 << 13,

        /// <summary>
        /// One of <see cref="FRAM"/>, <see cref="OFLO"/>, <see cref="CRC"/> and <see cref="BUFF"/>.
        /// </summary>
        ERR = 1 << 14,

        /// <summary>
        /// Set by the host: the chip owns the entry. The chip clears it to give the entry back.
        /// </summary>
        OWN = 1 << 15,
    }

    /// <summary>
    /// TMD1, the status word of a transmit descriptor. Its low byte holds address bits 23 to 16 of the buffer.
    /// </summary>
    [Flags]
    internal enum Am7990TransmitStatusBits : ushort
    {
        /// <summary>
        /// Address bits 23 to 16 of the buffer. The host writes them and the chip leaves them.
        /// </summary>
        HADR = 0x00FF,

        /// <summary>
        /// End of packet: the last buffer of a packet. Set by the host.
        /// </summary>
        ENP = 1 << 8,

        /// <summary>
        /// Start of packet: the first buffer of a packet. Set by the host.
        /// </summary>
        STP = 1 << 9,

        /// <summary>
        /// Deferred: the cable was busy when the chip wanted to send. Never set here.
        /// </summary>
        DEF = 1 << 10,

        /// <summary>
        /// Exactly one retry was needed. Never set here, a host network has no collisions.
        /// </summary>
        ONE = 1 << 11,

        /// <summary>
        /// More than one retry was needed. Never set here, a host network has no collisions.
        /// </summary>
        MORE = 1 << 12,

        /// <summary>
        /// One of LCOL, LCAR, UFLO and RTRY in TMD3 (<see cref="Am7990TransmitErrorBits"/>).
        /// </summary>
        ERR = 1 << 14,

        /// <summary>
        /// Set by the host: the chip owns the entry. The chip clears it to give the entry back.
        /// </summary>
        OWN = 1 << 15,
    }

    /// <summary>
    /// TMD3, the error word of a transmit descriptor. The chip writes it when a packet was not sent well.
    /// </summary>
    [Flags]
    internal enum Am7990TransmitErrorBits : ushort
    {
        /// <summary>
        /// Time domain reflectometry: how long after the start of the packet the collision came, a measure of the
        /// distance to a fault in the cable. Always 0 here.
        /// </summary>
        TDR = 0x03FF,

        /// <summary>
        /// Retry error: sixteen attempts collided, or the first one with DRTY set in MODE.
        /// </summary>
        RTRY = 1 << 10,

        /// <summary>
        /// Loss of carrier: the chip did not hear its own packet on the cable. Never set here.
        /// </summary>
        LCAR = 1 << 11,

        /// <summary>
        /// Late collision: a collision after the time in which one may come. Never set here.
        /// </summary>
        LCOL = 1 << 12,

        /// <summary>
        /// Underflow: the silo was empty before the packet ended, so the packet was cut off.
        /// </summary>
        UFLO = 1 << 14,

        /// <summary>
        /// Buffer error: no ENP in this buffer, and the chip does not own the next one. UFLO comes with it.
        /// </summary>
        BUFF = 1 << 15,
    }
}

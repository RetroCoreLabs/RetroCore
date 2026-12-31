//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog Z80 CPU Peripherals User Manual, Z80 SIO chapter, read registers 0 to 2 and write registers 0 to 7
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Zilog.SIO
{
    /// <summary>
    /// The four ports of the SIO.
    /// </summary>
    public enum Z80SioPort
    {
        /// <summary>
        /// Channel A: received byte on read, byte to send on write.
        /// </summary>
        [Description("Channel A: received byte on read, byte to send on write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataA = 0,

        /// <summary>
        /// Channel A: the register that WR0 has picked; an access picks register 0 again.
        /// </summary>
        [Description("Channel A: the register that WR0 has picked; an access picks register 0 again")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ControlA = 1,

        /// <summary>
        /// Channel B: received byte on read, byte to send on write.
        /// </summary>
        [Description("Channel B: received byte on read, byte to send on write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataB = 2,

        /// <summary>
        /// Channel B: the register that WR0 has picked; an access picks register 0 again.
        /// </summary>
        [Description("Channel B: the register that WR0 has picked; an access picks register 0 again")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ControlB = 3,
    }

    /// <summary>
    /// Registers of one SIO channel.
    /// </summary>
    public enum Z80SioRegister
    {
        /// <summary>
        /// RR0: buffers and line inputs.
        /// </summary>
        [Description("RR0: buffers and line inputs")]
        [ChipRegisterBits(typeof(Z80SioStatusBits), Access = RegisterAccess.ReadOnly)]
        RR0Status = 0,

        /// <summary>
        /// RR1: errors of the byte received.
        /// </summary>
        [Description("RR1: errors of the byte received")]
        [ChipRegisterBits(typeof(Z80SioSpecialReceiveBits), Access = RegisterAccess.ReadOnly)]
        RR1SpecialReceive = 1,

        /// <summary>
        /// RR2: interrupt vector; only in channel B.
        /// </summary>
        [Description("RR2: interrupt vector; only in channel B")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR2Vector = 2,

        /// <summary>
        /// WR1: which events interrupt.
        /// </summary>
        [Description("WR1: which events interrupt")]
        [ChipRegisterBits(typeof(Z80SioInterruptModeBits), Access = RegisterAccess.ReadOnly)]
        WR1Interrupts = 17,

        /// <summary>
        /// WR2: interrupt vector; only in channel B.
        /// </summary>
        [Description("WR2: interrupt vector; only in channel B")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        WR2Vector = 18,

        /// <summary>
        /// WR3: receiver settings.
        /// </summary>
        [Description("WR3: receiver settings")]
        [ChipRegisterBits(typeof(Z80SioReceiveBits), Access = RegisterAccess.ReadOnly)]
        WR3Receive = 19,

        /// <summary>
        /// WR4: parity, stop bits and clock.
        /// </summary>
        [Description("WR4: parity, stop bits and clock")]
        [ChipRegisterBits(typeof(Z80SioModeBits), Access = RegisterAccess.ReadOnly)]
        WR4Modes = 20,

        /// <summary>
        /// WR5: sender settings and output lines.
        /// </summary>
        [Description("WR5: sender settings and output lines")]
        [ChipRegisterBits(typeof(Z80SioTransmitBits), Access = RegisterAccess.ReadOnly)]
        WR5Transmit = 21,

        /// <summary>
        /// WR6: sync character, or address for SDLC.
        /// </summary>
        [Description("WR6: sync character, or address for SDLC")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        WR6Sync = 22,

        /// <summary>
        /// WR7: second sync character, or flag for SDLC.
        /// </summary>
        [Description("WR7: second sync character, or flag for SDLC")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        WR7Sync = 23,
    }

    /// <summary>
    /// Bits of RR0.
    /// </summary>
    [Flags]
    public enum Z80SioStatusBits : byte
    {
        /// <summary>
        /// A received byte waits.
        /// </summary>
        [Description("A received byte waits")]
        ReceiveReady = 1 << 0,

        /// <summary>
        /// An interrupt waits; only in channel A.
        /// </summary>
        [Description("An interrupt waits; only in channel A")]
        InterruptPending = 1 << 1,

        /// <summary>
        /// The send buffer can take a byte.
        /// </summary>
        [Description("The send buffer can take a byte")]
        TransmitEmpty = 1 << 2,

        /// <summary>
        /// DCD input line.
        /// </summary>
        [Description("DCD input line")]
        CarrierDetect = 1 << 3,

        /// <summary>
        /// SYNC input line, or looking for sync.
        /// </summary>
        [Description("SYNC input line, or looking for sync")]
        SyncHunt = 1 << 4,

        /// <summary>
        /// CTS input line.
        /// </summary>
        [Description("CTS input line")]
        ClearToSend = 1 << 5,

        /// <summary>
        /// The sender ran out of data.
        /// </summary>
        [Description("The sender ran out of data")]
        Underrun = 1 << 6,

        /// <summary>
        /// A break or abort is on the line.
        /// </summary>
        [Description("A break or abort is on the line")]
        Break = 1 << 7,
    }

    /// <summary>
    /// Bits of RR1.
    /// </summary>
    [Flags]
    public enum Z80SioSpecialReceiveBits : byte
    {
        /// <summary>
        /// The last bit has left the sender.
        /// </summary>
        [Description("The last bit has left the sender")]
        AllSent = 1 << 0,

        /// <summary>
        /// How many bits of the last byte count, for SDLC.
        /// </summary>
        [Description("How many bits of the last byte count, for SDLC")]
        Residue = 0x0E,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        [Description("A byte came with wrong parity")]
        ParityError = 1 << 4,

        /// <summary>
        /// A byte was lost: the buffer was full.
        /// </summary>
        [Description("A byte was lost: the buffer was full")]
        Overrun = 1 << 5,

        /// <summary>
        /// A stop bit was missing, or a wrong checksum.
        /// </summary>
        [Description("A stop bit was missing, or a wrong checksum")]
        FramingError = 1 << 6,

        /// <summary>
        /// The last byte of an SDLC frame.
        /// </summary>
        [Description("The last byte of an SDLC frame")]
        EndOfFrame = 1 << 7,
    }

    /// <summary>
    /// Bits of WR1.
    /// </summary>
    [Flags]
    public enum Z80SioInterruptModeBits : byte
    {
        /// <summary>
        /// Line changes may interrupt.
        /// </summary>
        [Description("Line changes may interrupt")]
        External = 1 << 0,

        /// <summary>
        /// Room to send interrupts.
        /// </summary>
        [Description("Room to send interrupts")]
        Transmit = 1 << 1,

        /// <summary>
        /// The vector tells the cause; only in channel B.
        /// </summary>
        [Description("The vector tells the cause; only in channel B")]
        StatusInVector = 1 << 2,

        /// <summary>
        /// Receive interrupt: 0 off, 1 first byte, 2 every byte, 3 every byte but not parity errors.
        /// </summary>
        [Description("Receive interrupt: 0 off, 1 first byte, 2 every byte, 3 every byte but not parity errors")]
        Receive = 0x18,

        /// <summary>
        /// The WAIT/READY pin follows the receiver, not the sender.
        /// </summary>
        [Description("The WAIT/READY pin follows the receiver, not the sender")]
        WaitOnReceive = 1 << 5,

        /// <summary>
        /// The pin works as READY, not as WAIT.
        /// </summary>
        [Description("The pin works as READY, not as WAIT")]
        ReadyFunction = 1 << 6,

        /// <summary>
        /// The WAIT/READY pin is used.
        /// </summary>
        [Description("The WAIT/READY pin is used")]
        WaitEnable = 1 << 7,
    }

    /// <summary>
    /// Bits of WR3.
    /// </summary>
    [Flags]
    public enum Z80SioReceiveBits : byte
    {
        /// <summary>
        /// The receiver is on.
        /// </summary>
        [Description("The receiver is on")]
        Enable = 1 << 0,

        /// <summary>
        /// Sync characters are not stored.
        /// </summary>
        [Description("Sync characters are not stored")]
        SyncInhibit = 1 << 1,

        /// <summary>
        /// Only SDLC frames for this address are taken.
        /// </summary>
        [Description("Only SDLC frames for this address are taken")]
        AddressSearch = 1 << 2,

        /// <summary>
        /// The checksum of received data is checked.
        /// </summary>
        [Description("The checksum of received data is checked")]
        CrcEnable = 1 << 3,

        /// <summary>
        /// Look for sync again.
        /// </summary>
        [Description("Look for sync again")]
        Hunt = 1 << 4,

        /// <summary>
        /// DCD turns the receiver on, CTS the sender.
        /// </summary>
        [Description("DCD turns the receiver on, CTS the sender")]
        AutoEnables = 1 << 5,

        /// <summary>
        /// Bits in a byte: 0 = 5, 1 = 7, 2 = 6, 3 = 8.
        /// </summary>
        [Description("Bits in a byte: 0 = 5, 1 = 7, 2 = 6, 3 = 8")]
        Bits = 0xC0,
    }

    /// <summary>
    /// Bits of WR4.
    /// </summary>
    [Flags]
    public enum Z80SioModeBits : byte
    {
        /// <summary>
        /// A parity bit is used.
        /// </summary>
        [Description("A parity bit is used")]
        ParityEnable = 1 << 0,

        /// <summary>
        /// Parity: 1 = even, 0 = odd.
        /// </summary>
        [Description("Parity: 1 = even, 0 = odd")]
        ParityEven = 1 << 1,

        /// <summary>
        /// Stop bits: 0 sync mode, 1 = 1, 2 = 1.5, 3 = 2.
        /// </summary>
        [Description("Stop bits: 0 sync mode, 1 = 1, 2 = 1.5, 3 = 2")]
        StopBits = 0x0C,

        /// <summary>
        /// Sync: 0 = 8-bit, 1 = 16-bit, 2 = SDLC, 3 = from a pin.
        /// </summary>
        [Description("Sync: 0 = 8-bit, 1 = 16-bit, 2 = SDLC, 3 = from a pin")]
        SyncMode = 0x30,

        /// <summary>
        /// Clocks for each bit: 0 = 1, 1 = 16, 2 = 32, 3 = 64.
        /// </summary>
        [Description("Clocks for each bit: 0 = 1, 1 = 16, 2 = 32, 3 = 64")]
        ClockRate = 0xC0,
    }

    /// <summary>
    /// Bits of WR5.
    /// </summary>
    [Flags]
    public enum Z80SioTransmitBits : byte
    {
        /// <summary>
        /// Sent data goes into the checksum.
        /// </summary>
        [Description("Sent data goes into the checksum")]
        CrcEnable = 1 << 0,

        /// <summary>
        /// RTS output line.
        /// </summary>
        [Description("RTS output line")]
        RequestToSend = 1 << 1,

        /// <summary>
        /// Checksum: 1 = CRC-16, 0 = SDLC.
        /// </summary>
        [Description("Checksum: 1 = CRC-16, 0 = SDLC")]
        Crc16 = 1 << 2,

        /// <summary>
        /// The sender is on.
        /// </summary>
        [Description("The sender is on")]
        Enable = 1 << 3,

        /// <summary>
        /// The line is held in break.
        /// </summary>
        [Description("The line is held in break")]
        SendBreak = 1 << 4,

        /// <summary>
        /// Bits in a byte: 0 = 5 or fewer, 1 = 7, 2 = 6, 3 = 8.
        /// </summary>
        [Description("Bits in a byte: 0 = 5 or fewer, 1 = 7, 2 = 6, 3 = 8")]
        Bits = 0x60,

        /// <summary>
        /// DTR output line.
        /// </summary>
        [Description("DTR output line")]
        DataTerminalReady = 1 << 7,
    }
}

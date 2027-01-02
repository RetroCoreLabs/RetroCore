//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog Z80C30/Z85C30 CMOS SCC Product Specification PS011708-0115, tables 1 and 2 and figures 15 to 20
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Zilog.SCC
{
    /// <summary>
    /// Registers of one SCC channel.
    /// </summary>
    public enum Z8530Register
    {
        /// <summary>
        /// RR0: buffers and line inputs.
        /// </summary>
        [Description("RR0: buffers and line inputs")]
        [ChipRegisterBits(typeof(Z8530StatusBits), Access = RegisterAccess.ReadOnly)]
        RR0Status = 0,

        /// <summary>
        /// RR1: errors of the byte received.
        /// </summary>
        [Description("RR1: errors of the byte received")]
        [ChipRegisterBits(typeof(Z8530SpecialReceiveBits), Access = RegisterAccess.ReadOnly)]
        RR1SpecialReceive = 1,

        /// <summary>
        /// RR2: interrupt vector.
        /// </summary>
        [Description("RR2: interrupt vector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR2Vector = 2,

        /// <summary>
        /// RR3: which interrupts wait; only in channel A.
        /// </summary>
        [Description("RR3: which interrupts wait; only in channel A")]
        [ChipRegisterBits(typeof(Z8530PendingBits), Access = RegisterAccess.ReadOnly)]
        RR3Pending = 3,

        /// <summary>
        /// RR8: next byte received; a read takes it out.
        /// </summary>
        [Description("RR8: next byte received; a read takes it out")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        RR8ReceiveData = 8,

        /// <summary>
        /// RR10: loop and clock state.
        /// </summary>
        [Description("RR10: loop and clock state")]
        [ChipRegisterBits(typeof(Z8530MiscStatusBits), Access = RegisterAccess.ReadOnly)]
        RR10MiscStatus = 10,

        /// <summary>
        /// RR12: divider of the bit rate, low byte.
        /// </summary>
        [Description("RR12: divider of the bit rate, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR12TimeConstantLow = 12,

        /// <summary>
        /// RR13: divider of the bit rate, high byte.
        /// </summary>
        [Description("RR13: divider of the bit rate, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        RR13TimeConstantHigh = 13,

        /// <summary>
        /// RR15: which line changes interrupt.
        /// </summary>
        [Description("RR15: which line changes interrupt")]
        [ChipRegisterBits(typeof(Z8530ExternalEnableBits), Access = RegisterAccess.ReadOnly)]
        RR15ExternalEnable = 15,

        /// <summary>
        /// WR1: which events interrupt or ask for DMA.
        /// </summary>
        [Description("WR1: which events interrupt or ask for DMA")]
        [ChipRegisterBits(typeof(Z8530InterruptModeBits), Access = RegisterAccess.ReadOnly)]
        WR1Interrupts = 17,

        /// <summary>
        /// WR2: interrupt vector, shared by both channels.
        /// </summary>
        [Description("WR2: interrupt vector, shared by both channels")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        WR2Vector = 18,

        /// <summary>
        /// WR3: receiver settings.
        /// </summary>
        [Description("WR3: receiver settings")]
        [ChipRegisterBits(typeof(Z8530ReceiveBits), Access = RegisterAccess.ReadOnly)]
        WR3Receive = 19,

        /// <summary>
        /// WR4: parity, stop bits and clock.
        /// </summary>
        [Description("WR4: parity, stop bits and clock")]
        [ChipRegisterBits(typeof(Z8530ModeBits), Access = RegisterAccess.ReadOnly)]
        WR4Modes = 20,

        /// <summary>
        /// WR5: sender settings and output lines.
        /// </summary>
        [Description("WR5: sender settings and output lines")]
        [ChipRegisterBits(typeof(Z8530TransmitBits), Access = RegisterAccess.ReadOnly)]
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

        /// <summary>
        /// WR9: interrupt settings and reset, shared by both channels.
        /// </summary>
        [Description("WR9: interrupt settings and reset, shared by both channels")]
        [ChipRegisterBits(typeof(Z8530MasterBits), Access = RegisterAccess.ReadOnly)]
        WR9Master = 25,

        /// <summary>
        /// WR10: line code and SDLC details.
        /// </summary>
        [Description("WR10: line code and SDLC details")]
        [ChipRegisterBits(typeof(Z8530MiscControlBits), Access = RegisterAccess.ReadOnly)]
        WR10MiscControl = 26,

        /// <summary>
        /// WR11: where the clocks come from.
        /// </summary>
        [Description("WR11: where the clocks come from")]
        [ChipRegisterBits(typeof(Z8530ClockBits), Access = RegisterAccess.ReadOnly)]
        WR11Clocks = 27,

        /// <summary>
        /// WR12: divider of the bit rate, low byte.
        /// </summary>
        [Description("WR12: divider of the bit rate, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        WR12TimeConstantLow = 28,

        /// <summary>
        /// WR13: divider of the bit rate, high byte.
        /// </summary>
        [Description("WR13: divider of the bit rate, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        WR13TimeConstantHigh = 29,

        /// <summary>
        /// WR14: bit rate generator and loop tests.
        /// </summary>
        [Description("WR14: bit rate generator and loop tests")]
        [ChipRegisterBits(typeof(Z8530GeneratorBits), Access = RegisterAccess.ReadOnly)]
        WR14MiscControl = 30,

        /// <summary>
        /// WR15: which line changes interrupt.
        /// </summary>
        [Description("WR15: which line changes interrupt")]
        [ChipRegisterBits(typeof(Z8530ExternalEnableBits), Access = RegisterAccess.ReadOnly)]
        WR15ExternalEnable = 31,
    }

    /// <summary>
    /// Bits of RR0.
    /// </summary>
    [Flags]
    public enum Z8530StatusBits : byte
    {
        /// <summary>
        /// A received byte waits.
        /// </summary>
        [Description("A received byte waits")]
        RxCharacterAvailable = 1 << 0,

        /// <summary>
        /// The bit rate counter reached zero.
        /// </summary>
        [Description("The bit rate counter reached zero")]
        ZeroCount = 1 << 1,

        /// <summary>
        /// The send buffer can take a byte.
        /// </summary>
        [Description("The send buffer can take a byte")]
        TxBufferEmpty = 1 << 2,

        /// <summary>
        /// DCD input line.
        /// </summary>
        [Description("DCD input line")]
        Dcd = 1 << 3,

        /// <summary>
        /// SYNC input line, or looking for sync.
        /// </summary>
        [Description("SYNC input line, or looking for sync")]
        SyncHunt = 1 << 4,

        /// <summary>
        /// CTS input line.
        /// </summary>
        [Description("CTS input line")]
        Cts = 1 << 5,

        /// <summary>
        /// The sender ran out of data.
        /// </summary>
        [Description("The sender ran out of data")]
        TxUnderrunEom = 1 << 6,

        /// <summary>
        /// A break or abort is on the line.
        /// </summary>
        [Description("A break or abort is on the line")]
        BreakAbort = 1 << 7,
    }

    /// <summary>
    /// Bits of RR1.
    /// </summary>
    [Flags]
    public enum Z8530SpecialReceiveBits : byte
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
        ResidueCode = 0x0E,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        [Description("A byte came with wrong parity")]
        ParityError = 1 << 4,

        /// <summary>
        /// A byte was lost: the buffer was full.
        /// </summary>
        [Description("A byte was lost: the buffer was full")]
        RxOverrunError = 1 << 5,

        /// <summary>
        /// A stop bit was missing, or a wrong checksum.
        /// </summary>
        [Description("A stop bit was missing, or a wrong checksum")]
        CrcFramingError = 1 << 6,

        /// <summary>
        /// The last byte of an SDLC frame.
        /// </summary>
        [Description("The last byte of an SDLC frame")]
        EndOfFrame = 1 << 7,
    }

    /// <summary>
    /// Bits of RR3.
    /// </summary>
    [Flags]
    public enum Z8530PendingBits : byte
    {
        /// <summary>
        /// Channel B: a line changed.
        /// </summary>
        [Description("Channel B: a line changed")]
        ChannelBExternalStatus = 1 << 0,

        /// <summary>
        /// Channel B: room to send.
        /// </summary>
        [Description("Channel B: room to send")]
        ChannelBTransmit = 1 << 1,

        /// <summary>
        /// Channel B: a byte came.
        /// </summary>
        [Description("Channel B: a byte came")]
        ChannelBReceive = 1 << 2,

        /// <summary>
        /// Channel A: a line changed.
        /// </summary>
        [Description("Channel A: a line changed")]
        ChannelAExternalStatus = 1 << 3,

        /// <summary>
        /// Channel A: room to send.
        /// </summary>
        [Description("Channel A: room to send")]
        ChannelATransmit = 1 << 4,

        /// <summary>
        /// Channel A: a byte came.
        /// </summary>
        [Description("Channel A: a byte came")]
        ChannelAReceive = 1 << 5,
    }

    /// <summary>
    /// Bits of RR10.
    /// </summary>
    [Flags]
    public enum Z8530MiscStatusBits : byte
    {
        /// <summary>
        /// The chip is part of an SDLC loop.
        /// </summary>
        [Description("The chip is part of an SDLC loop")]
        OnLoop = 1 << 1,

        /// <summary>
        /// The chip sends on the loop.
        /// </summary>
        [Description("The chip sends on the loop")]
        LoopSending = 1 << 4,

        /// <summary>
        /// Two clock edges were missing.
        /// </summary>
        [Description("Two clock edges were missing")]
        TwoClocksMissing = 1 << 6,

        /// <summary>
        /// One clock edge was missing.
        /// </summary>
        [Description("One clock edge was missing")]
        OneClockMissing = 1 << 7,
    }

    /// <summary>
    /// Bits of WR15 and RR15.
    /// </summary>
    [Flags]
    public enum Z8530ExternalEnableBits : byte
    {
        /// <summary>
        /// The bit rate counter reaching zero interrupts.
        /// </summary>
        [Description("The bit rate counter reaching zero interrupts")]
        ZeroCount = 1 << 1,

        /// <summary>
        /// The buffer of SDLC frame lengths is on (Z85C30 only).
        /// </summary>
        [Description("The buffer of SDLC frame lengths is on (Z85C30 only)")]
        SdlcFifoEnable = 1 << 2,

        /// <summary>
        /// A change of DCD interrupts.
        /// </summary>
        [Description("A change of DCD interrupts")]
        Dcd = 1 << 3,

        /// <summary>
        /// A change of SYNC interrupts.
        /// </summary>
        [Description("A change of SYNC interrupts")]
        SyncHunt = 1 << 4,

        /// <summary>
        /// A change of CTS interrupts.
        /// </summary>
        [Description("A change of CTS interrupts")]
        Cts = 1 << 5,

        /// <summary>
        /// A sender without data interrupts.
        /// </summary>
        [Description("A sender without data interrupts")]
        TxUnderrunEom = 1 << 6,

        /// <summary>
        /// A break or abort interrupts.
        /// </summary>
        [Description("A break or abort interrupts")]
        BreakAbort = 1 << 7,
    }

    /// <summary>
    /// Bits of WR1.
    /// </summary>
    [Flags]
    public enum Z8530InterruptModeBits : byte
    {
        /// <summary>
        /// Line changes may interrupt.
        /// </summary>
        [Description("Line changes may interrupt")]
        ExternalInterruptEnable = 1 << 0,

        /// <summary>
        /// Room to send interrupts.
        /// </summary>
        [Description("Room to send interrupts")]
        TxInterruptEnable = 1 << 1,

        /// <summary>
        /// A parity error counts as a special condition.
        /// </summary>
        [Description("A parity error counts as a special condition")]
        ParityIsSpecialCondition = 1 << 2,

        /// <summary>
        /// Receive interrupt: 0 off, 1 first byte, 2 every byte, 3 errors only.
        /// </summary>
        [Description("Receive interrupt: 0 off, 1 first byte, 2 every byte, 3 errors only")]
        RxInterruptMode = 0x18,

        /// <summary>
        /// The WAIT/REQUEST pin follows the receiver, not the sender.
        /// </summary>
        [Description("The WAIT/REQUEST pin follows the receiver, not the sender")]
        WaitDmaRequestOnReceive = 1 << 5,

        /// <summary>
        /// The WAIT/REQUEST pin asks for DMA.
        /// </summary>
        [Description("The WAIT/REQUEST pin asks for DMA")]
        WaitDmaRequestFunction = 1 << 6,

        /// <summary>
        /// The WAIT/REQUEST pin is used.
        /// </summary>
        [Description("The WAIT/REQUEST pin is used")]
        WaitDmaRequestEnable = 1 << 7,
    }

    /// <summary>
    /// Bits of WR3.
    /// </summary>
    [Flags]
    public enum Z8530ReceiveBits : byte
    {
        /// <summary>
        /// The receiver is on.
        /// </summary>
        [Description("The receiver is on")]
        RxEnable = 1 << 0,

        /// <summary>
        /// Sync characters are not stored.
        /// </summary>
        [Description("Sync characters are not stored")]
        SyncCharacterLoadInhibit = 1 << 1,

        /// <summary>
        /// Only SDLC frames for this address are taken.
        /// </summary>
        [Description("Only SDLC frames for this address are taken")]
        AddressSearchMode = 1 << 2,

        /// <summary>
        /// The checksum of received data is checked.
        /// </summary>
        [Description("The checksum of received data is checked")]
        RxCrcEnable = 1 << 3,

        /// <summary>
        /// Look for sync again.
        /// </summary>
        [Description("Look for sync again")]
        EnterHuntMode = 1 << 4,

        /// <summary>
        /// DCD turns the receiver on, CTS the sender.
        /// </summary>
        [Description("DCD turns the receiver on, CTS the sender")]
        AutoEnables = 1 << 5,

        /// <summary>
        /// Bits in a byte: 0 = 5, 1 = 7, 2 = 6, 3 = 8.
        /// </summary>
        [Description("Bits in a byte: 0 = 5, 1 = 7, 2 = 6, 3 = 8")]
        RxBitsPerCharacter = 0xC0,
    }

    /// <summary>
    /// Bits of WR4.
    /// </summary>
    [Flags]
    public enum Z8530ModeBits : byte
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
        ClockMode = 0xC0,
    }

    /// <summary>
    /// Bits of WR5.
    /// </summary>
    [Flags]
    public enum Z8530TransmitBits : byte
    {
        /// <summary>
        /// Sent data goes into the checksum.
        /// </summary>
        [Description("Sent data goes into the checksum")]
        TxCrcEnable = 1 << 0,

        /// <summary>
        /// RTS output line.
        /// </summary>
        [Description("RTS output line")]
        Rts = 1 << 1,

        /// <summary>
        /// Checksum: 1 = CRC-16, 0 = SDLC.
        /// </summary>
        [Description("Checksum: 1 = CRC-16, 0 = SDLC")]
        Crc16 = 1 << 2,

        /// <summary>
        /// The sender is on.
        /// </summary>
        [Description("The sender is on")]
        TxEnable = 1 << 3,

        /// <summary>
        /// The line is held in break.
        /// </summary>
        [Description("The line is held in break")]
        SendBreak = 1 << 4,

        /// <summary>
        /// Bits in a byte: 0 = 5 or fewer, 1 = 7, 2 = 6, 3 = 8.
        /// </summary>
        [Description("Bits in a byte: 0 = 5 or fewer, 1 = 7, 2 = 6, 3 = 8")]
        TxBitsPerCharacter = 0x60,

        /// <summary>
        /// DTR output line.
        /// </summary>
        [Description("DTR output line")]
        Dtr = 1 << 7,
    }

    /// <summary>
    /// Bits of WR9.
    /// </summary>
    [Flags]
    public enum Z8530MasterBits : byte
    {
        /// <summary>
        /// The vector tells the cause.
        /// </summary>
        [Description("The vector tells the cause")]
        VectorIncludesStatus = 1 << 0,

        /// <summary>
        /// No vector is put on the bus.
        /// </summary>
        [Description("No vector is put on the bus")]
        NoVector = 1 << 1,

        /// <summary>
        /// Chips further down the chain may not interrupt.
        /// </summary>
        [Description("Chips further down the chain may not interrupt")]
        DisableLowerChain = 1 << 2,

        /// <summary>
        /// Interrupts are allowed.
        /// </summary>
        [Description("Interrupts are allowed")]
        MasterInterruptEnable = 1 << 3,

        /// <summary>
        /// The cause is put in vector bits 6 to 4, not 3 to 1.
        /// </summary>
        [Description("The cause is put in vector bits 6 to 4, not 3 to 1")]
        StatusHigh = 1 << 4,

        /// <summary>
        /// A read of RR2 acknowledges (Z85C30 only).
        /// </summary>
        [Description("A read of RR2 acknowledges (Z85C30 only)")]
        SoftwareInterruptAcknowledge = 1 << 5,

        /// <summary>
        /// Reset: 1 = channel B, 2 = channel A, 3 = whole chip.
        /// </summary>
        [Description("Reset: 1 = channel B, 2 = channel A, 3 = whole chip")]
        ResetCommand = 0xC0,
    }

    /// <summary>
    /// Bits of WR10.
    /// </summary>
    [Flags]
    public enum Z8530MiscControlBits : byte
    {
        /// <summary>
        /// Sync characters have 6 bits.
        /// </summary>
        [Description("Sync characters have 6 bits")]
        SixBitSync = 1 << 0,

        /// <summary>
        /// SDLC loop.
        /// </summary>
        [Description("SDLC loop")]
        LoopMode = 1 << 1,

        /// <summary>
        /// Sends an abort, not a flag, when data runs out.
        /// </summary>
        [Description("Sends an abort, not a flag, when data runs out")]
        AbortOnUnderrun = 1 << 2,

        /// <summary>
        /// Sends ones, not flags, between frames.
        /// </summary>
        [Description("Sends ones, not flags, between frames")]
        MarkIdle = 1 << 3,

        /// <summary>
        /// Starts sending when the loop asks.
        /// </summary>
        [Description("Starts sending when the loop asks")]
        GoActiveOnPoll = 1 << 4,

        /// <summary>
        /// Line code: 0 NRZ, 1 NRZI, 2 FM1, 3 FM0.
        /// </summary>
        [Description("Line code: 0 NRZ, 1 NRZI, 2 FM1, 3 FM0")]
        DataEncoding = 0x60,

        /// <summary>
        /// Checksum starts at ones.
        /// </summary>
        [Description("Checksum starts at ones")]
        CrcPreset = 1 << 7,
    }

    /// <summary>
    /// Bits of WR11.
    /// </summary>
    [Flags]
    public enum Z8530ClockBits : byte
    {
        /// <summary>
        /// TRxC output: 0 crystal, 1 send clock, 2 generator, 3 DPLL.
        /// </summary>
        [Description("TRxC output: 0 crystal, 1 send clock, 2 generator, 3 DPLL")]
        TrxcOutputSource = 0x03,

        /// <summary>
        /// TRxC pin is an output.
        /// </summary>
        [Description("TRxC pin is an output")]
        TrxcOutputEnable = 1 << 2,

        /// <summary>
        /// Send clock: 0 RTxC, 1 TRxC, 2 generator, 3 DPLL.
        /// </summary>
        [Description("Send clock: 0 RTxC, 1 TRxC, 2 generator, 3 DPLL")]
        TransmitClock = 0x18,

        /// <summary>
        /// Receive clock: 0 RTxC, 1 TRxC, 2 generator, 3 DPLL.
        /// </summary>
        [Description("Receive clock: 0 RTxC, 1 TRxC, 2 generator, 3 DPLL")]
        ReceiveClock = 0x60,

        /// <summary>
        /// A crystal sits on the RTxC pin.
        /// </summary>
        [Description("A crystal sits on the RTxC pin")]
        RtxcCrystal = 1 << 7,
    }

    /// <summary>
    /// Bits of WR14.
    /// </summary>
    [Flags]
    public enum Z8530GeneratorBits : byte
    {
        /// <summary>
        /// The bit rate generator runs.
        /// </summary>
        [Description("The bit rate generator runs")]
        BaudRateGeneratorEnable = 1 << 0,

        /// <summary>
        /// The generator counts the chip clock, not RTxC.
        /// </summary>
        [Description("The generator counts the chip clock, not RTxC")]
        BaudRateGeneratorSource = 1 << 1,

        /// <summary>
        /// The DTR pin asks for DMA.
        /// </summary>
        [Description("The DTR pin asks for DMA")]
        DtrRequestFunction = 1 << 2,

        /// <summary>
        /// Received bits are sent back.
        /// </summary>
        [Description("Received bits are sent back")]
        AutoEcho = 1 << 3,

        /// <summary>
        /// Sent bits come back to the receiver.
        /// </summary>
        [Description("Sent bits come back to the receiver")]
        LocalLoopback = 1 << 4,

        /// <summary>
        /// Command to the clock recovery circuit.
        /// </summary>
        [Description("Command to the clock recovery circuit")]
        DpllCommand = 0xE0,
    }
}

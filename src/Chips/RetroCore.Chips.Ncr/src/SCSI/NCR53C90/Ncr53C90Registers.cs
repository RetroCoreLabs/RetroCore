//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), table 6, figures 5 to 9 and the command table
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Registers of the NCR 53C90.
    /// </summary>
    public enum Ncr53C90Register
    {
        /// <summary>
        /// Read: bytes left to transfer, low byte. Write: length of the next transfer.
        /// </summary>
        [Description("Read: bytes left to transfer, low byte. Write: length of the next transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferCountLSB = 0,

        /// <summary>
        /// Read: bytes left to transfer, high byte. Write: length of the next transfer.
        /// </summary>
        [Description("Read: bytes left to transfer, high byte. Write: length of the next transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferCountMSB = 1,

        /// <summary>
        /// Next byte of the 16-byte buffer; a read takes it out.
        /// </summary>
        [Description("Next byte of the 16-byte buffer; a read takes it out")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        FIFO = 2,

        /// <summary>
        /// Command being carried out; a write gives a new one.
        /// </summary>
        [Description("Command being carried out; a write gives a new one")]
        [ChipRegisterBits(typeof(Ncr53C90CommandBits), Access = RegisterAccess.ReadWrite)]
        Command = 3,

        /// <summary>
        /// Read: state and errors. Write: SCSI number of the device to select.
        /// </summary>
        [Description("Read: state and errors. Write: SCSI number of the device to select")]
        [ChipRegisterBits(typeof(Ncr53C90StatusBits), Access = RegisterAccess.ReadWrite)]
        Status_DestBusID = 4,

        /// <summary>
        /// Read: why it interrupts; clears the causes. Write: how long to wait for a selected device.
        /// </summary>
        [Description("Read: why it interrupts; clears the causes. Write: how long to wait for a selected device")]
        [ChipRegisterBits(typeof(Ncr53C90InterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        Interrupt_Timeout = 5,

        /// <summary>
        /// Read: how far a selection came. Write: clocks for each byte of a synchronous transfer.
        /// </summary>
        [Description("Read: how far a selection came. Write: clocks for each byte of a synchronous transfer")]
        [ChipRegisterBits(typeof(Ncr53C90SequenceBits), Access = RegisterAccess.ReadWrite)]
        SequenceStep_SyncPeriod = 6,

        /// <summary>
        /// Read: bytes in the buffer. Write: how many bytes may wait for an answer.
        /// </summary>
        [Description("Read: bytes in the buffer. Write: how many bytes may wait for an answer")]
        [ChipRegisterBits(typeof(Ncr53C90FifoBits), Access = RegisterAccess.ReadWrite)]
        FIFOFlags_SyncOffset = 7,

        /// <summary>
        /// Settings of the chip.
        /// </summary>
        [Description("Settings of the chip")]
        [ChipRegisterBits(typeof(Ncr53C90Config1Bits), Access = RegisterAccess.ReadWrite)]
        Configuration1 = 8,

        /// <summary>
        /// Clock rate divided by 5 MHz.
        /// </summary>
        [Description("Clock rate divided by 5 MHz")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClockConversionFactor = 9,

        /// <summary>
        /// Test register of the manufacturer.
        /// </summary>
        [Description("Test register of the manufacturer")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        TestMode = 0x0A,
    }

    /// <summary>
    /// Bits of the command register.
    /// </summary>
    [Flags]
    public enum Ncr53C90CommandBits : byte
    {
        /// <summary>
        /// Number of the command.
        /// </summary>
        [Description("Number of the command")]
        Code = 0x7F,

        /// <summary>
        /// Data goes by DMA.
        /// </summary>
        [Description("Data goes by DMA")]
        Dma = 1 << 7,
    }

    /// <summary>
    /// Bits of the status register.
    /// </summary>
    [Flags]
    public enum Ncr53C90StatusBits : byte
    {
        /// <summary>
        /// Phase of the bus: 0 data out, 1 data in, 2 command, 3 status, 6 message out, 7 message in.
        /// </summary>
        [Description("Phase of the bus: 0 data out, 1 data in, 2 command, 3 status, 6 message out, 7 message in")]
        Phase = 0x07,

        /// <summary>
        /// The command received belongs to a known group.
        /// </summary>
        [Description("The command received belongs to a known group")]
        TransferComplete = 1 << 3,

        /// <summary>
        /// The transfer counter reached zero.
        /// </summary>
        [Description("The transfer counter reached zero")]
        TerminalCount = 1 << 4,

        /// <summary>
        /// A byte came with wrong parity.
        /// </summary>
        [Description("A byte came with wrong parity")]
        ParityError = 1 << 5,

        /// <summary>
        /// The buffer or the command register was overrun, or the direction was wrong.
        /// </summary>
        [Description("The buffer or the command register was overrun, or the direction was wrong")]
        GrossError = 1 << 6,

        /// <summary>
        /// The chip asks for an interrupt; reserved in the plain 53C90.
        /// </summary>
        [Description("The chip asks for an interrupt; reserved in the plain 53C90")]
        Interrupt = 1 << 7,
    }

    /// <summary>
    /// Bits of the interrupt register.
    /// </summary>
    [Flags]
    public enum Ncr53C90InterruptBits : byte
    {
        /// <summary>
        /// Another device selected this chip.
        /// </summary>
        [Description("Another device selected this chip")]
        Selected = 1 << 0,

        /// <summary>
        /// Another device selected this chip and has a message.
        /// </summary>
        [Description("Another device selected this chip and has a message")]
        SelectedWithAtn = 1 << 1,

        /// <summary>
        /// A device came back to this chip.
        /// </summary>
        [Description("A device came back to this chip")]
        Reselected = 1 << 2,

        /// <summary>
        /// The command is done.
        /// </summary>
        [Description("The command is done")]
        FunctionComplete = 1 << 3,

        /// <summary>
        /// The other device wants something else now.
        /// </summary>
        [Description("The other device wants something else now")]
        BusService = 1 << 4,

        /// <summary>
        /// The other device left the bus, or did not answer.
        /// </summary>
        [Description("The other device left the bus, or did not answer")]
        Disconnected = 1 << 5,

        /// <summary>
        /// The command is not known or not allowed now.
        /// </summary>
        [Description("The command is not known or not allowed now")]
        IllegalCommand = 1 << 6,

        /// <summary>
        /// The bus was reset.
        /// </summary>
        [Description("The bus was reset")]
        ScsiReset = 1 << 7,
    }

    /// <summary>
    /// Bits of the sequence step register.
    /// </summary>
    [Flags]
    public enum Ncr53C90SequenceBits : byte
    {
        /// <summary>
        /// Last step of the selection that worked.
        /// </summary>
        [Description("Last step of the selection that worked")]
        Step = 0x07,
    }

    /// <summary>
    /// Bits of the buffer flags register.
    /// </summary>
    [Flags]
    public enum Ncr53C90FifoBits : byte
    {
        /// <summary>
        /// Bytes in the buffer.
        /// </summary>
        [Description("Bytes in the buffer")]
        Count = 0x1F,
    }

    /// <summary>
    /// Bits of configuration register 1.
    /// </summary>
    [Flags]
    public enum Ncr53C90Config1Bits : byte
    {
        /// <summary>
        /// SCSI number of this chip.
        /// </summary>
        [Description("SCSI number of this chip")]
        BusId = 0x07,

        /// <summary>
        /// Test mode of the manufacturer.
        /// </summary>
        [Description("Test mode of the manufacturer")]
        ChipTest = 1 << 3,

        /// <summary>
        /// Parity of received bytes is checked.
        /// </summary>
        [Description("Parity of received bytes is checked")]
        CheckParity = 1 << 4,

        /// <summary>
        /// Sends bad parity on purpose.
        /// </summary>
        [Description("Sends bad parity on purpose")]
        ParityTest = 1 << 5,

        /// <summary>
        /// A bus reset gives no interrupt.
        /// </summary>
        [Description("A bus reset gives no interrupt")]
        QuietReset = 1 << 6,

        /// <summary>
        /// Data is held longer, for long cables.
        /// </summary>
        [Description("Data is held longer, for long cables")]
        SlowCable = 1 << 7,
    }
}

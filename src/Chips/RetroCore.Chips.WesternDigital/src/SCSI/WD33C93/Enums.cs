//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    /// <summary>
    /// The registers of the WD33C93A (data sheet 1990, section 6.2).
    /// </summary>
    /// <remarks>
    /// Registers $03 to $0E hold the command block during Select-and-Transfer and are named so here.
    /// </remarks>
    public enum WD33C93Register : byte
    {
        /// <summary>
        /// The chip's own SCSI address, the clock divider and the advanced features; later the length
        /// of a command block of an unknown group.
        /// </summary>
        [Description("Own ID, clock divider and advanced features; later the length of a command block of an unknown group")]
        [ChipRegisterBits(typeof(WD33C93OwnIdBits), Access = RegisterAccess.ReadWrite)]
        OwnId = 0x00,

        /// <summary>
        /// How data is moved and which conditions stop a command.
        /// </summary>
        [Description("Control: DMA mode, disconnect interrupts and parity")]
        [ChipRegisterBits(typeof(WD33C93ControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x01,

        /// <summary>
        /// How long the chip waits for a target to answer a selection.
        /// </summary>
        [Description("Selection timeout: milliseconds times the clock in MHz divided by 80, 0 = wait for ever")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Timeout = 0x02,

        /// <summary>
        /// First of the twelve command block registers, $03 to $0E.
        /// </summary>
        [Description("Command block, first byte of the SCSI command; for Translate Address the total sectors of a track")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock = 0x03,

        /// <summary>
        /// The logical unit; after Select-and-Transfer the status byte of the target.
        /// </summary>
        [Description("Target LUN: the logical unit; after Select-and-Transfer the status byte the target sent")]
        [ChipRegisterBits(typeof(WD33C93TargetLunBits), Access = RegisterAccess.ReadWrite)]
        TargetLun = 0x0F,

        /// <summary>
        /// How far a Select-and-Transfer has come, or where it must go on.
        /// </summary>
        [Description("Command phase: how far a Select-and-Transfer has come, or where it goes on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandPhase = 0x10,

        /// <summary>
        /// Transfer period and synchronous offset.
        /// </summary>
        [Description("Synchronous transfer: offset and transfer period")]
        [ChipRegisterBits(typeof(WD33C93SynchronousBits), Access = RegisterAccess.ReadWrite)]
        Synchronous = 0x11,

        /// <summary>
        /// Transfer count, bits 23 to 16.
        /// </summary>
        [Description("Transfer count, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CountHigh = 0x12,

        /// <summary>
        /// Transfer count, bits 15 to 8.
        /// </summary>
        [Description("Transfer count, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CountMiddle = 0x13,

        /// <summary>
        /// Transfer count, bits 7 to 0.
        /// </summary>
        [Description("Transfer count, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CountLow = 0x14,

        /// <summary>
        /// The SCSI address to select.
        /// </summary>
        [Description("Destination ID: the SCSI address to select")]
        [ChipRegisterBits(typeof(WD33C93DestinationIdBits), Access = RegisterAccess.ReadWrite)]
        DestinationId = 0x15,

        /// <summary>
        /// Leave for selection and reselection of this chip.
        /// </summary>
        [Description("Source ID: who selected this chip, and whether it answers to selection")]
        [ChipRegisterBits(typeof(WD33C93SourceIdBits), Access = RegisterAccess.ReadWrite)]
        SourceId = 0x16,

        /// <summary>
        /// Why the interrupt came. A read takes the interrupt away.
        /// </summary>
        [Description("SCSI status: why the interrupt came; the read takes the interrupt away")]
        [ChipRegisterBits(typeof(WD33C93StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        ScsiStatus = 0x17,

        /// <summary>
        /// The command; a write starts it.
        /// </summary>
        [Description("Command; the write starts it")]
        [ChipRegisterBits(typeof(WD33C93CommandBits), Access = RegisterAccess.ReadWrite)]
        Command = 0x18,

        /// <summary>
        /// The port into the 12-byte buffer.
        /// </summary>
        [Description("Data: the port into the 12-byte buffer; the read takes the byte out")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x19,

        /// <summary>
        /// The auxiliary status, also read with A0 = 0.
        /// </summary>
        [Description("Auxiliary status; also read with A0 = 0")]
        [ChipRegisterBits(typeof(WD33C93AuxiliaryStatus), Access = RegisterAccess.ReadOnly)]
        AuxiliaryStatus = 0x1F,

        /// <summary>
        /// Command block, second byte of the SCSI command.
        /// </summary>
        [Description("Command block, second byte of the SCSI command; for Translate Address total heads")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock2 = 0x04,

        /// <summary>
        /// Command block, third byte of the SCSI command.
        /// </summary>
        [Description("Command block, third byte of the SCSI command; for Translate Address total cylinders, high")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock3 = 0x05,

        /// <summary>
        /// Command block, fourth byte of the SCSI command.
        /// </summary>
        [Description("Command block, fourth byte of the SCSI command; for Translate Address total cylinders, low")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock4 = 0x06,

        /// <summary>
        /// Command block, fifth byte of the SCSI command.
        /// </summary>
        [Description("Command block, fifth byte of the SCSI command; for Translate Address logical address, highest byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock5 = 0x07,

        /// <summary>
        /// Command block, sixth byte of the SCSI command.
        /// </summary>
        [Description("Command block, sixth byte of the SCSI command; for Translate Address logical address, second byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock6 = 0x08,

        /// <summary>
        /// Command block, seventh byte of the SCSI command.
        /// </summary>
        [Description("Command block, seventh byte of the SCSI command; for Translate Address logical address, third byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock7 = 0x09,

        /// <summary>
        /// Command block, eighth byte of the SCSI command.
        /// </summary>
        [Description("Command block, eighth byte of the SCSI command; for Translate Address logical address, lowest byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock8 = 0x0A,

        /// <summary>
        /// Command block, ninth byte of the SCSI command.
        /// </summary>
        [Description("Command block, ninth byte of the SCSI command; for Translate Address the sector number found")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock9 = 0x0B,

        /// <summary>
        /// Command block, tenth byte of the SCSI command.
        /// </summary>
        [Description("Command block, tenth byte of the SCSI command; for Translate Address the head number found")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock10 = 0x0C,

        /// <summary>
        /// Command block, eleventh byte of the SCSI command.
        /// </summary>
        [Description("Command block, eleventh byte of the SCSI command; for Translate Address the cylinder number found, high")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock11 = 0x0D,

        /// <summary>
        /// Command block, twelfth byte of the SCSI command.
        /// </summary>
        [Description("Command block, twelfth byte of the SCSI command; for Translate Address the cylinder number found, low")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CommandBlock12 = 0x0E,
    }

    /// <summary>
    /// The bits of the auxiliary status (data sheet, section 6.2.1).
    /// </summary>
    [Flags]
    public enum WD33C93AuxiliaryStatus : byte
    {
        /// <summary>
        /// Nothing to tell.
        /// </summary>
        [Description("Nothing to tell")]
        None = 0,

        /// <summary>
        /// DBR: the data register has a byte, or takes one.
        /// </summary>
        [Description("DBR: the data register has a byte, or takes one")]
        DataReady = 0x01,

        /// <summary>
        /// PE: a byte with a parity error. The buses here carry no parity, so it is never set.
        /// </summary>
        [Description("PE: a byte came with wrong parity; never set here, the buses carry no parity")]
        ParityError = 0x02,

        /// <summary>
        /// CIP: the chip is still reading the last command.
        /// </summary>
        [Description("CIP: the chip is still reading the last command")]
        CommandInProgress = 0x10,

        /// <summary>
        /// BSY: a level II command is running.
        /// </summary>
        [Description("BSY: a level II command is running")]
        Busy = 0x20,

        /// <summary>
        /// LCI: the last command came together with an interrupt and was ignored.
        /// </summary>
        [Description("LCI: the last command came together with an interrupt and was ignored")]
        LastCommandIgnored = 0x40,

        /// <summary>
        /// INT: the interrupt pin is up.
        /// </summary>
        [Description("INT: the interrupt pin is up; reading the SCSI status takes it down")]
        Interrupt = 0x80
    }

    /// <summary>
    /// The commands (data sheet, section 7.1). Bit 7 of the register is not part of the command.
    /// </summary>
    public enum WD33C93Command : byte
    {
        /// <summary>
        /// Start again, with the own ID register taken into use.
        /// </summary>
        Reset = 0x00,

        /// <summary>
        /// Stop the running command.
        /// </summary>
        Abort = 0x01,

        /// <summary>
        /// Raise ATN.
        /// </summary>
        AssertAtn = 0x02,

        /// <summary>
        /// Let go of ACK after a message or an unexpected byte.
        /// </summary>
        NegateAck = 0x03,

        /// <summary>
        /// Let go of the bus.
        /// </summary>
        Disconnect = 0x04,

        /// <summary>
        /// Select a target with ATN raised.
        /// </summary>
        SelectWithAtn = 0x06,

        /// <summary>
        /// Select a target.
        /// </summary>
        Select = 0x07,

        /// <summary>
        /// The whole SCSI command, with an Identify message.
        /// </summary>
        SelectWithAtnAndTransfer = 0x08,

        /// <summary>
        /// The whole SCSI command, without an Identify message.
        /// </summary>
        SelectAndTransfer = 0x09,

        /// <summary>
        /// Set the bit that asks for an interrupt when the target disconnects.
        /// </summary>
        SetIntermediateDisconnect = 0x0F,

        /// <summary>
        /// Move bytes in the phase the target has set.
        /// </summary>
        TransferInfo = 0x20
    }

    /// <summary>
    /// The values of the SCSI status register this chip can give (data sheet, section 6.2.19). For the
    /// values that end in the bus phase, the three lines MSG, C/D and I/O are added.
    /// </summary>
    public enum WD33C93Status : byte
    {
        /// <summary>
        /// Reset done.
        /// </summary>
        Reset = 0x00,

        /// <summary>
        /// Reset done, advanced features on.
        /// </summary>
        ResetAdvanced = 0x01,

        /// <summary>
        /// The target is selected.
        /// </summary>
        Selected = 0x11,

        /// <summary>
        /// Select-and-Transfer is done.
        /// </summary>
        SelectAndTransferDone = 0x16,

        /// <summary>
        /// Transfer Info is done; plus the phase the target asks for next.
        /// </summary>
        TransferDone = 0x18,

        /// <summary>
        /// A message byte came in; ACK is held.
        /// </summary>
        MessageInPaused = 0x20,

        /// <summary>
        /// A Save Data Pointer message came in during Select-and-Transfer; ACK is held.
        /// </summary>
        SaveDataPointer = 0x21,

        /// <summary>
        /// The selection was stopped by Abort.
        /// </summary>
        SelectAborted = 0x22,

        /// <summary>
        /// The transfer was stopped by Abort; plus the phase of the bus.
        /// </summary>
        TransferAborted = 0x28,

        /// <summary>
        /// The command does not exist or cannot be given now.
        /// </summary>
        InvalidCommand = 0x40,

        /// <summary>
        /// The target left the bus in the middle of a command.
        /// </summary>
        UnexpectedDisconnect = 0x41,

        /// <summary>
        /// No target answered.
        /// </summary>
        SelectTimeout = 0x42,

        /// <summary>
        /// The target asks for a phase the command does not expect; plus that phase.
        /// </summary>
        UnexpectedPhase = 0x48,

        /// <summary>
        /// The target left the bus.
        /// </summary>
        Disconnected = 0x85,

        /// <summary>
        /// The target raised REQ with no command running; plus the phase.
        /// </summary>
        ServiceRequired = 0x88
    }
}

//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), table 6, figures 5 to 9 and the command table
//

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
        StatusOrDestBusID = 4,

        /// <summary>
        /// Read: why it interrupts; clears the causes. Write: how long to wait for a selected device.
        /// </summary>
        [Description("Read: why it interrupts; clears the causes. Write: how long to wait for a selected device")]
        [ChipRegisterBits(typeof(Ncr53C90InterruptBits), Access = RegisterAccess.ReadHasSideEffects)]
        InterruptOrTimeout = 5,

        /// <summary>
        /// Read: how far a selection came. Write: clocks for each byte of a synchronous transfer.
        /// </summary>
        [Description("Read: how far a selection came. Write: clocks for each byte of a synchronous transfer")]
        [ChipRegisterBits(typeof(Ncr53C90SequenceBits), Access = RegisterAccess.ReadWrite)]
        SequenceStepOrSyncPeriod = 6,

        /// <summary>
        /// Read: bytes in the buffer. Write: how many bytes may wait for an answer.
        /// </summary>
        [Description("Read: bytes in the buffer. Write: how many bytes may wait for an answer")]
        [ChipRegisterBits(typeof(Ncr53C90FifoBits), Access = RegisterAccess.ReadWrite)]
        FIFOFlagsOrSyncOffset = 7,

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
}

//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, section 5.15 "SCSI Interface"
//   AMD MOS Microprocessors and Peripherals Data Book, 1985, Am9516 Universal DMA Controller, figure 3, page 2-402
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Registers that both kinds of SI board have.
    /// </summary>
    public enum Sun3SIWideRegister
    {
        /// <summary>
        /// Bytes still to go through the buffer; the low half of the count on a VME board.
        /// </summary>
        [Description("Bytes still to go through the buffer; the low half of the count on a VME board")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoCount = 0x16,

        /// <summary>
        /// Control and status of the board.
        /// </summary>
        [Description("Control and status of the board")]
        [ChipRegisterBits(typeof(Sun3SICsrBits), Access = RegisterAccess.ReadWrite)]
        Csr = 0x18,
    }

    /// <summary>
    /// Registers of the SI on the processor board.
    /// </summary>
    public enum Sun3SIOnboardWideRegister
    {
        /// <summary>
        /// Value for the DMA controller register that the next one names.
        /// </summary>
        [Description("Value for the DMA controller register that the next one names")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcData = 0x10,

        /// <summary>
        /// Number of the DMA controller register.
        /// </summary>
        [Description("Number of the DMA controller register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcAddress = 0x12,

        /// <summary>
        /// Bytes left in the buffer at the end; the last one is in the high half.
        /// </summary>
        [Description("Bytes left in the buffer at the end; the last one is in the high half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoData = 0x14,
    }

    /// <summary>
    /// Registers of the SI on a VME board.
    /// </summary>
    public enum Sun3SIVmeWideRegister
    {
        /// <summary>
        /// VME address of the transfer.
        /// </summary>
        [Description("VME address of the transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        DmaAddress = 0x08,

        /// <summary>
        /// Bytes of the transfer.
        /// </summary>
        [Description("Bytes of the transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(4)]
        DmaCount = 0x0C,

        /// <summary>
        /// Left-over bytes, first two; not built, reads 0.
        /// </summary>
        [Description("Left-over bytes, first two; not built, reads 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BytePackHigh = 0x1A,

        /// <summary>
        /// Left-over bytes, last two; not built, reads 0.
        /// </summary>
        [Description("Left-over bytes, last two; not built, reads 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BytePackLow = 0x1C,

        /// <summary>
        /// Interrupt vector and VME address modifier.
        /// </summary>
        [Description("Interrupt vector and VME address modifier")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VectorAndModifier = 0x1E,

        /// <summary>
        /// High half of the count.
        /// </summary>
        [Description("High half of the count")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoCountHigh = 0x20,
    }

    /// <summary>
    /// Bits of the control and status register.
    /// </summary>
    [Flags]
    public enum Sun3SICsrBits : ushort
    {
        /// <summary>
        /// 0 holds the SCSI chip in reset.
        /// </summary>
        [Description("0 holds the SCSI chip in reset")]
        ResetController = 1 << 0,

        /// <summary>
        /// 0 clears the buffer logic.
        /// </summary>
        [Description("0 clears the buffer logic")]
        ResetFifo = 1 << 1,

        /// <summary>
        /// The board may interrupt.
        /// </summary>
        [Description("The board may interrupt")]
        InterruptEnable = 1 << 2,

        /// <summary>
        /// 1 = memory to disk, 0 = disk to memory.
        /// </summary>
        [Description("1 = memory to disk, 0 = disk to memory")]
        DmaSend = 1 << 3,

        /// <summary>
        /// Transfers run, VME board.
        /// </summary>
        [Description("Transfers run, VME board")]
        DmaEnable = 1 << 4,

        /// <summary>
        /// Word transfers through the byte-pack register, VME board.
        /// </summary>
        [Description("Word transfers through the byte-pack register, VME board")]
        BytePackControl = 1 << 5,

        /// <summary>
        /// Bytes left over at the end, VME board.
        /// </summary>
        [Description("Bytes left over at the end, VME board")]
        LeftOver = 0x00C0,

        /// <summary>
        /// The DMA controller asks for an interrupt.
        /// </summary>
        [Description("The DMA controller asks for an interrupt")]
        DmaInterrupt = 1 << 8,

        /// <summary>
        /// The SCSI chip asks for an interrupt.
        /// </summary>
        [Description("The SCSI chip asks for an interrupt")]
        ScsiInterrupt = 1 << 9,

        /// <summary>
        /// The buffer is empty.
        /// </summary>
        [Description("The buffer is empty")]
        FifoEmpty = 1 << 10,

        /// <summary>
        /// The buffer is full.
        /// </summary>
        [Description("The buffer is full")]
        FifoFull = 1 << 11,

        /// <summary>
        /// Second byte waits in the buffer register; on the VME board always 1 here.
        /// </summary>
        [Description("Second byte waits in the buffer register; on the VME board always 1 here")]
        VmeModified = 1 << 12,

        /// <summary>
        /// A memory access of the transfer failed.
        /// </summary>
        [Description("A memory access of the transfer failed")]
        DmaBusError = 1 << 13,

        /// <summary>
        /// A register was used while a transfer ran.
        /// </summary>
        [Description("A register was used while a transfer ran")]
        DmaConflict = 1 << 14,

        /// <summary>
        /// A transfer is running.
        /// </summary>
        [Description("A transfer is running")]
        DmaActive = 1 << 15,
    }

    /// <summary>
    /// Registers of the Am9516 DMA controller on the processor board, by the number written to UdcAddress. 2 = channel 2, 1 = channel 1.
    /// </summary>
    public enum Am9516Register
    {
        /// <summary>
        /// Channel 2: count to start again with.
        /// </summary>
        [Description("Channel 2: count to start again with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2BaseCount = 0x34,

        /// <summary>
        /// Channel 1: count to start again with.
        /// </summary>
        [Description("Channel 1: count to start again with")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1BaseCount = 0x36,

        /// <summary>
        /// Channel 2: address B to start again with, low half.
        /// </summary>
        [Description("Channel 2: address B to start again with, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2BaseAddressBLow = 0x04,

        /// <summary>
        /// Channel 1: address B to start again with, low half.
        /// </summary>
        [Description("Channel 1: address B to start again with, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1BaseAddressBLow = 0x06,

        /// <summary>
        /// Channel 2: address B to start again with, upper part and tag.
        /// </summary>
        [Description("Channel 2: address B to start again with, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2BaseAddressBHigh = 0x14,

        /// <summary>
        /// Channel 1: address B to start again with, upper part and tag.
        /// </summary>
        [Description("Channel 1: address B to start again with, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1BaseAddressBHigh = 0x16,

        /// <summary>
        /// Channel 2: address A to start again with, low half.
        /// </summary>
        [Description("Channel 2: address A to start again with, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2BaseAddressALow = 0x0C,

        /// <summary>
        /// Channel 1: address A to start again with, low half.
        /// </summary>
        [Description("Channel 1: address A to start again with, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1BaseAddressALow = 0x0E,

        /// <summary>
        /// Channel 2: address A to start again with, upper part and tag.
        /// </summary>
        [Description("Channel 2: address A to start again with, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2BaseAddressAHigh = 0x1C,

        /// <summary>
        /// Channel 1: address A to start again with, upper part and tag.
        /// </summary>
        [Description("Channel 1: address A to start again with, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1BaseAddressAHigh = 0x1E,

        /// <summary>
        /// Channel 2: address B now, low half.
        /// </summary>
        [Description("Channel 2: address B now, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2AddressBLow = 0x00,

        /// <summary>
        /// Channel 1: address B now, low half.
        /// </summary>
        [Description("Channel 1: address B now, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1AddressBLow = 0x02,

        /// <summary>
        /// Channel 2: address B now, upper part and tag.
        /// </summary>
        [Description("Channel 2: address B now, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2AddressBHigh = 0x10,

        /// <summary>
        /// Channel 1: address B now, upper part and tag.
        /// </summary>
        [Description("Channel 1: address B now, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1AddressBHigh = 0x12,

        /// <summary>
        /// Channel 2: address A now, low half.
        /// </summary>
        [Description("Channel 2: address A now, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2AddressALow = 0x08,

        /// <summary>
        /// Channel 1: address A now, low half.
        /// </summary>
        [Description("Channel 1: address A now, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1AddressALow = 0x0A,

        /// <summary>
        /// Channel 2: address A now, upper part and tag.
        /// </summary>
        [Description("Channel 2: address A now, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2AddressAHigh = 0x18,

        /// <summary>
        /// Channel 1: address A now, upper part and tag.
        /// </summary>
        [Description("Channel 1: address A now, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1AddressAHigh = 0x1A,

        /// <summary>
        /// Channel 2: where the next set of values is in memory, low half.
        /// </summary>
        [Description("Channel 2: where the next set of values is in memory, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2ChainLow = 0x20,

        /// <summary>
        /// Channel 1: where the next set of values is in memory, low half.
        /// </summary>
        [Description("Channel 1: where the next set of values is in memory, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1ChainLow = 0x22,

        /// <summary>
        /// Channel 2: where the next set of values is in memory, upper part and tag.
        /// </summary>
        [Description("Channel 2: where the next set of values is in memory, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2ChainHigh = 0x24,

        /// <summary>
        /// Channel 1: where the next set of values is in memory, upper part and tag.
        /// </summary>
        [Description("Channel 1: where the next set of values is in memory, upper part and tag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1ChainHigh = 0x26,

        /// <summary>
        /// Channel 2: vector and state saved at the last interrupt.
        /// </summary>
        [Description("Channel 2: vector and state saved at the last interrupt")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Channel2InterruptSave = 0x28,

        /// <summary>
        /// Channel 1: vector and state saved at the last interrupt.
        /// </summary>
        [Description("Channel 1: vector and state saved at the last interrupt")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Channel1InterruptSave = 0x2A,

        /// <summary>
        /// Channel 2: write = command, read = status.
        /// </summary>
        [Description("Channel 2: write = command, read = status")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2CommandStatus = 0x2C,

        /// <summary>
        /// Channel 1: write = command, read = status.
        /// </summary>
        [Description("Channel 1: write = command, read = status")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1CommandStatus = 0x2E,

        /// <summary>
        /// Channel 2: transfers left.
        /// </summary>
        [Description("Channel 2: transfers left")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2Count = 0x30,

        /// <summary>
        /// Channel 1: transfers left.
        /// </summary>
        [Description("Channel 1: transfers left")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1Count = 0x32,

        /// <summary>
        /// Settings of the whole chip.
        /// </summary>
        [Description("Settings of the whole chip")]
        [ChipRegisterBits(typeof(Am9516MasterModeBits), Access = RegisterAccess.ReadWrite)]
        MasterMode = 0x38,

        /// <summary>
        /// Channel 2: value to search for.
        /// </summary>
        [Description("Channel 2: value to search for")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2Pattern = 0x48,

        /// <summary>
        /// Channel 1: value to search for.
        /// </summary>
        [Description("Channel 1: value to search for")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1Pattern = 0x4A,

        /// <summary>
        /// Channel 2: bits the search ignores.
        /// </summary>
        [Description("Channel 2: bits the search ignores")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2Mask = 0x4C,

        /// <summary>
        /// Channel 1: bits the search ignores.
        /// </summary>
        [Description("Channel 1: bits the search ignores")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1Mask = 0x4E,

        /// <summary>
        /// Channel 2: how it transfers, low half.
        /// </summary>
        [Description("Channel 2: how it transfers, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2ModeLow = 0x50,

        /// <summary>
        /// Channel 1: how it transfers, low half.
        /// </summary>
        [Description("Channel 1: how it transfers, low half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1ModeLow = 0x52,

        /// <summary>
        /// Channel 2: how it transfers, high half.
        /// </summary>
        [Description("Channel 2: how it transfers, high half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2ModeHigh = 0x54,

        /// <summary>
        /// Channel 1: how it transfers, high half.
        /// </summary>
        [Description("Channel 1: how it transfers, high half")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1ModeHigh = 0x56,

        /// <summary>
        /// Channel 2: interrupt vector.
        /// </summary>
        [Description("Channel 2: interrupt vector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel2InterruptVector = 0x58,

        /// <summary>
        /// Channel 1: interrupt vector.
        /// </summary>
        [Description("Channel 1: interrupt vector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Channel1InterruptVector = 0x5A,
    }

    /// <summary>
    /// Bits of the master mode register.
    /// </summary>
    [Flags]
    public enum Am9516MasterModeBits : ushort
    {
        /// <summary>
        /// The chip may use the bus.
        /// </summary>
        [Description("The chip may use the bus")]
        ChipEnable = 1 << 0,

        /// <summary>
        /// The processor gets the bus between transfers.
        /// </summary>
        [Description("The processor gets the bus between transfers")]
        CpuInterleave = 1 << 1,

        /// <summary>
        /// Slow devices may lengthen an access.
        /// </summary>
        [Description("Slow devices may lengthen an access")]
        WaitEnable = 1 << 2,

        /// <summary>
        /// No vector is given at an interrupt acknowledge.
        /// </summary>
        [Description("No vector is given at an interrupt acknowledge")]
        NoVector = 1 << 3,
    }
}

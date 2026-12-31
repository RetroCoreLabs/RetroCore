//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR89C100 SBus Master I/O Controller (Sun part 801-3137-10, part two), pages 3-39 to 3-59
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Parallel port registers of the DMA2 chip.
    /// </summary>
    public enum Dma2ParallelPortRegister
    {
        /// <summary>
        /// P_CSR: state and control of the transfer.
        /// </summary>
        [Description("P_CSR: state and control of the transfer")]
        [ChipRegisterBits(typeof(Dma2ParallelCsrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        ControlStatus = 0x00,

        /// <summary>
        /// P_ADDR: memory address of the transfer.
        /// </summary>
        [Description("P_ADDR: memory address of the transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        Address = 0x04,

        /// <summary>
        /// P_BCNT: bytes left to transfer.
        /// </summary>
        [Description("P_BCNT: bytes left to transfer")]
        [ChipRegisterBits(typeof(Dma2ParallelByteCountBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        ByteCount = 0x08,

        /// <summary>
        /// The test register of the FIFO. It is not built, so tools do not list it; the bus still has to refuse an access
        /// of the wrong width.
        /// </summary>
        [Description("Test register of the FIFO; not built")]
        [System.ComponentModel.Browsable(false)]
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        TestControlStatus = 0x0C,

        /// <summary>
        /// P_HCR: timing of the strobe.
        /// </summary>
        [Description("P_HCR: timing of the strobe")]
        [ChipRegisterBits(typeof(Dma2ParallelHcrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        HardwareConfiguration = 0x10,

        /// <summary>
        /// P_OCR: how the port and the cable work.
        /// </summary>
        [Description("P_OCR: how the port and the cable work")]
        [ChipRegisterBits(typeof(Dma2ParallelOcrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        OperationConfiguration = 0x12,

        /// <summary>
        /// P_DR: the 8 data lines.
        /// </summary>
        [Description("P_DR: the 8 data lines")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        Data = 0x14,

        /// <summary>
        /// P_TCR: strobe, acknowledge, busy and direction lines.
        /// </summary>
        [Description("P_TCR: strobe, acknowledge, busy and direction lines")]
        [ChipRegisterBits(typeof(Dma2ParallelTcrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        TransferControl = 0x15,

        /// <summary>
        /// P_OR: control lines to the printer.
        /// </summary>
        [Description("P_OR: control lines to the printer")]
        [ChipRegisterBits(typeof(Dma2ParallelOrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(1)]
        Output = 0x16,

        /// <summary>
        /// P_IR: state lines from the printer.
        /// </summary>
        [Description("P_IR: state lines from the printer")]
        [ChipRegisterBits(typeof(Dma2ParallelIrBits), Access = RegisterAccess.ReadOnly)]
        [ChipRegisterWidth(1)]
        Input = 0x17,

        /// <summary>
        /// P_ICR: which lines give an interrupt, and which have.
        /// </summary>
        [Description("P_ICR: which lines give an interrupt, and which have")]
        [ChipRegisterBits(typeof(Dma2ParallelIcrBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        InterruptControl = 0x18,
    }

    /// <summary>
    /// Bits of the byte count register.
    /// </summary>
    [Flags]
    public enum Dma2ParallelByteCountBits : uint
    {
        /// <summary>
        /// Bytes left.
        /// </summary>
        [Description("Bytes left")]
        Count = 0x00FFFFFFu,
    }

    /// <summary>
    /// Bits of the hardware configuration register.
    /// </summary>
    [Flags]
    public enum Dma2ParallelHcrBits : ushort
    {
        /// <summary>
        /// Clocks from data to strobe.
        /// </summary>
        [Description("Clocks from data to strobe")]
        Setup = 0x007F,

        /// <summary>
        /// Clocks the strobe lasts.
        /// </summary>
        [Description("Clocks the strobe lasts")]
        Width = 0x7F00,

        /// <summary>
        /// Test mode of the timing counters.
        /// </summary>
        [Description("Test mode of the timing counters")]
        Test = 1 << 15,
    }

    /// <summary>
    /// Bits of the operation configuration register.
    /// </summary>
    [Flags]
    public enum Dma2ParallelOcrBits : ushort
    {
        /// <summary>
        /// The transfer logic is at rest (read only).
        /// </summary>
        [Description("The transfer logic is at rest (read only)")]
        Idle = 1 << 3,

        /// <summary>
        /// The transfer logic is held in reset.
        /// </summary>
        [Description("The transfer logic is held in reset")]
        SoftReset = 1 << 7,

        /// <summary>
        /// Acknowledge ends each byte.
        /// </summary>
        [Description("Acknowledge ends each byte")]
        AckHandshake = 1 << 8,

        /// <summary>
        /// Busy holds up the next byte.
        /// </summary>
        [Description("Busy holds up the next byte")]
        BusyHandshake = 1 << 9,

        /// <summary>
        /// Lines can be read back for test.
        /// </summary>
        [Description("Lines can be read back for test")]
        Diagnostic = 1 << 10,

        /// <summary>
        /// Acknowledge line is an output while data comes in.
        /// </summary>
        [Description("Acknowledge line is an output while data comes in")]
        AckBothWays = 1 << 11,

        /// <summary>
        /// Busy line is an output while data comes in.
        /// </summary>
        [Description("Busy line is an output while data comes in")]
        BusyBothWays = 1 << 12,

        /// <summary>
        /// Strobe line is an input while data comes in.
        /// </summary>
        [Description("Strobe line is an input while data comes in")]
        StrobeBothWays = 1 << 13,

        /// <summary>
        /// Memory clear fills with ones instead of zeros.
        /// </summary>
        [Description("Memory clear fills with ones instead of zeros")]
        ClearWithOnes = 1 << 14,

        /// <summary>
        /// Memory is filled with a fixed value, without a device.
        /// </summary>
        [Description("Memory is filled with a fixed value, without a device")]
        MemoryClear = 1 << 15,
    }

    /// <summary>
    /// Bits of the transfer control register.
    /// </summary>
    [Flags]
    public enum Dma2ParallelTcrBits : byte
    {
        /// <summary>
        /// Data strobe line.
        /// </summary>
        [Description("Data strobe line")]
        Strobe = 1 << 0,

        /// <summary>
        /// Acknowledge line.
        /// </summary>
        [Description("Acknowledge line")]
        Acknowledge = 1 << 1,

        /// <summary>
        /// Busy line.
        /// </summary>
        [Description("Busy line")]
        Busy = 1 << 2,

        /// <summary>
        /// Direction line: 1 = into the machine.
        /// </summary>
        [Description("Direction line: 1 = into the machine")]
        Direction = 1 << 3,
    }

    /// <summary>
    /// Bits of the output register.
    /// </summary>
    [Flags]
    public enum Dma2ParallelOrBits : byte
    {
        /// <summary>
        /// Select the printer.
        /// </summary>
        [Description("Select the printer")]
        SelectIn = 1 << 0,

        /// <summary>
        /// Automatic line feed.
        /// </summary>
        [Description("Automatic line feed")]
        AutoFeed = 1 << 1,

        /// <summary>
        /// Start the printer afresh.
        /// </summary>
        [Description("Start the printer afresh")]
        Initialize = 1 << 2,
    }

    /// <summary>
    /// Bits of the input register.
    /// </summary>
    [Flags]
    public enum Dma2ParallelIrBits : byte
    {
        /// <summary>
        /// The printer reports an error.
        /// </summary>
        [Description("The printer reports an error")]
        Error = 1 << 0,

        /// <summary>
        /// The printer is on line.
        /// </summary>
        [Description("The printer is on line")]
        Selected = 1 << 1,

        /// <summary>
        /// The printer is out of paper.
        /// </summary>
        [Description("The printer is out of paper")]
        PaperEmpty = 1 << 2,
    }

    /// <summary>
    /// Bits of the interrupt control register; writing 1 to a cause bit clears it.
    /// </summary>
    [Flags]
    public enum Dma2ParallelIcrBits : ushort
    {
        /// <summary>
        /// Error line may interrupt.
        /// </summary>
        [Description("Error line may interrupt")]
        ErrorEnable = 1 << 0,

        /// <summary>
        /// Error line: edge that counts, 1 = rising.
        /// </summary>
        [Description("Error line: edge that counts, 1 = rising")]
        ErrorPolarity = 1 << 1,

        /// <summary>
        /// Select line may interrupt.
        /// </summary>
        [Description("Select line may interrupt")]
        SelectEnable = 1 << 2,

        /// <summary>
        /// Select line: edge that counts, 1 = rising.
        /// </summary>
        [Description("Select line: edge that counts, 1 = rising")]
        SelectPolarity = 1 << 3,

        /// <summary>
        /// Paper line may interrupt.
        /// </summary>
        [Description("Paper line may interrupt")]
        PaperEnable = 1 << 4,

        /// <summary>
        /// Paper line: edge that counts, 1 = rising.
        /// </summary>
        [Description("Paper line: edge that counts, 1 = rising")]
        PaperPolarity = 1 << 5,

        /// <summary>
        /// Busy line may interrupt.
        /// </summary>
        [Description("Busy line may interrupt")]
        BusyEnable = 1 << 6,

        /// <summary>
        /// Busy line: edge that counts, 1 = rising.
        /// </summary>
        [Description("Busy line: edge that counts, 1 = rising")]
        BusyPolarity = 1 << 7,

        /// <summary>
        /// Acknowledge line may interrupt.
        /// </summary>
        [Description("Acknowledge line may interrupt")]
        AcknowledgeEnable = 1 << 8,

        /// <summary>
        /// Strobe line may interrupt.
        /// </summary>
        [Description("Strobe line may interrupt")]
        StrobeEnable = 1 << 9,

        /// <summary>
        /// The error line gave an interrupt.
        /// </summary>
        [Description("The error line gave an interrupt")]
        ErrorCause = 1 << 10,

        /// <summary>
        /// The select line gave an interrupt.
        /// </summary>
        [Description("The select line gave an interrupt")]
        SelectCause = 1 << 11,

        /// <summary>
        /// The paper line gave an interrupt.
        /// </summary>
        [Description("The paper line gave an interrupt")]
        PaperCause = 1 << 12,

        /// <summary>
        /// The busy line gave an interrupt.
        /// </summary>
        [Description("The busy line gave an interrupt")]
        BusyCause = 1 << 13,

        /// <summary>
        /// The acknowledge line gave an interrupt.
        /// </summary>
        [Description("The acknowledge line gave an interrupt")]
        AcknowledgeCause = 1 << 14,

        /// <summary>
        /// The strobe line gave an interrupt.
        /// </summary>
        [Description("The strobe line gave an interrupt")]
        StrobeCause = 1 << 15,
    }
}

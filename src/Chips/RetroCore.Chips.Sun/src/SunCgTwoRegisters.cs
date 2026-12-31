//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Color Graphics Board Hardware Reference Manual 800-1377-02, February 1986, tables 3-3 to 3-6
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Control registers of the board.
    /// </summary>
    public enum SunCgTwoRegister
    {
        /// <summary>
        /// Picture, interrupt and drawing mode; reads move the made-up retrace bit on.
        /// </summary>
        [Description("Picture, interrupt and drawing mode; reads move the made-up retrace bit on")]
        [ChipRegisterBits(typeof(SunCgTwoStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        Status = 0x309000,

        /// <summary>
        /// Which of the 8 bit planes may be read and written, one bit each.
        /// </summary>
        [Description("Which of the 8 bit planes may be read and written, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaneMask = 0x30A000,

        /// <summary>
        /// Which of two pictures is shown, read and written; kept, not used.
        /// </summary>
        [Description("Which of two pictures is shown, read and written; kept, not used")]
        [ChipRegisterBits(typeof(SunCgTwoBufferBits), Access = RegisterAccess.ReadWrite)]
        DoubleBuffer = 0x30B000,

        /// <summary>
        /// Start of the DMA window; kept, not used.
        /// </summary>
        [Description("Start of the DMA window; kept, not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaOrigin = 0x30C000,

        /// <summary>
        /// Width of the DMA window in 16 pixels, less one; kept, not used.
        /// </summary>
        [Description("Width of the DMA window in 16 pixels, less one; kept, not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaWidth = 0x30D000,

        /// <summary>
        /// Counts the vertical retraces; stands still here.
        /// </summary>
        [Description("Counts the vertical retraces; stands still here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FrameCount = 0x30E000,

        /// <summary>
        /// Vector the board gives on the VME bus.
        /// </summary>
        [Description("Vector the board gives on the VME bus")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        InterruptVector = 0x30F000,
    }

    /// <summary>
    /// Bits of the status register.
    /// </summary>
    [Flags]
    public enum SunCgTwoStatusBits : ushort
    {
        /// <summary>
        /// The picture is shown.
        /// </summary>
        [Description("The picture is shown")]
        VideoEnable = 1 << 0,

        /// <summary>
        /// Copies the colour table to the screen side at the next retrace.
        /// </summary>
        [Description("Copies the colour table to the screen side at the next retrace")]
        UpdateColours = 1 << 1,

        /// <summary>
        /// The vertical retrace interrupts.
        /// </summary>
        [Description("The vertical retrace interrupts")]
        InterruptEnable = 1 << 2,

        /// <summary>
        /// How writes go through the raster chips.
        /// </summary>
        [Description("How writes go through the raster chips")]
        DrawMode = 0x0038,

        /// <summary>
        /// An interrupt waits.
        /// </summary>
        [Description("An interrupt waits")]
        Interrupt = 1 << 6,

        /// <summary>
        /// The vertical retrace is on.
        /// </summary>
        [Description("The vertical retrace is on")]
        Retrace = 1 << 7,

        /// <summary>
        /// Size: 0 = 1152 x 900, 1 = 1024 x 1024.
        /// </summary>
        [Description("Size: 0 = 1152 x 900, 1 = 1024 x 1024")]
        Resolution = 1 << 8,

        /// <summary>
        /// Seven free jumpers.
        /// </summary>
        [Description("Seven free jumpers")]
        Jumpers = 0xFE00,
    }

    /// <summary>
    /// Bits of the double buffer register.
    /// </summary>
    [Flags]
    public enum SunCgTwoBufferBits : ushort
    {
        /// <summary>
        /// Copies the colour table at the next retrace.
        /// </summary>
        [Description("Copies the colour table at the next retrace")]
        UpdateColours = 1 << 8,

        /// <summary>
        /// Write a 1; it falls back to 0 after a whole retrace.
        /// </summary>
        [Description("Write a 1; it falls back to 0 after a whole retrace")]
        Wait = 1 << 9,

        /// <summary>
        /// Reads answer at once with no real data.
        /// </summary>
        [Description("Reads answer at once with no real data")]
        FastRead = 1 << 10,

        /// <summary>
        /// Copy direction: 1 = from the screen side.
        /// </summary>
        [Description("Copy direction: 1 = from the screen side")]
        ReadColours = 1 << 11,

        /// <summary>
        /// Picture A cannot be written.
        /// </summary>
        [Description("Picture A cannot be written")]
        NoWriteA = 1 << 12,

        /// <summary>
        /// Picture B cannot be written.
        /// </summary>
        [Description("Picture B cannot be written")]
        NoWriteB = 1 << 13,

        /// <summary>
        /// Reads come from picture B.
        /// </summary>
        [Description("Reads come from picture B")]
        ReadB = 1 << 14,

        /// <summary>
        /// Picture B is shown, from the next retrace.
        /// </summary>
        [Description("Picture B is shown, from the next retrace")]
        ShowB = 1 << 15,
    }

    /// <summary>
    /// Registers of one raster chip.
    /// </summary>
    public enum SunCgTwoRasterRegister
    {
        /// <summary>
        /// Old data from the picture.
        /// </summary>
        [Description("Old data from the picture")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Destination = 0,

        /// <summary>
        /// New data, low word.
        /// </summary>
        [Description("New data, low word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        SourceLow = 1,

        /// <summary>
        /// New data, high word.
        /// </summary>
        [Description("New data, high word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        SourceHigh = 2,

        /// <summary>
        /// Pattern.
        /// </summary>
        [Description("Pattern")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Pattern = 3,

        /// <summary>
        /// Mask for the first word of a line.
        /// </summary>
        [Description("Mask for the first word of a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FirstMask = 4,

        /// <summary>
        /// Mask for the last word of a line.
        /// </summary>
        [Description("Mask for the last word of a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LastMask = 5,

        /// <summary>
        /// How far the new data is moved.
        /// </summary>
        [Description("How far the new data is moved")]
        [ChipRegisterBits(typeof(SunCgTwoShiftBits), Access = RegisterAccess.ReadOnly)]
        Shift = 6,

        /// <summary>
        /// Operation on source, pattern and old data.
        /// </summary>
        [Description("Operation on source, pattern and old data")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Function = 7,

        /// <summary>
        /// Words in a line.
        /// </summary>
        [Description("Words in a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Width = 8,

        /// <summary>
        /// Words left in the line.
        /// </summary>
        [Description("Words left in the line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Counter = 9,

        /// <summary>
        /// Test: output of the chip.
        /// </summary>
        [Description("Test: output of the chip")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DecoderOutput = 10,

        /// <summary>
        /// Test: a write loads the old data.
        /// </summary>
        [Description("Test: a write loads the old data")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LoadDestination = 11,

        /// <summary>
        /// Test: a write loads the new data.
        /// </summary>
        [Description("Test: a write loads the new data")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LoadSource = 12,

        /// <summary>
        /// Free for programs.
        /// </summary>
        [Description("Free for programs")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Flag = 13,
    }

    /// <summary>
    /// Bits of the shift register.
    /// </summary>
    [Flags]
    public enum SunCgTwoShiftBits : ushort
    {
        /// <summary>
        /// Order in which the two source words are filled.
        /// </summary>
        [Description("Order in which the two source words are filled")]
        SourceLoad = 1 << 8,
    }
}

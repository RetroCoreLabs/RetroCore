//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun P4 Bus Specification 1.0, 10 July 1987 (P4 card)
//   Sun-2 Architecture Manual, December 1983, "Video Control Register" (Multibus and on-board CSR)
//   SPARCstation 1 S4 Chip Set, January 1990, S4-Video (SBus card)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Register of the older black and white boards.
    /// </summary>
    public enum SunBwTwoCsrRegister
    {
        /// <summary>
        /// Picture, copy mode and interrupt.
        /// </summary>
        [Description("Picture, copy mode and interrupt")]
        [ChipRegisterBits(typeof(SunBwTwoCsrBits), Access = RegisterAccess.ReadWrite)]
        Control = 0,
    }

    /// <summary>
    /// Bits of the control register.
    /// </summary>
    [Flags]
    public enum SunBwTwoCsrBits : ushort
    {
        /// <summary>
        /// Address bits 22 to 17 of the main memory that is copied to the screen.
        /// </summary>
        [Description("Address bits 22 to 17 of the main memory that is copied to the screen")]
        CopyBase = 0x007E,

        /// <summary>
        /// Jumper: the screen is 1024 x 1024.
        /// </summary>
        [Description("Jumper: the screen is 1024 x 1024")]
        HighResolution = 1 << 8,

        /// <summary>
        /// Jumper: a colour board is fitted.
        /// </summary>
        [Description("Jumper: a colour board is fitted")]
        ColourJumper = 1 << 9,

        /// <summary>
        /// Free jumper A.
        /// </summary>
        [Description("Free jumper A")]
        JumperA = 1 << 10,

        /// <summary>
        /// Free jumper B.
        /// </summary>
        [Description("Free jumper B")]
        JumperB = 1 << 11,

        /// <summary>
        /// An interrupt waits.
        /// </summary>
        [Description("An interrupt waits")]
        Interrupt = 1 << 12,

        /// <summary>
        /// The vertical retrace interrupts.
        /// </summary>
        [Description("The vertical retrace interrupts")]
        InterruptEnable = 1 << 13,

        /// <summary>
        /// Writes to main memory go to the screen as well.
        /// </summary>
        [Description("Writes to main memory go to the screen as well")]
        CopyEnable = 1 << 14,

        /// <summary>
        /// The picture is shown.
        /// </summary>
        [Description("The picture is shown")]
        VideoEnable = 1 << 15,
    }

    /// <summary>
    /// Registers of the S4-Video chip.
    /// </summary>
    public enum SunS4VideoRegister
    {
        /// <summary>
        /// Interrupt, picture, timing and clock.
        /// </summary>
        [Description("Interrupt, picture, timing and clock")]
        [ChipRegisterBits(typeof(SunS4VideoControlBits), Access = RegisterAccess.ReadWrite)]
        MasterControl = 0x10,

        /// <summary>
        /// Interrupt, monitor and memory type; a write clears the interrupt.
        /// </summary>
        [Description("Interrupt, monitor and memory type; a write clears the interrupt")]
        [ChipRegisterBits(typeof(SunS4VideoStatusBits), Access = RegisterAccess.ReadWrite)]
        Status = 0x11,

        /// <summary>
        /// First address of the cursor; kept, not used.
        /// </summary>
        [Description("First address of the cursor; kept, not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorStart = 0x12,

        /// <summary>
        /// Last address of the cursor; kept, not used.
        /// </summary>
        [Description("Last address of the cursor; kept, not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorEnd = 0x13,

        /// <summary>
        /// Length of a line, in 8 pixels less one.
        /// </summary>
        [Description("Length of a line, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalBlankSet = 0x14,

        /// <summary>
        /// Where a line starts to show, in 8 pixels less one.
        /// </summary>
        [Description("Where a line starts to show, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalBlankClear = 0x15,

        /// <summary>
        /// Start of the horizontal sync, in 8 pixels less one.
        /// </summary>
        [Description("Start of the horizontal sync, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSyncSet = 0x16,

        /// <summary>
        /// End of the horizontal sync, in 8 pixels less one.
        /// </summary>
        [Description("End of the horizontal sync, in 8 pixels less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSyncClear = 0x17,

        /// <summary>
        /// End of the horizontal sync during the vertical blank.
        /// </summary>
        [Description("End of the horizontal sync during the vertical blank")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CompositeSyncClear = 0x18,

        /// <summary>
        /// Number of lines, bits 11 to 8.
        /// </summary>
        [Description("Number of lines, bits 11 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalBlankSetHigh = 0x19,

        /// <summary>
        /// Number of lines less one, bits 7 to 0.
        /// </summary>
        [Description("Number of lines less one, bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalBlankSetLow = 0x1A,

        /// <summary>
        /// First line that shows, less one.
        /// </summary>
        [Description("First line that shows, less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalBlankClear = 0x1B,

        /// <summary>
        /// Line where the vertical sync starts.
        /// </summary>
        [Description("Line where the vertical sync starts")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSyncSet = 0x1C,

        /// <summary>
        /// Line where the vertical sync ends.
        /// </summary>
        [Description("Line where the vertical sync ends")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSyncClear = 0x1D,

        /// <summary>
        /// When memory transfers stop; kept, not used.
        /// </summary>
        [Description("When memory transfers stop; kept, not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferHoldOffSet = 0x1E,

        /// <summary>
        /// When memory transfers go on; kept, not used.
        /// </summary>
        [Description("When memory transfers go on; kept, not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TransferHoldOffClear = 0x1F,
    }
}

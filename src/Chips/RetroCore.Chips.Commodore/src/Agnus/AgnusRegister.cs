//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    /// <summary>
    /// The registers of Agnus. The number of each is its offset from $DFF000.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix A (register summary) and appendix B (registers in address order).
    /// </remarks>
    public enum AgnusRegister
    {
        /// <summary>
        /// DMA switches and the state of the blitter. A program sets them through DMACON, $096.
        /// </summary>
        [Description("DMA switches and the state of the blitter. A program sets them through DMACON, $096")]
        [ChipRegisterBits(typeof(AmigaDmaBits), Access = RegisterAccess.ReadOnly)]
        DMACONR = 0x02,

        /// <summary>
        /// Beam: high part of the line, kind of chip, long or short picture.
        /// </summary>
        [Description("Beam: high part of the line, kind of chip, long or short picture")]
        [ChipRegisterBits(typeof(AgnusBeamHighBits), Access = RegisterAccess.ReadOnly)]
        VPOSR = 0x04,

        /// <summary>
        /// Beam: line and column now.
        /// </summary>
        [Description("Beam: line and column now")]
        [ChipRegisterBits(typeof(AgnusBeamBits), Access = RegisterAccess.ReadOnly)]
        VHPOSR = 0x06,

        /// <summary>
        /// Disk pointer: where the disk DMA is in memory. Write only; shows what the chip holds.
        /// </summary>
        [Description("Disk pointer: where the disk DMA is in memory. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        DSKPT = 0x20,

        /// <summary>
        /// Whether the copper may write to the registers below $080. Write only; shows what the chip holds.
        /// </summary>
        [Description("Whether the copper may write to the registers below $080. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AgnusCopperControlBits), Access = RegisterAccess.WriteOnly)]
        COPCON = 0x2E,

        /// <summary>
        /// Blitter: shift of source A, channels used, logic function. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: shift of source A, channels used, logic function. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AgnusBlitterControl0Bits), Access = RegisterAccess.WriteOnly)]
        BLTCON0 = 0x40,

        /// <summary>
        /// Blitter: shift of source B, fill, line drawing. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: shift of source B, fill, line drawing. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AgnusBlitterControl1Bits), Access = RegisterAccess.WriteOnly)]
        BLTCON1 = 0x42,

        /// <summary>
        /// Blitter: mask for the first word of a line of source A. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: mask for the first word of a line of source A. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTAFWM = 0x44,

        /// <summary>
        /// Blitter: mask for the last word of a line of source A. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: mask for the last word of a line of source A. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTALWM = 0x46,

        /// <summary>
        /// Blitter: pointer of source C, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: pointer of source C, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BLTCPT = 0x48,

        /// <summary>
        /// Blitter: pointer of source B, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: pointer of source B, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BLTBPT = 0x4C,

        /// <summary>
        /// Blitter: pointer of source A, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: pointer of source A, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BLTAPT = 0x50,

        /// <summary>
        /// Blitter: pointer of the destination, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: pointer of the destination, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BLTDPT = 0x54,

        /// <summary>
        /// Blitter: bytes added to pointer C after each line. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: bytes added to pointer C after each line. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTCMOD = 0x60,

        /// <summary>
        /// Blitter: bytes added to pointer B after each line. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: bytes added to pointer B after each line. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTBMOD = 0x62,

        /// <summary>
        /// Blitter: bytes added to pointer A after each line. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: bytes added to pointer A after each line. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTAMOD = 0x64,

        /// <summary>
        /// Blitter: bytes added to the destination pointer after each line. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: bytes added to the destination pointer after each line. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTDMOD = 0x66,

        /// <summary>
        /// Blitter: the word held for source C. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: the word held for source C. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTCDAT = 0x70,

        /// <summary>
        /// Blitter: the word held for source B. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: the word held for source B. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTBDAT = 0x72,

        /// <summary>
        /// Blitter: the word held for source A. Write only; shows what the chip holds.
        /// </summary>
        [Description("Blitter: the word held for source A. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BLTADAT = 0x74,

        /// <summary>
        /// Copper: start of list 1. Write only; shows what the chip holds.
        /// </summary>
        [Description("Copper: start of list 1. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        COP1LC = 0x80,

        /// <summary>
        /// Copper: start of list 2. Write only; shows what the chip holds.
        /// </summary>
        [Description("Copper: start of list 2. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        COP2LC = 0x84,

        /// <summary>
        /// Display window: top and left edge. Write only; shows what the chip holds.
        /// </summary>
        [Description("Display window: top and left edge. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaWindowBits), Access = RegisterAccess.WriteOnly)]
        DIWSTRT = 0x8E,

        /// <summary>
        /// Display window: bottom and right edge. Write only; shows what the chip holds.
        /// </summary>
        [Description("Display window: bottom and right edge. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaWindowBits), Access = RegisterAccess.WriteOnly)]
        DIWSTOP = 0x90,

        /// <summary>
        /// Bitplane fetch: column where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane fetch: column where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DDFSTRT = 0x92,

        /// <summary>
        /// Bitplane fetch: column where it ends. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane fetch: column where it ends. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DDFSTOP = 0x94,

        /// <summary>
        /// Sound channel 0: start of the samples. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 0: start of the samples. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        AUD0LC = 0xA0,

        /// <summary>
        /// Sound channel 1: start of the samples. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 1: start of the samples. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        AUD1LC = 0xB0,

        /// <summary>
        /// Sound channel 2: start of the samples. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 2: start of the samples. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        AUD2LC = 0xC0,

        /// <summary>
        /// Sound channel 3: start of the samples. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sound channel 3: start of the samples. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        AUD3LC = 0xD0,

        /// <summary>
        /// Pointer of bitplane 1, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 1, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL1PT = 0xE0,

        /// <summary>
        /// Pointer of bitplane 2, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 2, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL2PT = 0xE4,

        /// <summary>
        /// Pointer of bitplane 3, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 3, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL3PT = 0xE8,

        /// <summary>
        /// Pointer of bitplane 4, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 4, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL4PT = 0xEC,

        /// <summary>
        /// Pointer of bitplane 5, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 5, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL5PT = 0xF0,

        /// <summary>
        /// Pointer of bitplane 6, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 6, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL6PT = 0xF4,

        /// <summary>
        /// Bitplanes: how many, resolution, interlace. Write only; shows what the chip holds; Denise holds it too.
        /// </summary>
        [Description("Bitplanes: how many, resolution, interlace. Write only; shows what the chip holds; Denise holds it too")]
        [ChipRegisterBits(typeof(AmigaPlaneControl0Bits), Access = RegisterAccess.WriteOnly)]
        BPLCON0 = 0x100,

        /// <summary>
        /// Bytes added to the pointers of the odd planes after each line. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bytes added to the pointers of the odd planes after each line. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL1MOD = 0x108,

        /// <summary>
        /// Bytes added to the pointers of the even planes after each line. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bytes added to the pointers of the even planes after each line. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL2MOD = 0x10A,

        /// <summary>
        /// Pointer of sprite 0, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 0, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR0PT = 0x120,

        /// <summary>
        /// Pointer of sprite 1, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 1, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR1PT = 0x124,

        /// <summary>
        /// Pointer of sprite 2, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 2, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR2PT = 0x128,

        /// <summary>
        /// Pointer of sprite 3, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 3, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR3PT = 0x12C,

        /// <summary>
        /// Pointer of sprite 4, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 4, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR4PT = 0x130,

        /// <summary>
        /// Pointer of sprite 5, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 5, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR5PT = 0x134,

        /// <summary>
        /// Pointer of sprite 6, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 6, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR6PT = 0x138,

        /// <summary>
        /// Pointer of sprite 7, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of sprite 7, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        SPR7PT = 0x13C,
    }

    /// <summary>
    /// VPOSR.
    /// </summary>
    [Flags]
    public enum AgnusBeamHighBits : ushort
    {
        /// <summary>
        /// Line, bit 8.
        /// </summary>
        [Description("Line, bit 8")]
        Line8 = 1 << 0,

        /// <summary>
        /// Kind of chip: 0 = original PAL Agnus, $23 = PAL Alice.
        /// </summary>
        [Description("Kind of chip: 0 = original PAL Agnus, $23 = PAL Alice")]
        Identity = 0x7F00,

        /// <summary>
        /// Long picture (always 1 without interlace).
        /// </summary>
        [Description("Long picture (always 1 without interlace)")]
        LongFrame = 1 << 15,
    }

    /// <summary>
    /// VHPOSR.
    /// </summary>
    [Flags]
    public enum AgnusBeamBits : ushort
    {
        /// <summary>
        /// Column, in colour clocks of 280 ns.
        /// </summary>
        [Description("Column, in colour clocks of 280 ns")]
        Column = 0x00FF,

        /// <summary>
        /// Line, bits 7 to 0.
        /// </summary>
        [Description("Line, bits 7 to 0")]
        Line = 0xFF00,
    }

    /// <summary>
    /// COPCON.
    /// </summary>
    [Flags]
    public enum AgnusCopperControlBits : ushort
    {
        /// <summary>
        /// The copper may write to the registers below $080.
        /// </summary>
        [Description("The copper may write to the registers below $080")]
        CDANG = 1 << 1,
    }

    /// <summary>
    /// BLTCON0.
    /// </summary>
    [Flags]
    public enum AgnusBlitterControl0Bits : ushort
    {
        /// <summary>
        /// Logic function of A, B and C, one bit for each of the eight cases.
        /// </summary>
        [Description("Logic function of A, B and C, one bit for each of the eight cases")]
        Function = 0x00FF,

        /// <summary>
        /// The result is written to memory.
        /// </summary>
        [Description("The result is written to memory")]
        USED = 1 << 8,

        /// <summary>
        /// Source C is read.
        /// </summary>
        [Description("Source C is read")]
        USEC = 1 << 9,

        /// <summary>
        /// Source B is read.
        /// </summary>
        [Description("Source B is read")]
        USEB = 1 << 10,

        /// <summary>
        /// Source A is read.
        /// </summary>
        [Description("Source A is read")]
        USEA = 1 << 11,

        /// <summary>
        /// Source A shifted right, in dots.
        /// </summary>
        [Description("Source A shifted right, in dots")]
        ShiftA = 0xF000,
    }

    /// <summary>
    /// BLTCON1. Bits 2 to 4 have another meaning when a line is drawn.
    /// </summary>
    [Flags]
    public enum AgnusBlitterControl1Bits : ushort
    {
        /// <summary>
        /// 1 = draws a line, 0 = copies an area.
        /// </summary>
        [Description("1 = draws a line, 0 = copies an area")]
        LINE = 1 << 0,

        /// <summary>
        /// Area: works backwards. Line: one dot in each row.
        /// </summary>
        [Description("Area: works backwards. Line: one dot in each row")]
        DESC = 1 << 1,

        /// <summary>
        /// Area: the fill begins inside. Line: AUL, direction.
        /// </summary>
        [Description("Area: the fill begins inside. Line: AUL, direction")]
        FCI = 1 << 2,

        /// <summary>
        /// Area: fills. Line: SUL, direction.
        /// </summary>
        [Description("Area: fills. Line: SUL, direction")]
        IFE = 1 << 3,

        /// <summary>
        /// Area: fills, one edge left out. Line: SUD, direction.
        /// </summary>
        [Description("Area: fills, one edge left out. Line: SUD, direction")]
        EFE = 1 << 4,

        /// <summary>
        /// Line: the running error is negative.
        /// </summary>
        [Description("Line: the running error is negative")]
        SIGN = 1 << 6,

        /// <summary>
        /// Area: the result is not put on the bus.
        /// </summary>
        [Description("Area: the result is not put on the bus")]
        DOFF = 1 << 7,

        /// <summary>
        /// Source B shifted right, in dots. Line: place in the pattern.
        /// </summary>
        [Description("Source B shifted right, in dots. Line: place in the pattern")]
        ShiftB = 0xF000,
    }
}

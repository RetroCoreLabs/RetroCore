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
    /// The registers of Alice. The number of each is its offset from $DFF000.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix A (register summary) and appendix B (registers in address order). The
    /// registers of the advanced chip set: AA chip set specification.
    /// </remarks>
    public enum AliceRegister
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
        [ChipRegisterBits(typeof(AliceBeamHighBits), Access = RegisterAccess.ReadOnly)]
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
        /// Pointer of bitplane 7, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 7, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL7PT = 0xF8,

        /// <summary>
        /// Pointer of bitplane 8, where it is now. Write only; shows what the chip holds.
        /// </summary>
        [Description("Pointer of bitplane 8, where it is now. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        [ChipRegisterWidth(4)]
        BPL8PT = 0xFC,

        /// <summary>
        /// Bitplanes: how many, resolution, interlace. Write only; shows what the chip holds; Lisa holds it too.
        /// </summary>
        [Description("Bitplanes: how many, resolution, interlace. Write only; shows what the chip holds; Lisa holds it too")]
        [ChipRegisterBits(typeof(AmigaPlaneControl0AgaBits), Access = RegisterAccess.WriteOnly)]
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

        /// <summary>
        /// Clocks in a line, minus 1; used when BEAMCON0 says so. Write only; shows what the chip holds.
        /// </summary>
        [Description("Clocks in a line, minus 1; used when BEAMCON0 says so. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        HTOTAL = 0x1C0,

        /// <summary>
        /// Lines in a short picture, minus 1; used when BEAMCON0 says so. Write only; shows what the chip holds.
        /// </summary>
        [Description("Lines in a short picture, minus 1; used when BEAMCON0 says so. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        VTOTAL = 0x1C8,

        /// <summary>
        /// Line on which the vertical blank begins; used when BEAMCON0 says so. Write only; shows what the chip holds.
        /// </summary>
        [Description("Line on which the vertical blank begins; used when BEAMCON0 says so. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        VBSTRT = 0x1CC,

        /// <summary>
        /// Line on which the vertical blank ends; used when BEAMCON0 says so. Write only; shows what the chip holds.
        /// </summary>
        [Description("Line on which the vertical blank ends; used when BEAMCON0 says so. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        VBSTOP = 0x1CE,

        /// <summary>
        /// Beam: PAL or NTSC, and which of the lengths a program sets. Write only; shows what the chip holds.
        /// </summary>
        [Description("Beam: PAL or NTSC, and which of the lengths a program sets. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AliceBeamControlBits), Access = RegisterAccess.WriteOnly)]
        BEAMCON0 = 0x1DC,

        /// <summary>
        /// Display window: the high bits. Write only; shows what the chip holds; Lisa holds it too.
        /// </summary>
        [Description("Display window: the high bits. Write only; shows what the chip holds; Lisa holds it too")]
        [ChipRegisterBits(typeof(AmigaWindowHighBits), Access = RegisterAccess.WriteOnly)]
        DIWHIGH = 0x1E4,

        /// <summary>
        /// Width of the bitplane and sprite fetches. Write only; shows what the chip holds; Lisa holds it too.
        /// </summary>
        [Description("Width of the bitplane and sprite fetches. Write only; shows what the chip holds; Lisa holds it too")]
        [ChipRegisterBits(typeof(AmigaFetchModeBits), Access = RegisterAccess.WriteOnly)]
        FMODE = 0x1FC,
    }

    /// <summary>
    /// Bits of VPOSR on the enhanced and the advanced chip set.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix A and appendix C.
    /// </remarks>
    [Flags]
    public enum AliceBeamHighBits : ushort
    {
        /// <summary>
        /// Line, bits 10 to 8.
        /// </summary>
        [Description("Line, bits 10 to 8")]
        Line = 0x0007,

        /// <summary>
        /// Long line: one clock more, every second line of NTSC.
        /// </summary>
        [Description("Long line: one clock more, every second line of NTSC")]
        LongLine = 1 << 7,

        /// <summary>
        /// Kind of chip: $20 = PAL Agnus 8372B, $23 = PAL Alice.
        /// </summary>
        [Description("Kind of chip: $20 = PAL Agnus 8372B, $23 = PAL Alice")]
        Identity = 0x7F00,

        /// <summary>
        /// Long picture (always 1 without interlace).
        /// </summary>
        [Description("Long picture (always 1 without interlace)")]
        LongFrame = 1 << 15,
    }

    /// <summary>
    /// Bits of BEAMCON0. Those of the sync and composite blank signals are left out: they are not built.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix C, "New BEAMCON0 Register".
    /// </remarks>
    [Flags]
    public enum AliceBeamControlBits : ushort
    {
        /// <summary>
        /// PAL: 312 lines and no long lines (0 = NTSC, 262 lines).
        /// </summary>
        [Description("PAL: 312 lines and no long lines (0 = NTSC, 262 lines)")]
        PAL = 1 << 5,

        /// <summary>
        /// HTOTAL and VTOTAL give the lengths of a line and of a picture.
        /// </summary>
        [Description("HTOTAL and VTOTAL give the lengths of a line and of a picture")]
        VARBEAMEN = 1 << 7,

        /// <summary>
        /// No long lines.
        /// </summary>
        [Description("No long lines")]
        LOLDIS = 1 << 11,

        /// <summary>
        /// VBSTRT and VBSTOP give the vertical blank.
        /// </summary>
        [Description("VBSTRT and VBSTOP give the vertical blank")]
        VARVBEN = 1 << 12,

        /// <summary>
        /// The fixed limits of the bitplane fetch and of the display window are off.
        /// </summary>
        [Description("The fixed limits of the bitplane fetch and of the display window are off")]
        HARDDIS = 1 << 14,
    }
}

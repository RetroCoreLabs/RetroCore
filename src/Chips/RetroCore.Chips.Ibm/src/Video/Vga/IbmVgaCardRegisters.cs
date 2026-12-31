//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   IBM VGA XGA Technical Reference Manual, May 1992 (preliminary draft): General Registers 2-42 to 2-46, Sequencer 2-47 to 2-54, CRT Controller 2-55 to 2-77, Graphics Controller 2-78 to 2-88, Attribute Controller 2-89 to 2-96, Video DAC 2-104 to 2-106
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Ibm.Video.Vga
{
    /// <summary>
    /// Every register of the IBM VGA, for the register list of the tools.
    /// </summary>
    public enum VgaCardRegister
    {
        /// <summary>
        /// R00 horizontal total.
        /// </summary>
        [Description("R00 horizontal total: character clocks per line, less 5")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcHorizontalTotal = 0x000,

        /// <summary>
        /// R01 horizontal display-enable end.
        /// </summary>
        [Description("R01 horizontal display-enable end: characters shown per line, less 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcHorizontalDisplayEnd = 0x001,

        /// <summary>
        /// R02 start horizontal blanking.
        /// </summary>
        [Description("R02 start horizontal blanking: character count where blanking starts")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcStartHorizontalBlanking = 0x002,

        /// <summary>
        /// R03 end horizontal blanking, and the skew of the display-enable signal.
        /// </summary>
        [Description("R03 end horizontal blanking, and the skew of the display-enable signal")]
        [ChipRegisterBits(typeof(VgaEndHorizontalBlankingBits), Access = RegisterAccess.ReadWrite)]
        CrtcEndHorizontalBlanking = 0x003,

        /// <summary>
        /// R04 start horizontal retrace.
        /// </summary>
        [Description("R04 start horizontal retrace: character count where the sync pulse starts")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcStartHorizontalRetrace = 0x004,

        /// <summary>
        /// R05 end horizontal retrace, and bit 5 of the end of blanking.
        /// </summary>
        [Description("R05 end horizontal retrace, and bit 5 of the end of blanking")]
        [ChipRegisterBits(typeof(VgaEndHorizontalRetraceBits), Access = RegisterAccess.ReadWrite)]
        CrtcEndHorizontalRetrace = 0x005,

        /// <summary>
        /// R06 vertical total, bits 7 to 0.
        /// </summary>
        [Description("R06 vertical total, bits 7 to 0: scan lines per frame, less 2; bits 8 and 9 are in R07")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcVerticalTotal = 0x006,

        /// <summary>
        /// R07 overflow.
        /// </summary>
        [Description("R07 overflow: the high bits of the vertical timing registers")]
        [ChipRegisterBits(typeof(VgaOverflowBits), Access = RegisterAccess.ReadWrite)]
        CrtcOverflow = 0x007,

        /// <summary>
        /// R08 preset row scan and byte panning.
        /// </summary>
        [Description("R08 preset row scan and byte panning")]
        [ChipRegisterBits(typeof(VgaPresetRowScanBits), Access = RegisterAccess.ReadWrite)]
        CrtcPresetRowScan = 0x008,

        /// <summary>
        /// R09 maximum scan line.
        /// </summary>
        [Description("R09 maximum scan line: height of a character row, and line doubling")]
        [ChipRegisterBits(typeof(VgaMaximumScanLineBits), Access = RegisterAccess.ReadWrite)]
        CrtcMaximumScanLine = 0x009,

        /// <summary>
        /// R0A cursor start line, and cursor off.
        /// </summary>
        [Description("R0A cursor start line, and cursor off")]
        [ChipRegisterBits(typeof(VgaCursorStartBits), Access = RegisterAccess.ReadWrite)]
        CrtcCursorStart = 0x00A,

        /// <summary>
        /// R0B cursor end line, and cursor skew.
        /// </summary>
        [Description("R0B cursor end line, and cursor skew")]
        [ChipRegisterBits(typeof(VgaCursorEndBits), Access = RegisterAccess.ReadWrite)]
        CrtcCursorEnd = 0x00B,

        /// <summary>
        /// R0C start address, bits 15 to 8.
        /// </summary>
        [Description("R0C start address, bits 15 to 8: first display memory address shown")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcStartAddressHigh = 0x00C,

        /// <summary>
        /// R0D start address, bits 7 to 0.
        /// </summary>
        [Description("R0D start address, bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcStartAddressLow = 0x00D,

        /// <summary>
        /// R0E cursor location, bits 15 to 8.
        /// </summary>
        [Description("R0E cursor location, bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcCursorLocationHigh = 0x00E,

        /// <summary>
        /// R0F cursor location, bits 7 to 0.
        /// </summary>
        [Description("R0F cursor location, bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcCursorLocationLow = 0x00F,

        /// <summary>
        /// R10 vertical retrace start, bits 7 to 0.
        /// </summary>
        [Description("R10 vertical retrace start, bits 7 to 0; the higher bits are in R07")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcVerticalRetraceStart = 0x010,

        /// <summary>
        /// R11 vertical retrace end, vertical interrupt control, and protection of R00 to R07.
        /// </summary>
        [Description("R11 vertical retrace end, vertical interrupt control, and protection of R00 to R07")]
        [ChipRegisterBits(typeof(VgaVerticalRetraceEndBits), Access = RegisterAccess.ReadWrite)]
        CrtcVerticalRetraceEnd = 0x011,

        /// <summary>
        /// R12 vertical display-enable end, bits 7 to 0.
        /// </summary>
        [Description("R12 vertical display-enable end, bits 7 to 0: scan lines shown, less 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcVerticalDisplayEnd = 0x012,

        /// <summary>
        /// R13 offset.
        /// </summary>
        [Description("R13 offset: width of a row in display memory")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcOffset = 0x013,

        /// <summary>
        /// R14 underline location, and doubleword addressing.
        /// </summary>
        [Description("R14 underline location, and doubleword addressing")]
        [ChipRegisterBits(typeof(VgaUnderlineLocationBits), Access = RegisterAccess.ReadWrite)]
        CrtcUnderlineLocation = 0x014,

        /// <summary>
        /// R15 start vertical blanking, bits 7 to 0.
        /// </summary>
        [Description("R15 start vertical blanking, bits 7 to 0; bit 8 is in R07, bit 9 in R09")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcStartVerticalBlanking = 0x015,

        /// <summary>
        /// R16 end vertical blanking.
        /// </summary>
        [Description("R16 end vertical blanking")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcEndVerticalBlanking = 0x016,

        /// <summary>
        /// R17 CRT mode control.
        /// </summary>
        [Description("R17 CRT mode control")]
        [ChipRegisterBits(typeof(VgaCrtcModeControlBits), Access = RegisterAccess.ReadWrite)]
        CrtcModeControl = 0x017,

        /// <summary>
        /// R18 line compare, bits 7 to 0.
        /// </summary>
        [Description("R18 line compare, bits 7 to 0: scan line where the split screen starts; bit 8 is in R07, bit 9 in R09")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcLineCompare = 0x018,

        /// <summary>
        /// SR0 reset.
        /// </summary>
        [Description("SR0 reset: both bits must be 1 for the sequencer to run")]
        [ChipRegisterBits(typeof(VgaSequencerResetBits), Access = RegisterAccess.ReadWrite)]
        SequencerReset = 0x100,

        /// <summary>
        /// SR1 clocking mode.
        /// </summary>
        [Description("SR1 clocking mode: character width, shift load, dot clock, screen off")]
        [ChipRegisterBits(typeof(VgaSequencerClockingBits), Access = RegisterAccess.ReadWrite)]
        SequencerClockingMode = 0x101,

        /// <summary>
        /// SR2 map mask.
        /// </summary>
        [Description("SR2 map mask: the maps the processor can write")]
        [ChipRegisterBits(typeof(VgaMapMaskBits), Access = RegisterAccess.ReadWrite)]
        SequencerMapMask = 0x102,

        /// <summary>
        /// SR3 character map select.
        /// </summary>
        [Description("SR3 character map select: the font tables A and B in map 2")]
        [ChipRegisterBits(typeof(VgaCharacterMapSelectBits), Access = RegisterAccess.ReadWrite)]
        SequencerCharacterMapSelect = 0x103,

        /// <summary>
        /// SR4 memory mode.
        /// </summary>
        [Description("SR4 memory mode: extended memory, odd/even, chain 4")]
        [ChipRegisterBits(typeof(VgaSequencerMemoryModeBits), Access = RegisterAccess.ReadWrite)]
        SequencerMemoryMode = 0x104,

        /// <summary>
        /// GR0 set/reset.
        /// </summary>
        [Description("GR0 set/reset: the value written to each map where set/reset is enabled")]
        [ChipRegisterBits(typeof(VgaMapMaskBits), Access = RegisterAccess.ReadWrite)]
        GraphicsSetReset = 0x200,

        /// <summary>
        /// GR1 enable set/reset for each map.
        /// </summary>
        [Description("GR1 enable set/reset for each map")]
        [ChipRegisterBits(typeof(VgaMapMaskBits), Access = RegisterAccess.ReadWrite)]
        GraphicsEnableSetReset = 0x201,

        /// <summary>
        /// GR2 colour compare.
        /// </summary>
        [Description("GR2 colour compare: the colour looked for in read mode 1")]
        [ChipRegisterBits(typeof(VgaMapMaskBits), Access = RegisterAccess.ReadWrite)]
        GraphicsColorCompare = 0x202,

        /// <summary>
        /// GR3 data rotate count and logical function.
        /// </summary>
        [Description("GR3 data rotate count and logical function")]
        [ChipRegisterBits(typeof(VgaDataRotateBits), Access = RegisterAccess.ReadWrite)]
        GraphicsDataRotate = 0x203,

        /// <summary>
        /// GR4 read map select.
        /// </summary>
        [Description("GR4 read map select: the map read in read mode 0, bits 1 and 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsReadMapSelect = 0x204,

        /// <summary>
        /// GR5 graphics mode.
        /// </summary>
        [Description("GR5 graphics mode: write mode, read mode, shift register mode")]
        [ChipRegisterBits(typeof(VgaGraphicsModeBits), Access = RegisterAccess.ReadWrite)]
        GraphicsMode = 0x205,

        /// <summary>
        /// GR6 miscellaneous.
        /// </summary>
        [Description("GR6 miscellaneous: graphics or text, odd/even chaining, memory window")]
        [ChipRegisterBits(typeof(VgaGraphicsMiscBits), Access = RegisterAccess.ReadWrite)]
        GraphicsMiscellaneous = 0x206,

        /// <summary>
        /// GR7 colour don't care.
        /// </summary>
        [Description("GR7 colour don't care: the maps that take part in the colour compare (1 = compared)")]
        [ChipRegisterBits(typeof(VgaMapMaskBits), Access = RegisterAccess.ReadWrite)]
        GraphicsColorDontCare = 0x207,

        /// <summary>
        /// GR8 bit mask.
        /// </summary>
        [Description("GR8 bit mask: the bits of each byte that a write can change")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBitMask = 0x208,

        /// <summary>
        /// AR0 internal palette register 0.
        /// </summary>
        [Description("AR0 internal palette register 0: the DAC address for colour 0, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette0 = 0x300,

        /// <summary>
        /// AR1 internal palette register 1.
        /// </summary>
        [Description("AR1 internal palette register 1: the DAC address for colour 1, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette1 = 0x301,

        /// <summary>
        /// AR2 internal palette register 2.
        /// </summary>
        [Description("AR2 internal palette register 2: the DAC address for colour 2, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette2 = 0x302,

        /// <summary>
        /// AR3 internal palette register 3.
        /// </summary>
        [Description("AR3 internal palette register 3: the DAC address for colour 3, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette3 = 0x303,

        /// <summary>
        /// AR4 internal palette register 4.
        /// </summary>
        [Description("AR4 internal palette register 4: the DAC address for colour 4, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette4 = 0x304,

        /// <summary>
        /// AR5 internal palette register 5.
        /// </summary>
        [Description("AR5 internal palette register 5: the DAC address for colour 5, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette5 = 0x305,

        /// <summary>
        /// AR6 internal palette register 6.
        /// </summary>
        [Description("AR6 internal palette register 6: the DAC address for colour 6, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette6 = 0x306,

        /// <summary>
        /// AR7 internal palette register 7.
        /// </summary>
        [Description("AR7 internal palette register 7: the DAC address for colour 7, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette7 = 0x307,

        /// <summary>
        /// AR8 internal palette register 8.
        /// </summary>
        [Description("AR8 internal palette register 8: the DAC address for colour 8, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette8 = 0x308,

        /// <summary>
        /// AR9 internal palette register 9.
        /// </summary>
        [Description("AR9 internal palette register 9: the DAC address for colour 9, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette9 = 0x309,

        /// <summary>
        /// ARA internal palette register 10.
        /// </summary>
        [Description("ARA internal palette register 10: the DAC address for colour 10, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette10 = 0x30A,

        /// <summary>
        /// ARB internal palette register 11.
        /// </summary>
        [Description("ARB internal palette register 11: the DAC address for colour 11, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette11 = 0x30B,

        /// <summary>
        /// ARC internal palette register 12.
        /// </summary>
        [Description("ARC internal palette register 12: the DAC address for colour 12, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette12 = 0x30C,

        /// <summary>
        /// ARD internal palette register 13.
        /// </summary>
        [Description("ARD internal palette register 13: the DAC address for colour 13, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette13 = 0x30D,

        /// <summary>
        /// ARE internal palette register 14.
        /// </summary>
        [Description("ARE internal palette register 14: the DAC address for colour 14, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette14 = 0x30E,

        /// <summary>
        /// ARF internal palette register 15.
        /// </summary>
        [Description("ARF internal palette register 15: the DAC address for colour 15, bits 5 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributePalette15 = 0x30F,

        /// <summary>
        /// AR10 attribute mode control.
        /// </summary>
        [Description("AR10 attribute mode control")]
        [ChipRegisterBits(typeof(VgaAttributeModeBits), Access = RegisterAccess.ReadWrite)]
        AttributeModeControl = 0x310,

        /// <summary>
        /// AR11 overscan.
        /// </summary>
        [Description("AR11 overscan: the border colour")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributeOverscanColor = 0x311,

        /// <summary>
        /// AR12 colour plane enable.
        /// </summary>
        [Description("AR12 colour plane enable")]
        [ChipRegisterBits(typeof(VgaMapMaskBits), Access = RegisterAccess.ReadWrite)]
        AttributeColorPlaneEnable = 0x312,

        /// <summary>
        /// AR13 horizontal pixel panning.
        /// </summary>
        [Description("AR13 horizontal pixel panning: pixels shifted left, bits 3 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AttributeHorizontalPixelPanning = 0x313,

        /// <summary>
        /// AR14 colour select.
        /// </summary>
        [Description("AR14 colour select: high bits of the DAC address")]
        [ChipRegisterBits(typeof(VgaColorSelectBits), Access = RegisterAccess.ReadWrite)]
        AttributeColorSelect = 0x314,

        /// <summary>
        /// Miscellaneous output.
        /// </summary>
        [Description("Miscellaneous output (written at 3C2, read at 3CC)")]
        [ChipRegisterBits(typeof(VgaMiscOutputBits), Access = RegisterAccess.ReadWrite)]
        MiscellaneousOutput = 0x400,

        /// <summary>
        /// Feature control.
        /// </summary>
        [Description("Feature control (written at 3BA or 3DA, read at 3CA); all bits are reserved on the VGA")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FeatureControl = 0x401,

        /// <summary>
        /// Input status 0.
        /// </summary>
        [Description("Input status 0 (read at 3C2)")]
        [ChipRegisterBits(typeof(VgaInputStatus0Bits), Access = RegisterAccess.ReadOnly)]
        InputStatus0 = 0x402,

        /// <summary>
        /// Input status 1.
        /// </summary>
        [Description("Input status 1 (read at 3BA or 3DA); a read by the processor also sets port 3C0 back to its address state")]
        [ChipRegisterBits(typeof(VgaInputStatus1Bits), Access = RegisterAccess.ReadHasSideEffects)]
        InputStatus1 = 0x403,

        /// <summary>
        /// CRT controller address register.
        /// </summary>
        [Description("CRT controller address register (3B4 or 3D4): the register selected")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcAddress = 0x404,

        /// <summary>
        /// Sequencer address register.
        /// </summary>
        [Description("Sequencer address register (3C4): the register selected")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerAddress = 0x405,

        /// <summary>
        /// Graphics controller address register.
        /// </summary>
        [Description("Graphics controller address register (3CE): the register selected")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsAddress = 0x406,

        /// <summary>
        /// Attribute controller address register.
        /// </summary>
        [Description("Attribute controller address register (3C0): the register selected, and the palette address source")]
        [ChipRegisterBits(typeof(VgaAttributeAddressBits), Access = RegisterAccess.ReadWrite)]
        AttributeAddress = 0x407,

        /// <summary>
        /// What the next write to 3C0 is.
        /// </summary>
        [Description("What the next write to 3C0 is: 0 = an address, 1 = data")]
        AttributeWriteState = 0x408,

        /// <summary>
        /// DAC pixel mask.
        /// </summary>
        [Description("DAC pixel mask (3C6): ANDed with the palette address of each pixel")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PelMask = 0x409,

        /// <summary>
        /// DAC state.
        /// </summary>
        [Description("DAC state (read at 3C7): 0 = last set up for writing, 3 = for reading")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DacState = 0x40A,

        /// <summary>
        /// Palette address for reading.
        /// </summary>
        [Description("Palette address for reading (written at 3C7)")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        DacReadAddress = 0x40B,

        /// <summary>
        /// Palette address for writing.
        /// </summary>
        [Description("Palette address for writing (3C8)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DacWriteAddress = 0x40C,

        /// <summary>
        /// Colour part the next access to 3C9 takes.
        /// </summary>
        [Description("Colour part the next access to 3C9 takes: 0 = red, 1 = green, 2 = blue")]
        DacComponent = 0x40D,
    }

    /// <summary>
    /// Bits of CRT controller register 03, end horizontal blanking.
    /// </summary>
    [Flags]
    public enum VgaEndHorizontalBlankingBits : byte
    {
        /// <summary>
        /// End blanking, bits 4 to 0.
        /// </summary>
        [Description("End blanking, bits 4 to 0; bit 5 is in R05")]
        EndBlanking = 0x1F,

        /// <summary>
        /// Display enable skew.
        /// </summary>
        [Description("Display enable skew: 0 to 3 character clocks")]
        DisplayEnableSkew = 3 << 5,
    }

    /// <summary>
    /// Bits of CRT controller register 05, end horizontal retrace.
    /// </summary>
    [Flags]
    public enum VgaEndHorizontalRetraceBits : byte
    {
        /// <summary>
        /// End horizontal retrace.
        /// </summary>
        [Description("End horizontal retrace: low 5 bits of the character count where the pulse ends")]
        EndRetrace = 0x1F,

        /// <summary>
        /// Horizontal retrace delay.
        /// </summary>
        [Description("Horizontal retrace delay: 0 to 3 character clocks")]
        RetraceDelay = 3 << 5,

        /// <summary>
        /// End horizontal blanking, bit 5.
        /// </summary>
        [Description("End horizontal blanking, bit 5")]
        EndBlankingBit5 = 1 << 7,
    }

    /// <summary>
    /// Bits of CRT controller register 07, the high bits of the vertical timing.
    /// </summary>
    [Flags]
    public enum VgaOverflowBits : byte
    {
        /// <summary>
        /// Vertical total, bit 8.
        /// </summary>
        [Description("Vertical total, bit 8")]
        VerticalTotal8 = 1 << 0,

        /// <summary>
        /// Vertical display-enable end, bit 8.
        /// </summary>
        [Description("Vertical display-enable end, bit 8")]
        VerticalDisplayEnd8 = 1 << 1,

        /// <summary>
        /// Vertical retrace start, bit 8.
        /// </summary>
        [Description("Vertical retrace start, bit 8")]
        VerticalRetraceStart8 = 1 << 2,

        /// <summary>
        /// Start vertical blanking, bit 8.
        /// </summary>
        [Description("Start vertical blanking, bit 8")]
        StartVerticalBlanking8 = 1 << 3,

        /// <summary>
        /// Line compare, bit 8.
        /// </summary>
        [Description("Line compare, bit 8; not covered by the protection bit in R11")]
        LineCompare8 = 1 << 4,

        /// <summary>
        /// Vertical total, bit 9.
        /// </summary>
        [Description("Vertical total, bit 9")]
        VerticalTotal9 = 1 << 5,

        /// <summary>
        /// Vertical display-enable end, bit 9.
        /// </summary>
        [Description("Vertical display-enable end, bit 9")]
        VerticalDisplayEnd9 = 1 << 6,

        /// <summary>
        /// Vertical retrace start, bit 9.
        /// </summary>
        [Description("Vertical retrace start, bit 9")]
        VerticalRetraceStart9 = 1 << 7,
    }

    /// <summary>
    /// Bits of CRT controller register 08, preset row scan.
    /// </summary>
    [Flags]
    public enum VgaPresetRowScanBits : byte
    {
        /// <summary>
        /// Starting row scan count after a vertical retrace.
        /// </summary>
        [Description("Starting row scan count after a vertical retrace")]
        StartingRowScan = 0x1F,

        /// <summary>
        /// Byte panning.
        /// </summary>
        [Description("Byte panning: 0 to 3 bytes")]
        BytePanning = 3 << 5,
    }

    /// <summary>
    /// Bits of CRT controller register 09, maximum scan line.
    /// </summary>
    [Flags]
    public enum VgaMaximumScanLineBits : byte
    {
        /// <summary>
        /// Scan lines per character row, less 1.
        /// </summary>
        [Description("Scan lines per character row, less 1")]
        MaximumScanLine = 0x1F,

        /// <summary>
        /// Start vertical blanking, bit 9.
        /// </summary>
        [Description("Start vertical blanking, bit 9")]
        StartVerticalBlanking9 = 1 << 5,

        /// <summary>
        /// Line compare, bit 9.
        /// </summary>
        [Description("Line compare, bit 9")]
        LineCompare9 = 1 << 6,

        /// <summary>
        /// 200 to 400 line conversion.
        /// </summary>
        [Description("200 to 400 line conversion: each line is shown twice")]
        LineDoubling = 1 << 7,
    }

    /// <summary>
    /// Bits of CRT controller register 0A, cursor start.
    /// </summary>
    [Flags]
    public enum VgaCursorStartBits : byte
    {
        /// <summary>
        /// First scan line of the cursor in the character row.
        /// </summary>
        [Description("First scan line of the cursor in the character row")]
        StartLine = 0x1F,

        /// <summary>
        /// Cursor off.
        /// </summary>
        [Description("Cursor off")]
        CursorOff = 1 << 5,
    }

    /// <summary>
    /// Bits of CRT controller register 0B, cursor end.
    /// </summary>
    [Flags]
    public enum VgaCursorEndBits : byte
    {
        /// <summary>
        /// Last scan line of the cursor in the character row.
        /// </summary>
        [Description("Last scan line of the cursor in the character row")]
        EndLine = 0x1F,

        /// <summary>
        /// Cursor skew.
        /// </summary>
        [Description("Cursor skew: moved right by 0 to 3 character clocks")]
        CursorSkew = 3 << 5,
    }

    /// <summary>
    /// Bits of CRT controller register 11, vertical retrace end.
    /// </summary>
    [Flags]
    public enum VgaVerticalRetraceEndBits : byte
    {
        /// <summary>
        /// Vertical retrace end.
        /// </summary>
        [Description("Vertical retrace end: low 4 bits of the scan line where the pulse ends")]
        RetraceEnd = 0x0F,

        /// <summary>
        /// Clear vertical interrupt when 0.
        /// </summary>
        [Description("Clear vertical interrupt when 0; must be set back to 1 to take the next one")]
        ClearVerticalInterruptOff = 1 << 4,

        /// <summary>
        /// Vertical retrace interrupt off when 1, on when 0.
        /// </summary>
        [Description("Vertical retrace interrupt off when 1, on when 0")]
        VerticalInterruptDisable = 1 << 5,

        /// <summary>
        /// Five memory refresh cycles per line.
        /// </summary>
        [Description("Five memory refresh cycles per line (0 = three)")]
        FiveRefreshCycles = 1 << 6,

        /// <summary>
        /// Protect.
        /// </summary>
        [Description("Protect: writes to R00 to R07 have no effect, except line compare bit 8 in R07")]
        ProtectRegisters0To7 = 1 << 7,
    }

    /// <summary>
    /// Bits of CRT controller register 14, underline location.
    /// </summary>
    [Flags]
    public enum VgaUnderlineLocationBits : byte
    {
        /// <summary>
        /// Scan line of the underline in the character row, less 1.
        /// </summary>
        [Description("Scan line of the underline in the character row, less 1")]
        UnderlineLine = 0x1F,

        /// <summary>
        /// Memory address counter takes the character clock divided by 4.
        /// </summary>
        [Description("Memory address counter takes the character clock divided by 4")]
        CountByFour = 1 << 5,

        /// <summary>
        /// Doubleword addressing of the display memory.
        /// </summary>
        [Description("Doubleword addressing of the display memory")]
        DoublewordMode = 1 << 6,
    }

    /// <summary>
    /// Bits of CRT controller register 17, CRT mode control.
    /// </summary>
    [Flags]
    public enum VgaCrtcModeControlBits : byte
    {
        /// <summary>
        /// Source of memory address bit 13.
        /// </summary>
        [Description("Source of memory address bit 13: 0 = row scan bit 0 (as the colour/graphics adapter), 1 = address counter")]
        RowScanBit0 = 1 << 0,

        /// <summary>
        /// Source of memory address bit 14.
        /// </summary>
        [Description("Source of memory address bit 14: 0 = row scan bit 1, 1 = address counter")]
        RowScanBit1 = 1 << 1,

        /// <summary>
        /// Vertical counter is clocked every second line.
        /// </summary>
        [Description("Vertical counter is clocked every second line")]
        HorizontalRetraceDividedByTwo = 1 << 2,

        /// <summary>
        /// Memory address counter takes the character clock divided by 2.
        /// </summary>
        [Description("Memory address counter takes the character clock divided by 2")]
        CountByTwo = 1 << 3,

        /// <summary>
        /// Address wrap in word mode.
        /// </summary>
        [Description("Address wrap in word mode: 0 = bit MA13, 1 = bit MA15 on address output 0")]
        AddressWrap = 1 << 5,

        /// <summary>
        /// Byte addressing.
        /// </summary>
        [Description("Byte addressing (0 = word addressing)")]
        ByteMode = 1 << 6,

        /// <summary>
        /// Horizontal and vertical retrace signals on.
        /// </summary>
        [Description("Horizontal and vertical retrace signals on (0 = held inactive)")]
        SyncEnable = 1 << 7,
    }

    /// <summary>
    /// Bits of sequencer register 0, reset.
    /// </summary>
    [Flags]
    public enum VgaSequencerResetBits : byte
    {
        /// <summary>
        /// Asynchronous reset when 0.
        /// </summary>
        [Description("Asynchronous reset when 0; 1 = run")]
        AsynchronousResetOff = 1 << 0,

        /// <summary>
        /// Synchronous reset when 0.
        /// </summary>
        [Description("Synchronous reset when 0; 1 = run")]
        SynchronousResetOff = 1 << 1,
    }

    /// <summary>
    /// One bit for each of the four memory maps (colour planes).
    /// </summary>
    [Flags]
    public enum VgaMapMaskBits : byte
    {
        /// <summary>
        /// Map 0.
        /// </summary>
        [Description("Map 0")]
        Map0 = 1 << 0,

        /// <summary>
        /// Map 1.
        /// </summary>
        [Description("Map 1")]
        Map1 = 1 << 1,

        /// <summary>
        /// Map 2.
        /// </summary>
        [Description("Map 2")]
        Map2 = 1 << 2,

        /// <summary>
        /// Map 3.
        /// </summary>
        [Description("Map 3")]
        Map3 = 1 << 3,
    }

    /// <summary>
    /// Bits of sequencer register 3, character map select.
    /// </summary>
    [Flags]
    public enum VgaCharacterMapSelectBits : byte
    {
        /// <summary>
        /// Font table B, low 2 bits.
        /// </summary>
        [Description("Font table B, low 2 bits; used where attribute bit 3 is 0")]
        MapBLow = 3 << 0,

        /// <summary>
        /// Font table A, low 2 bits.
        /// </summary>
        [Description("Font table A, low 2 bits; used where attribute bit 3 is 1")]
        MapALow = 3 << 2,

        /// <summary>
        /// Font table B, high bit.
        /// </summary>
        [Description("Font table B, high bit")]
        MapBHigh = 1 << 4,

        /// <summary>
        /// Font table A, high bit.
        /// </summary>
        [Description("Font table A, high bit")]
        MapAHigh = 1 << 5,
    }

    /// <summary>
    /// Bits of graphics controller register 3, data rotate.
    /// </summary>
    [Flags]
    public enum VgaDataRotateBits : byte
    {
        /// <summary>
        /// Rotate count.
        /// </summary>
        [Description("Rotate count: bits the written data is rotated to the right")]
        RotateCount = 0x07,

        /// <summary>
        /// Function with the latched data.
        /// </summary>
        [Description("Function with the latched data: 0 none, 1 AND, 2 OR, 3 XOR")]
        FunctionSelect = 3 << 3,
    }

    /// <summary>
    /// Bits of attribute controller register 14, colour select.
    /// </summary>
    [Flags]
    public enum VgaColorSelectBits : byte
    {
        /// <summary>
        /// DAC address bits 5 and 4, used when bit 7 of the mode control register is 1.
        /// </summary>
        [Description("DAC address bits 5 and 4, used when bit 7 of the mode control register is 1")]
        Color54 = 3 << 0,

        /// <summary>
        /// DAC address bits 7 and 6, not used in the 256 colour mode.
        /// </summary>
        [Description("DAC address bits 7 and 6, not used in the 256 colour mode")]
        Color76 = 3 << 2,
    }

    /// <summary>
    /// Bits of the attribute controller address register.
    /// </summary>
    [Flags]
    public enum VgaAttributeAddressBits : byte
    {
        /// <summary>
        /// Number of the register selected.
        /// </summary>
        [Description("Number of the register selected")]
        Address = 0x1F,

        /// <summary>
        /// Palette in use by the display.
        /// </summary>
        [Description("Palette in use by the display; 0 = the processor can load the palette and the screen shows the border colour")]
        PaletteAddressSource = 1 << 5,
    }
}

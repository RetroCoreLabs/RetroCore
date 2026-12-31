//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Cirrus Logic CL-GD542X Technical Reference Manual, 1995 edition: chapters 4 to 8 (VGA registers) and chapter 9 (extension registers, 9-5 to 9-81)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Ibm.Video.Vga;

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// Every register of the CL-GD5428, for the register list of the tools.
    /// </summary>
    public enum CirrusGd5428Register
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
        /// CR19 interlace end.
        /// </summary>
        [Description("CR19 interlace end: character count where the sync of the odd field ends")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CrtcInterlaceEnd = 0x019,

        /// <summary>
        /// CR1A miscellaneous control.
        /// </summary>
        [Description("CR1A miscellaneous control: interlace, overlay switching, high bits of the blanking ends")]
        [ChipRegisterBits(typeof(CirrusMiscellaneousCrtcBits), Access = RegisterAccess.ReadWrite)]
        CrtcMiscellaneousControl = 0x01A,

        /// <summary>
        /// CR1B extended display controls.
        /// </summary>
        [Description("CR1B extended display controls: start address bits 16 to 18, offset bit 8, address wrap")]
        [ChipRegisterBits(typeof(CirrusExtendedDisplayBits), Access = RegisterAccess.ReadWrite)]
        CrtcExtendedDisplayControls = 0x01B,

        /// <summary>
        /// CR25 part status, for factory tests.
        /// </summary>
        [Description("CR25 part status, for factory tests")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CrtcPartStatus = 0x025,

        /// <summary>
        /// CR27 chip identification.
        /// </summary>
        [Description("CR27 chip identification: bits 7 to 2 = 100110 on the CL-GD5428")]
        [ChipRegisterBits(typeof(CirrusChipIdBits), Access = RegisterAccess.ReadOnly)]
        CrtcChipId = 0x027,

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
        /// SR6 unlock.
        /// </summary>
        [Description("SR6 unlock: 12h = extension registers open, 0Fh = locked")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerUnlockAllExtensions = 0x106,

        /// <summary>
        /// SR7 extended sequencer mode.
        /// </summary>
        [Description("SR7 extended sequencer mode: packed 256 colours, clock divider, linear window")]
        [ChipRegisterBits(typeof(CirrusExtendedSequencerModeBits), Access = RegisterAccess.ReadWrite)]
        SequencerExtendedSequencerMode = 0x107,

        /// <summary>
        /// SR8 EEPROM control.
        /// </summary>
        [Description("SR8 EEPROM control")]
        [ChipRegisterBits(typeof(CirrusEepromControlBits), Access = RegisterAccess.ReadWrite)]
        SequencerEepromControl = 0x108,

        /// <summary>
        /// SR9 scratch pad 0, kept for the video BIOS.
        /// </summary>
        [Description("SR9 scratch pad 0, kept for the video BIOS")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerScratchPad0 = 0x109,

        /// <summary>
        /// SRA scratch pad 1, kept for the video BIOS.
        /// </summary>
        [Description("SRA scratch pad 1, kept for the video BIOS")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerScratchPad1 = 0x10A,

        /// <summary>
        /// SRB video clock 0 numerator, bits 6 to 0.
        /// </summary>
        [Description("SRB video clock 0 numerator, bits 6 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerVclk0Numerator = 0x10B,

        /// <summary>
        /// SRC video clock 1 numerator, bits 6 to 0.
        /// </summary>
        [Description("SRC video clock 1 numerator, bits 6 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerVclk1Numerator = 0x10C,

        /// <summary>
        /// SRD video clock 2 numerator, bits 6 to 0.
        /// </summary>
        [Description("SRD video clock 2 numerator, bits 6 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerVclk2Numerator = 0x10D,

        /// <summary>
        /// SRE video clock 3 numerator, bits 6 to 0.
        /// </summary>
        [Description("SRE video clock 3 numerator, bits 6 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerVclk3Numerator = 0x10E,

        /// <summary>
        /// SRF display memory control.
        /// </summary>
        [Description("SRF display memory control: data bus width, FIFO depth, second bank")]
        [ChipRegisterBits(typeof(CirrusDramControlBits), Access = RegisterAccess.ReadWrite)]
        SequencerDramControl = 0x10F,

        /// <summary>
        /// SR10 hardware cursor X position, bits 10 to 3.
        /// </summary>
        [Description("SR10 hardware cursor X position, bits 10 to 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerCursorX = 0x110,

        /// <summary>
        /// SR11 hardware cursor Y position, bits 10 to 3.
        /// </summary>
        [Description("SR11 hardware cursor Y position, bits 10 to 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerCursorY = 0x111,

        /// <summary>
        /// SR12 hardware cursor attributes.
        /// </summary>
        [Description("SR12 hardware cursor attributes")]
        [ChipRegisterBits(typeof(CirrusCursorAttributeBits), Access = RegisterAccess.ReadWrite)]
        SequencerCursorAttributes = 0x112,

        /// <summary>
        /// SR13 hardware cursor pattern, bits 5 to 0.
        /// </summary>
        [Description("SR13 hardware cursor pattern, bits 5 to 0 (bits 5 to 2 for a 64 x 64 cursor)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerCursorPatternSelect = 0x113,

        /// <summary>
        /// SR14 scratch pad 2, kept for the video BIOS.
        /// </summary>
        [Description("SR14 scratch pad 2, kept for the video BIOS")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerScratchPad2 = 0x114,

        /// <summary>
        /// SR15 scratch pad 3, kept for the video BIOS.
        /// </summary>
        [Description("SR15 scratch pad 3, kept for the video BIOS")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SequencerScratchPad3 = 0x115,

        /// <summary>
        /// SR16 performance tuning.
        /// </summary>
        [Description("SR16 performance tuning: bus ready delays and FIFO threshold")]
        [ChipRegisterBits(typeof(CirrusPerformanceTuningBits), Access = RegisterAccess.ReadWrite)]
        SequencerPerformanceTuning = 0x116,

        /// <summary>
        /// SR17 configuration.
        /// </summary>
        [Description("SR17 configuration: system bus type, and DAC shadowing")]
        [ChipRegisterBits(typeof(CirrusConfigurationBits), Access = RegisterAccess.ReadWrite)]
        SequencerConfigurationReadback = 0x117,

        /// <summary>
        /// SR18 signature generator control, for board tests.
        /// </summary>
        [Description("SR18 signature generator control, for board tests")]
        [ChipRegisterBits(typeof(CirrusSignatureControlBits), Access = RegisterAccess.ReadWrite)]
        SequencerSignatureControl = 0x118,

        /// <summary>
        /// SR19 signature generator result, low byte.
        /// </summary>
        [Description("SR19 signature generator result, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        SequencerSignatureLow = 0x119,

        /// <summary>
        /// SR1A signature generator result, high byte.
        /// </summary>
        [Description("SR1A signature generator result, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        SequencerSignatureHigh = 0x11A,

        /// <summary>
        /// SR1B video clock 0 denominator and post scalar.
        /// </summary>
        [Description("SR1B video clock 0 denominator and post scalar")]
        [ChipRegisterBits(typeof(CirrusVclkDenominatorBits), Access = RegisterAccess.ReadWrite)]
        SequencerVclk0Denominator = 0x11B,

        /// <summary>
        /// SR1C video clock 1 denominator and post scalar.
        /// </summary>
        [Description("SR1C video clock 1 denominator and post scalar")]
        [ChipRegisterBits(typeof(CirrusVclkDenominatorBits), Access = RegisterAccess.ReadWrite)]
        SequencerVclk1Denominator = 0x11C,

        /// <summary>
        /// SR1D video clock 2 denominator and post scalar.
        /// </summary>
        [Description("SR1D video clock 2 denominator and post scalar")]
        [ChipRegisterBits(typeof(CirrusVclkDenominatorBits), Access = RegisterAccess.ReadWrite)]
        SequencerVclk2Denominator = 0x11D,

        /// <summary>
        /// SR1E video clock 3 denominator and post scalar.
        /// </summary>
        [Description("SR1E video clock 3 denominator and post scalar")]
        [ChipRegisterBits(typeof(CirrusVclkDenominatorBits), Access = RegisterAccess.ReadWrite)]
        SequencerVclk3Denominator = 0x11E,

        /// <summary>
        /// SR1F memory clock frequency, and memory clock as video clock.
        /// </summary>
        [Description("SR1F memory clock frequency, and memory clock as video clock")]
        [ChipRegisterBits(typeof(CirrusMemoryClockBits), Access = RegisterAccess.ReadWrite)]
        SequencerMclkSelect = 0x11F,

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
        [ChipRegisterBits(typeof(CirrusGraphicsModeBits), Access = RegisterAccess.ReadWrite)]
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
        /// GR9 offset register 0.
        /// </summary>
        [Description("GR9 offset register 0: start of the first memory bank")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsOffset0 = 0x209,

        /// <summary>
        /// GRA offset register 1.
        /// </summary>
        [Description("GRA offset register 1: start of the second memory bank")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsOffset1 = 0x20A,

        /// <summary>
        /// GRB mode extensions.
        /// </summary>
        [Description("GRB mode extensions: bank set-up and extended write modes")]
        [ChipRegisterBits(typeof(CirrusModeExtensionBits), Access = RegisterAccess.ReadWrite)]
        GraphicsModeExtensions = 0x20B,

        /// <summary>
        /// GRC colour key compare.
        /// </summary>
        [Description("GRC colour key compare")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsColourKey = 0x20C,

        /// <summary>
        /// GRD colour key mask.
        /// </summary>
        [Description("GRD colour key mask: a bit set to 1 is left out of the compare")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsColourKeyMask = 0x20D,

        /// <summary>
        /// GRE miscellaneous control.
        /// </summary>
        [Description("GRE miscellaneous control: bit 0 divides the DCLK output by 2, the other bits belong to other chips of the family")]
        [ChipRegisterBits(typeof(CirrusMiscellaneousGraphicsBits), Access = RegisterAccess.ReadWrite)]
        GraphicsMiscellaneousControl = 0x20E,

        /// <summary>
        /// GR10 background colour of 16-bit pixels, high byte.
        /// </summary>
        [Description("GR10 background colour of 16-bit pixels, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBackgroundHigh = 0x210,

        /// <summary>
        /// GR11 foreground colour of 16-bit pixels, high byte.
        /// </summary>
        [Description("GR11 foreground colour of 16-bit pixels, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsForegroundHigh = 0x211,

        /// <summary>
        /// GR20 block transfer width in bytes, less 1.
        /// </summary>
        [Description("GR20 block transfer width in bytes, less 1: bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltWidthLow = 0x220,

        /// <summary>
        /// GR21 block transfer width in bytes, less 1.
        /// </summary>
        [Description("GR21 block transfer width in bytes, less 1: bits 10 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltWidthHigh = 0x221,

        /// <summary>
        /// GR22 block transfer height in lines, less 1.
        /// </summary>
        [Description("GR22 block transfer height in lines, less 1: bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltHeightLow = 0x222,

        /// <summary>
        /// GR23 block transfer height in lines, less 1.
        /// </summary>
        [Description("GR23 block transfer height in lines, less 1: bits 9 and 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltHeightHigh = 0x223,

        /// <summary>
        /// GR24 destination pitch in bytes.
        /// </summary>
        [Description("GR24 destination pitch in bytes: bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltDestinationPitchLow = 0x224,

        /// <summary>
        /// GR25 destination pitch in bytes.
        /// </summary>
        [Description("GR25 destination pitch in bytes: bits 11 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltDestinationPitchHigh = 0x225,

        /// <summary>
        /// GR26 source pitch in bytes.
        /// </summary>
        [Description("GR26 source pitch in bytes: bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltSourcePitchLow = 0x226,

        /// <summary>
        /// GR27 source pitch in bytes.
        /// </summary>
        [Description("GR27 source pitch in bytes: bits 11 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltSourcePitchHigh = 0x227,

        /// <summary>
        /// GR28 destination start address.
        /// </summary>
        [Description("GR28 destination start address: bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltDestinationLow = 0x228,

        /// <summary>
        /// GR29 destination start address.
        /// </summary>
        [Description("GR29 destination start address: bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltDestinationMiddle = 0x229,

        /// <summary>
        /// GR2A destination start address.
        /// </summary>
        [Description("GR2A destination start address: bits 20 to 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltDestinationHigh = 0x22A,

        /// <summary>
        /// GR2C source start address.
        /// </summary>
        [Description("GR2C source start address: bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltSourceLow = 0x22C,

        /// <summary>
        /// GR2D source start address.
        /// </summary>
        [Description("GR2D source start address: bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltSourceMiddle = 0x22D,

        /// <summary>
        /// GR2E source start address.
        /// </summary>
        [Description("GR2E source start address: bits 20 to 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltSourceHigh = 0x22E,

        /// <summary>
        /// GR30 block transfer mode.
        /// </summary>
        [Description("GR30 block transfer mode")]
        [ChipRegisterBits(typeof(CirrusBltModeBits), Access = RegisterAccess.ReadWrite)]
        GraphicsBltMode = 0x230,

        /// <summary>
        /// GR31 block transfer start and status.
        /// </summary>
        [Description("GR31 block transfer start and status")]
        [ChipRegisterBits(typeof(CirrusBltStatusBits), Access = RegisterAccess.ReadWrite)]
        GraphicsBltStartStatus = 0x231,

        /// <summary>
        /// GR32 raster operation code.
        /// </summary>
        [Description("GR32 raster operation code: how source and destination are combined")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltRasterOperation = 0x232,

        /// <summary>
        /// GR34 transparent colour, low byte.
        /// </summary>
        [Description("GR34 transparent colour, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltTransparentLow = 0x234,

        /// <summary>
        /// GR35 transparent colour, high byte.
        /// </summary>
        [Description("GR35 transparent colour, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltTransparentHigh = 0x235,

        /// <summary>
        /// GR38 transparent colour mask, low byte.
        /// </summary>
        [Description("GR38 transparent colour mask, low byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltTransparentMaskLow = 0x238,

        /// <summary>
        /// GR39 transparent colour mask, high byte.
        /// </summary>
        [Description("GR39 transparent colour mask, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        GraphicsBltTransparentMaskHigh = 0x239,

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

        /// <summary>
        /// Hidden DAC register.
        /// </summary>
        [Description("Hidden DAC register (at 3C6 after four reads in a row): the pixel format")]
        [ChipRegisterBits(typeof(CirrusHiddenDacBits), Access = RegisterAccess.ReadWrite)]
        HiddenDac = 0x40E,

        /// <summary>
        /// Hardware cursor X position, bits 2 to 0.
        /// </summary>
        [Description("Hardware cursor X position, bits 2 to 0 (taken from bits 7 to 5 of the sequencer address)")]
        CursorXLow = 0x40F,

        /// <summary>
        /// Hardware cursor Y position, bits 2 to 0.
        /// </summary>
        [Description("Hardware cursor Y position, bits 2 to 0 (taken from bits 7 to 5 of the sequencer address)")]
        CursorYLow = 0x410,
    }

    /// <summary>
    /// Bits of graphics controller register 5 on the CL-GD5428, with the third write mode bit.
    /// </summary>
    [Flags]
    public enum CirrusGraphicsModeBits : byte
    {
        /// <summary>
        /// Write mode 0 to 5.
        /// </summary>
        [Description("Write mode 0 to 5; modes 4 and 5 need the extended write modes in GRB")]
        WriteMode = 0x07,

        /// <summary>
        /// Read mode.
        /// </summary>
        [Description("Read mode: 0 = one map, 1 = colour compare")]
        ReadMode1 = 1 << 3,

        /// <summary>
        /// Odd/even addressing.
        /// </summary>
        [Description("Odd/even addressing")]
        OddEven = 1 << 4,

        /// <summary>
        /// Shift register mode for four colours.
        /// </summary>
        [Description("Shift register mode for four colours")]
        ShiftRegister = 1 << 5,

        /// <summary>
        /// 256 colour shift mode.
        /// </summary>
        [Description("256 colour shift mode")]
        Shift256 = 1 << 6,
    }

    /// <summary>
    /// Bits of SR8, EEPROM control.
    /// </summary>
    [Flags]
    public enum CirrusEepromControlBits : byte
    {
        /// <summary>
        /// Chip select output to the EEPROM.
        /// </summary>
        [Description("Chip select output to the EEPROM")]
        ChipSelect = 1 << 0,

        /// <summary>
        /// Enable the EEPROM data input on bit 7.
        /// </summary>
        [Description("Enable the EEPROM data input on bit 7")]
        DataInEnable = 1 << 1,

        /// <summary>
        /// Clock to the EEPROM.
        /// </summary>
        [Description("Clock to the EEPROM")]
        Clock = 1 << 2,

        /// <summary>
        /// Data to the EEPROM.
        /// </summary>
        [Description("Data to the EEPROM")]
        DataToEeprom = 1 << 3,

        /// <summary>
        /// Drive data and clock on the ESYNC and EVIDEO pins.
        /// </summary>
        [Description("Drive data and clock on the ESYNC and EVIDEO pins")]
        EnableDataAndClock = 1 << 4,

        /// <summary>
        /// Hold the levels of ESYNC and EVIDEO so that the pins are free.
        /// </summary>
        [Description("Hold the levels of ESYNC and EVIDEO so that the pins are free")]
        LatchSyncAndVideo = 1 << 5,

        /// <summary>
        /// No 16-bit answer.
        /// </summary>
        [Description("No 16-bit answer (MCS16) for display memory")]
        DisableMemory16 = 1 << 6,

        /// <summary>
        /// Data read from the EEPROM.
        /// </summary>
        [Description("Data read from the EEPROM; 0 while bit 1 is 0")]
        EepromInput = 1 << 7,
    }

    /// <summary>
    /// Bits of SRF, display memory control.
    /// </summary>
    [Flags]
    public enum CirrusDramControlBits : byte
    {
        /// <summary>
        /// Default memory clock from the configuration pins.
        /// </summary>
        [Description("Default memory clock from the configuration pins; read only")]
        MemoryClockPins = 3 << 0,

        /// <summary>
        /// RAS timing from the configuration pin.
        /// </summary>
        [Description("RAS timing from the configuration pin: 1 = standard, 0 = extended; read only")]
        RasTimingPin = 1 << 2,

        /// <summary>
        /// Display memory bus.
        /// </summary>
        [Description("Display memory bus: 1 = 16 bits, 2 = 32 bits")]
        DataBusWidth = 3 << 3,

        /// <summary>
        /// Display FIFO of 16 levels.
        /// </summary>
        [Description("Display FIFO of 16 levels (0 = 8 levels)")]
        FifoDepth16 = 1 << 5,

        /// <summary>
        /// Writes to display memory go one by one, not in fast page mode.
        /// </summary>
        [Description("Writes to display memory go one by one, not in fast page mode")]
        FastPageDetectionOff = 1 << 6,

        /// <summary>
        /// Second memory bank.
        /// </summary>
        [Description("Second memory bank: four 256K x 16 chips")]
        SecondBank = 1 << 7,
    }

    /// <summary>
    /// Bits of SR16, performance tuning.
    /// </summary>
    [Flags]
    public enum CirrusPerformanceTuningBits : byte
    {
        /// <summary>
        /// Level at which the display FIFO is filled again.
        /// </summary>
        [Description("Level at which the display FIFO is filled again")]
        FifoThreshold = 0x0F,

        /// <summary>
        /// Ready delay for memory writes on a local bus.
        /// </summary>
        [Description("Ready delay for memory writes on a local bus")]
        MemoryWriteReadyDelay = 3 << 4,

        /// <summary>
        /// Ready delay for port accesses on a local bus.
        /// </summary>
        [Description("Ready delay for port accesses on a local bus")]
        IoReadyDelay = 3 << 6,
    }

    /// <summary>
    /// Bits of SR17, configuration.
    /// </summary>
    [Flags]
    public enum CirrusConfigurationBits : byte
    {
        /// <summary>
        /// DAC writes are also passed on to the ISA bus.
        /// </summary>
        [Description("DAC writes are also passed on to the ISA bus")]
        ShadowDacWrites = 1 << 0,

        /// <summary>
        /// System bus type from the configuration pins.
        /// </summary>
        [Description("System bus type from the configuration pins; read only")]
        SystemBus = 7 << 3,
    }

    /// <summary>
    /// Bits of SR18, signature generator control.
    /// </summary>
    [Flags]
    public enum CirrusSignatureControlBits : byte
    {
        /// <summary>
        /// Start the signature generator.
        /// </summary>
        [Description("Start the signature generator; goes back to 0 when one frame is done")]
        Enable = 1 << 0,

        /// <summary>
        /// Reset the signature generator.
        /// </summary>
        [Description("Reset the signature generator")]
        Reset = 1 << 1,

        /// <summary>
        /// Pixel bus line that is measured.
        /// </summary>
        [Description("Pixel bus line that is measured")]
        PixelBusBit = 7 << 2,

        /// <summary>
        /// Random data on the memory bus, for factory tests.
        /// </summary>
        [Description("Random data on the memory bus, for factory tests")]
        DataGenerator = 1 << 5,

        /// <summary>
        /// Pixel bus drivers off.
        /// </summary>
        [Description("Pixel bus drivers off")]
        PixelBusDriversOff = 1 << 6,

        /// <summary>
        /// Memory clock driver off.
        /// </summary>
        [Description("Memory clock driver off")]
        MemoryClockDriverOff = 1 << 7,
    }

    /// <summary>
    /// Bits of SR1B to SR1E, video clock denominator.
    /// </summary>
    [Flags]
    public enum CirrusVclkDenominatorBits : byte
    {
        /// <summary>
        /// Video clock divided by 2 after the synthesizer.
        /// </summary>
        [Description("Video clock divided by 2 after the synthesizer")]
        PostScalar = 1 << 0,

        /// <summary>
        /// Denominator, 5 bits.
        /// </summary>
        [Description("Denominator, 5 bits")]
        Denominator = 0x1F << 1,
    }

    /// <summary>
    /// Bits of SR1F, memory clock.
    /// </summary>
    [Flags]
    public enum CirrusMemoryClockBits : byte
    {
        /// <summary>
        /// Memory clock in steps of one eighth of the 14.318 MHz reference.
        /// </summary>
        [Description("Memory clock in steps of one eighth of the 14.318 MHz reference")]
        Frequency = 0x3F,

        /// <summary>
        /// The memory clock is used as the video clock.
        /// </summary>
        [Description("The memory clock is used as the video clock")]
        MemoryClockAsVideoClock = 1 << 6,
    }

    /// <summary>
    /// Bits of GRE, miscellaneous control.
    /// </summary>
    [Flags]
    public enum CirrusMiscellaneousGraphicsBits : byte
    {
        /// <summary>
        /// DCLK output divided by 2.
        /// </summary>
        [Description("DCLK output divided by 2")]
        DclkDividedByTwo = 1 << 0,
    }

    /// <summary>
    /// Bits of CR1A, miscellaneous control.
    /// </summary>
    [Flags]
    public enum CirrusMiscellaneousCrtcBits : byte
    {
        /// <summary>
        /// Interlaced timing.
        /// </summary>
        [Description("Interlaced timing")]
        Interlaced = 1 << 0,

        /// <summary>
        /// A new start address is taken at the next vertical sync.
        /// </summary>
        [Description("A new start address is taken at the next vertical sync")]
        DoubleBufferedStart = 1 << 1,

        /// <summary>
        /// Overlay and DAC mode switching.
        /// </summary>
        [Description("Overlay and DAC mode switching: 0 off, 1 timing, 2 timing with colour key, 3 colour key")]
        OverlaySwitching = 3 << 2,

        /// <summary>
        /// End horizontal blanking, bits 7 and 6.
        /// </summary>
        [Description("End horizontal blanking, bits 7 and 6")]
        HorizontalBlankEnd76 = 3 << 4,

        /// <summary>
        /// End vertical blanking, bits 9 and 8.
        /// </summary>
        [Description("End vertical blanking, bits 9 and 8")]
        VerticalBlankEnd98 = 3 << 6,
    }

    /// <summary>
    /// Bits of CR27, chip identification.
    /// </summary>
    [Flags]
    public enum CirrusChipIdBits : byte
    {
        /// <summary>
        /// Device number.
        /// </summary>
        [Description("Device number: 26h is the CL-GD5428")]
        DeviceId = 0x3F << 2,
    }

    /// <summary>
    /// Bits of GR30, block transfer mode.
    /// </summary>
    [Flags]
    public enum CirrusBltModeBits : byte
    {
        /// <summary>
        /// Direction.
        /// </summary>
        [Description("Direction: addresses count down")]
        Decrement = 1 << 0,

        /// <summary>
        /// The source comes from the processor, not from display memory.
        /// </summary>
        [Description("The source comes from the processor, not from display memory")]
        SystemMemorySource = 1 << 2,

        /// <summary>
        /// Pixels that match the transparent colour are not written.
        /// </summary>
        [Description("Pixels that match the transparent colour are not written")]
        TransparencyCompare = 1 << 3,

        /// <summary>
        /// Colour expansion and transparency work on 16-bit pixels.
        /// </summary>
        [Description("Colour expansion and transparency work on 16-bit pixels (0 = 8-bit)")]
        SixteenBitPixels = 1 << 4,

        /// <summary>
        /// An 8 x 8 pattern is repeated over the area.
        /// </summary>
        [Description("An 8 x 8 pattern is repeated over the area")]
        PatternCopy = 1 << 6,

        /// <summary>
        /// Colour expansion.
        /// </summary>
        [Description("Colour expansion: each source bit becomes one pixel")]
        ColourExpand = 1 << 7,
    }

    /// <summary>
    /// Bits of GR31, block transfer start and status.
    /// </summary>
    [Flags]
    public enum CirrusBltStatusBits : byte
    {
        /// <summary>
        /// A block transfer is running.
        /// </summary>
        [Description("A block transfer is running; read only")]
        Busy = 1 << 0,

        /// <summary>
        /// Start, or go on after a pause.
        /// </summary>
        [Description("Start, or go on after a pause; 0 pauses the transfer")]
        Start = 1 << 1,

        /// <summary>
        /// Reset the block transfer engine.
        /// </summary>
        [Description("Reset the block transfer engine")]
        Reset = 1 << 2,

        /// <summary>
        /// A transfer has started and is not finished, also while paused.
        /// </summary>
        [Description("A transfer has started and is not finished, also while paused; read only")]
        InProgress = 1 << 3,
    }

    /// <summary>
    /// Bits of the hidden DAC register.
    /// </summary>
    [Flags]
    public enum CirrusHiddenDacBits : byte
    {
        /// <summary>
        /// Extended pixel format, used when bits 7 and 6 are both 1.
        /// </summary>
        [Description("Extended pixel format, used when bits 7 and 6 are both 1")]
        ExtendedModeSelect = 0x0F,

        /// <summary>
        /// In 5-5-5 mode, pixel bit 15 chooses between palette and direct colour.
        /// </summary>
        [Description("In 5-5-5 mode, pixel bit 15 chooses between palette and direct colour")]
        Mixed555 = 1 << 4,

        /// <summary>
        /// 16-bit pixels use only the rising edge of the clock.
        /// </summary>
        [Description("16-bit pixels use only the rising edge of the clock")]
        ClockingMode2 = 1 << 5,

        /// <summary>
        /// Bits 3 to 0 choose the pixel format.
        /// </summary>
        [Description("Bits 3 to 0 choose the pixel format")]
        AllExtendedModes = 1 << 6,

        /// <summary>
        /// Extended colour on.
        /// </summary>
        [Description("Extended colour on; 5-5-5 while bit 6 is 0")]
        Enable555 = 1 << 7,
    }
}

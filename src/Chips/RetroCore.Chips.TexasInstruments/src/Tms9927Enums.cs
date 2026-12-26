//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.TexasInstruments
{
    /// <summary>
    /// The 16 addresses of the TMS9927 register / command window (A0-A3). Offsets 0-6 and
    /// 0xC-0xD load registers, 8-9 read the cursor, the rest are command strobes: the write itself
    /// is the command, the data byte is ignored.
    /// </summary>
    public enum Tms9927Register
    {
        /// <summary>
        /// R0 horizontal character count: characters per line minus 1.
        /// </summary>
        [System.ComponentModel.Description("R0 horizontal character count: characters per line minus 1")]
        [ChipRegisterBits(typeof(Tms9927Register0Bits), Access = RegisterAccess.WriteOnly)]
        HorizontalCharacterCount = 0x0,

        /// <summary>
        /// R1 bit 7 interlace, bits 3-6 HSYNC width minus 1, bits 0-2 HSYNC delay minus 1.
        /// </summary>
        [System.ComponentModel.Description("R1 bit 7 interlace, bits 3-6 HSYNC width minus 1, bits 0-2 HSYNC delay minus 1")]
        [ChipRegisterBits(typeof(Tms9927Register1Bits), Access = RegisterAccess.WriteOnly)]
        InterlaceAndHorizontalSync = 0x1,

        /// <summary>
        /// R2 bits 3-6 scans per data row minus 1, bits 0-2 characters per data row code (20 32 40 64 72 80 96 132).
        /// </summary>
        [System.ComponentModel.Description("R2 bits 3-6 scans per data row minus 1, bits 0-2 characters per data row code (20 32 40 64 72 80 96 132)")]
        [ChipRegisterBits(typeof(Tms9927Register2Bits), Access = RegisterAccess.WriteOnly)]
        ScansAndCharactersPerRow = 0x2,

        /// <summary>
        /// R3 bits 6-7 skew, bits 0-5 data rows per frame minus 1.
        /// </summary>
        [System.ComponentModel.Description("R3 bits 6-7 skew, bits 0-5 data rows per frame minus 1")]
        [ChipRegisterBits(typeof(Tms9927Register3Bits), Access = RegisterAccess.WriteOnly)]
        SkewAndDataRowsPerFrame = 0x3,

        /// <summary>
        /// R4 scan lines per frame: 2 x R4 + 256 (non-interlaced), 2 x R4 + 513 (interlaced).
        /// </summary>
        [System.ComponentModel.Description("R4 scan lines per frame: 2 x R4 + 256 (non-interlaced), 2 x R4 + 513 (interlaced)")]
        [ChipRegisterBits(typeof(Tms9927Register0Bits), Access = RegisterAccess.WriteOnly)]
        ScanLinesPerFrame = 0x4,

        /// <summary>
        /// R5 vertical data start: scan lines from the start of VSYNC to the first displayed row.
        /// </summary>
        [System.ComponentModel.Description("R5 vertical data start: scan lines from the start of VSYNC to the first displayed row")]
        [ChipRegisterBits(typeof(Tms9927Register0Bits), Access = RegisterAccess.WriteOnly)]
        VerticalDataStart = 0x5,

        /// <summary>
        /// R6 bits 0-5 last displayed data row.
        /// </summary>
        [System.ComponentModel.Description("R6 bits 0-5 last displayed data row")]
        [ChipRegisterBits(typeof(Tms9927Register6Bits), Access = RegisterAccess.WriteOnly)]
        LastDisplayedDataRow = 0x6,

        /// <summary>
        /// Command: processor-initiated self load of R0-R6 from external PROM (not modelled: only latches the reset).
        /// </summary>
        [System.ComponentModel.Description("Command: processor-initiated self load of R0-R6 from external PROM (not modelled: only latches the reset)")]
        ProcessorSelfLoad = 0x7,

        /// <summary>
        /// R7 cursor character address (read).
        /// </summary>
        [System.ComponentModel.Description("R7 cursor character address (read)")]
        [ChipRegisterBits(typeof(Tms9927Register0Bits), Access = RegisterAccess.ReadOnly)]
        ReadCursorCharacterAddress = 0x8,

        /// <summary>
        /// R8 bits 0-5 cursor row address (read).
        /// </summary>
        [System.ComponentModel.Description("R8 bits 0-5 cursor row address (read)")]
        [ChipRegisterBits(typeof(Tms9927Register6Bits), Access = RegisterAccess.ReadOnly)]
        ReadCursorRowAddress = 0x9,

        /// <summary>
        /// Command: reset the timing chain to the top left of the page and hold it until Start Timing Chain.
        /// </summary>
        [System.ComponentModel.Description("Command: reset the timing chain to the top left of the page and hold it until Start Timing Chain")]
        ResetTimingChain = 0xA,

        /// <summary>
        /// Command: up-scroll, increments the address of the first displayed data row.
        /// </summary>
        [System.ComponentModel.Description("Command: up-scroll, increments the address of the first displayed data row")]
        UpScroll = 0xB,

        /// <summary>
        /// R7 cursor character address (load).
        /// </summary>
        [System.ComponentModel.Description("R7 cursor character address (load)")]
        [ChipRegisterBits(typeof(Tms9927Register0Bits), Access = RegisterAccess.WriteOnly)]
        LoadCursorCharacterAddress = 0xC,

        /// <summary>
        /// R8 bits 0-5 cursor row address (load).
        /// </summary>
        [System.ComponentModel.Description("R8 bits 0-5 cursor row address (load)")]
        [ChipRegisterBits(typeof(Tms9927Register6Bits), Access = RegisterAccess.WriteOnly)]
        LoadCursorRowAddress = 0xD,

        /// <summary>
        /// Command: start the timing chain after a reset or self load.
        /// </summary>
        [System.ComponentModel.Description("Command: start the timing chain after a reset or self load")]
        StartTimingChain = 0xE,

        /// <summary>
        /// Command: non-processor self load (not modelled: only latches the reset).
        /// </summary>
        [System.ComponentModel.Description("Command: non-processor self load (not modelled: only latches the reset)")]
        NonProcessorSelfLoad = 0xF,
    }

    /// <summary>
    /// Plain 8-bit value registers (R0, R4, R5, R7): all eight bits are data.
    /// </summary>
    [Flags]
    public enum Tms9927Register0Bits : byte
    {
        /// <summary>
        /// bit 0 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 0 of the value")]
        Bit0 = 1 << 0,
        /// <summary>
        /// bit 1 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 1 of the value")]
        Bit1 = 1 << 1,
        /// <summary>
        /// bit 2 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 2 of the value")]
        Bit2 = 1 << 2,
        /// <summary>
        /// bit 3 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 3 of the value")]
        Bit3 = 1 << 3,
        /// <summary>
        /// bit 4 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 4 of the value")]
        Bit4 = 1 << 4,
        /// <summary>
        /// bit 5 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 5 of the value")]
        Bit5 = 1 << 5,
        /// <summary>
        /// bit 6 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 6 of the value")]
        Bit6 = 1 << 6,
        /// <summary>
        /// bit 7 of the value.
        /// </summary>
        [System.ComponentModel.Description("bit 7 of the value")]
        Bit7 = 1 << 7,
    }

    /// <summary>
    /// R1: interlace flag, HSYNC width and HSYNC delay.
    /// </summary>
    [Flags]
    public enum Tms9927Register1Bits : byte
    {
        /// <summary>
        /// HSYNC delay bit 0 (delay = bits 0-2 plus 1 character times).
        /// </summary>
        [System.ComponentModel.Description("HSYNC delay bit 0 (delay = bits 0-2 plus 1 character times)")]
        HsyncDelay0 = 1 << 0,
        /// <summary>
        /// HSYNC delay bit 1.
        /// </summary>
        [System.ComponentModel.Description("HSYNC delay bit 1")]
        HsyncDelay1 = 1 << 1,
        /// <summary>
        /// HSYNC delay bit 2.
        /// </summary>
        [System.ComponentModel.Description("HSYNC delay bit 2")]
        HsyncDelay2 = 1 << 2,
        /// <summary>
        /// HSYNC width bit 0 (width = bits 3-6 plus 1 character times).
        /// </summary>
        [System.ComponentModel.Description("HSYNC width bit 0 (width = bits 3-6 plus 1 character times)")]
        HsyncWidth0 = 1 << 3,
        /// <summary>
        /// HSYNC width bit 1.
        /// </summary>
        [System.ComponentModel.Description("HSYNC width bit 1")]
        HsyncWidth1 = 1 << 4,
        /// <summary>
        /// HSYNC width bit 2.
        /// </summary>
        [System.ComponentModel.Description("HSYNC width bit 2")]
        HsyncWidth2 = 1 << 5,
        /// <summary>
        /// HSYNC width bit 3.
        /// </summary>
        [System.ComponentModel.Description("HSYNC width bit 3")]
        HsyncWidth3 = 1 << 6,
        /// <summary>
        /// 1 = interlaced, 0 = non-interlaced.
        /// </summary>
        [System.ComponentModel.Description("1 = interlaced, 0 = non-interlaced")]
        Interlaced = 1 << 7,
    }

    /// <summary>
    /// R2: scans per data row and the characters-per-row code.
    /// </summary>
    [Flags]
    public enum Tms9927Register2Bits : byte
    {
        /// <summary>
        /// characters per row code bit 0 (code 0-7 = 20 32 40 64 72 80 96 132).
        /// </summary>
        [System.ComponentModel.Description("characters per row code bit 0 (code 0-7 = 20 32 40 64 72 80 96 132)")]
        CharsPerRow0 = 1 << 0,
        /// <summary>
        /// characters per row code bit 1.
        /// </summary>
        [System.ComponentModel.Description("characters per row code bit 1")]
        CharsPerRow1 = 1 << 1,
        /// <summary>
        /// characters per row code bit 2.
        /// </summary>
        [System.ComponentModel.Description("characters per row code bit 2")]
        CharsPerRow2 = 1 << 2,
        /// <summary>
        /// scans per data row minus 1, bit 0.
        /// </summary>
        [System.ComponentModel.Description("scans per data row minus 1, bit 0")]
        ScansPerRow0 = 1 << 3,
        /// <summary>
        /// scans per data row minus 1, bit 1.
        /// </summary>
        [System.ComponentModel.Description("scans per data row minus 1, bit 1")]
        ScansPerRow1 = 1 << 4,
        /// <summary>
        /// scans per data row minus 1, bit 2.
        /// </summary>
        [System.ComponentModel.Description("scans per data row minus 1, bit 2")]
        ScansPerRow2 = 1 << 5,
        /// <summary>
        /// scans per data row minus 1, bit 3.
        /// </summary>
        [System.ComponentModel.Description("scans per data row minus 1, bit 3")]
        ScansPerRow3 = 1 << 6,
        /// <summary>
        /// not used.
        /// </summary>
        [System.ComponentModel.Description("not used")]
        Unused7 = 1 << 7,
    }

    /// <summary>
    /// R3: skew bits and data rows per frame.
    /// </summary>
    [Flags]
    public enum Tms9927Register3Bits : byte
    {
        /// <summary>
        /// data rows per frame minus 1, bit 0.
        /// </summary>
        [System.ComponentModel.Description("data rows per frame minus 1, bit 0")]
        Rows0 = 1 << 0,
        /// <summary>
        /// data rows per frame minus 1, bit 1.
        /// </summary>
        [System.ComponentModel.Description("data rows per frame minus 1, bit 1")]
        Rows1 = 1 << 1,
        /// <summary>
        /// data rows per frame minus 1, bit 2.
        /// </summary>
        [System.ComponentModel.Description("data rows per frame minus 1, bit 2")]
        Rows2 = 1 << 2,
        /// <summary>
        /// data rows per frame minus 1, bit 3.
        /// </summary>
        [System.ComponentModel.Description("data rows per frame minus 1, bit 3")]
        Rows3 = 1 << 3,
        /// <summary>
        /// data rows per frame minus 1, bit 4.
        /// </summary>
        [System.ComponentModel.Description("data rows per frame minus 1, bit 4")]
        Rows4 = 1 << 4,
        /// <summary>
        /// data rows per frame minus 1, bit 5.
        /// </summary>
        [System.ComponentModel.Description("data rows per frame minus 1, bit 5")]
        Rows5 = 1 << 5,
        /// <summary>
        /// skew bit 0 (sync and blank delay 0 2 1 2 character times, cursor delay 0 1 0 2).
        /// </summary>
        [System.ComponentModel.Description("skew bit 0 (sync and blank delay 0 2 1 2 character times, cursor delay 0 1 0 2)")]
        Skew0 = 1 << 6,
        /// <summary>
        /// skew bit 1.
        /// </summary>
        [System.ComponentModel.Description("skew bit 1")]
        Skew1 = 1 << 7,
    }

    /// <summary>
    /// R6 and R8: a 6-bit data row number in bits 0-5.
    /// </summary>
    [Flags]
    public enum Tms9927Register6Bits : byte
    {
        /// <summary>
        /// row number bit 0.
        /// </summary>
        [System.ComponentModel.Description("row number bit 0")]
        Row0 = 1 << 0,
        /// <summary>
        /// row number bit 1.
        /// </summary>
        [System.ComponentModel.Description("row number bit 1")]
        Row1 = 1 << 1,
        /// <summary>
        /// row number bit 2.
        /// </summary>
        [System.ComponentModel.Description("row number bit 2")]
        Row2 = 1 << 2,
        /// <summary>
        /// row number bit 3.
        /// </summary>
        [System.ComponentModel.Description("row number bit 3")]
        Row3 = 1 << 3,
        /// <summary>
        /// row number bit 4.
        /// </summary>
        [System.ComponentModel.Description("row number bit 4")]
        Row4 = 1 << 4,
        /// <summary>
        /// row number bit 5.
        /// </summary>
        [System.ComponentModel.Description("row number bit 5")]
        Row5 = 1 << 5,
        /// <summary>
        /// not used.
        /// </summary>
        [System.ComponentModel.Description("not used")]
        Unused6 = 1 << 6,
        /// <summary>
        /// not used.
        /// </summary>
        [System.ComponentModel.Description("not used")]
        Unused7 = 1 << 7,
    }
}

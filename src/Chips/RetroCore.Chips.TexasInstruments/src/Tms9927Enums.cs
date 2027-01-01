//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/video/tms9927.cpp
//   license:BSD-3-Clause, copyright-holders:Aaron Giles
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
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
        HorizontalCharacterCount = 0x0,

        /// <summary>
        /// R1 bit 7 interlace, bits 3-6 HSYNC width minus 1, bits 0-2 HSYNC delay minus 1.
        /// </summary>
        [System.ComponentModel.Description("R1 bit 7 interlace, bits 3-6 HSYNC width minus 1, bits 0-2 HSYNC delay minus 1")]
        [ChipRegisterBits(typeof(Tms9927HorizontalSyncFields))]
        InterlaceAndHorizontalSync = 0x1,

        /// <summary>
        /// R2 bits 3-6 scans per data row minus 1, bits 0-2 characters per data row code (20 32 40 64 72 80 96 132).
        /// </summary>
        [System.ComponentModel.Description("R2 bits 3-6 scans per data row minus 1, bits 0-2 characters per data row code (20 32 40 64 72 80 96 132)")]
        [ChipRegisterBits(typeof(Tms9927RowFields))]
        ScansAndCharactersPerRow = 0x2,

        /// <summary>
        /// R3 bits 6-7 skew, bits 0-5 data rows per frame minus 1.
        /// </summary>
        [System.ComponentModel.Description("R3 bits 6-7 skew, bits 0-5 data rows per frame minus 1")]
        [ChipRegisterBits(typeof(Tms9927SkewFields))]
        SkewAndDataRowsPerFrame = 0x3,

        /// <summary>
        /// R4 scan lines per frame: 2 x R4 + 256 (non-interlaced), 2 x R4 + 513 (interlaced).
        /// </summary>
        [System.ComponentModel.Description("R4 scan lines per frame: 2 x R4 + 256 (non-interlaced), 2 x R4 + 513 (interlaced)")]
        ScanLinesPerFrame = 0x4,

        /// <summary>
        /// R5 vertical data start: scan lines from the start of VSYNC to the first displayed row.
        /// </summary>
        [System.ComponentModel.Description("R5 vertical data start: scan lines from the start of VSYNC to the first displayed row")]
        VerticalDataStart = 0x5,

        /// <summary>
        /// R6 bits 0-5 last displayed data row.
        /// </summary>
        [System.ComponentModel.Description("R6 bits 0-5 last displayed data row")]
        [ChipRegisterBits(typeof(Tms9927RowNumberFields))]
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
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadCursorCharacterAddress = 0x8,

        /// <summary>
        /// R8 bits 0-5 cursor row address (read).
        /// </summary>
        [System.ComponentModel.Description("R8 bits 0-5 cursor row address (read)")]
        [ChipRegisterBits(typeof(Tms9927RowNumberFields), Access = RegisterAccess.ReadOnly)]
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
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadCursorCharacterAddress = 0xC,

        /// <summary>
        /// R8 bits 0-5 cursor row address (load).
        /// </summary>
        [System.ComponentModel.Description("R8 bits 0-5 cursor row address (load)")]
        [ChipRegisterBits(typeof(Tms9927RowNumberFields), Access = RegisterAccess.WriteOnly)]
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
}

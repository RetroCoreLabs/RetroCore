//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun FBC Reference Manual, chapters 2 to 11 (figures 3-2, 5-1, 8-1, 9-4, 10-2, 11-1)
//   Sun TEC Reference Manual, chapters 3 to 7 (figures 3-4, 3-5, 3-7, 5-2, 6-4, 7-2 to 7-8)
//   SBus Color Frame Buffer cgsix manual 800-5114-10, address map
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Set-up of the drawing chip.
    /// </summary>
    public enum SunCgSixFhcRegister
    {
        /// <summary>
        /// What the board is, and switches for tests.
        /// </summary>
        [Description("What the board is, and switches for tests")]
        [ChipRegisterBits(typeof(SunCgSixConfigBits), Access = RegisterAccess.ReadWrite)]
        Config = 0,
    }

    /// <summary>
    /// Bits of the CONFIG register.
    /// </summary>
    [Flags]
    public enum SunCgSixConfigBits : uint
    {
        /// <summary>
        /// Test window, X.
        /// </summary>
        [Description("Test window, X")]
        TestX = 0x0000000Fu,

        /// <summary>
        /// Test window, Y.
        /// </summary>
        [Description("Test window, Y")]
        TestY = 0x000000F0u,

        /// <summary>
        /// The write also sets the test window.
        /// </summary>
        [Description("The write also sets the test window")]
        ModifyTest = 1u << 8,

        /// <summary>
        /// Byte order for: 0 SPARC, 1 68020, 2 80386.
        /// </summary>
        [Description("Byte order for: 0 SPARC, 1 68020, 2 80386")]
        Processor = 0x00000600u,

        /// <summary>
        /// Width of the screen: 0 = 1024, 1 = 1152, 2 = 1280, 3 = 1600.
        /// </summary>
        [Description("Width of the screen: 0 = 1024, 1 = 1152, 2 = 1280, 3 = 1600")]
        Resolution = 0x00001800u,

        /// <summary>
        /// Bytes in the order of the 80386.
        /// </summary>
        [Description("Bytes in the order of the 80386")]
        ByteReversal = 1u << 13,

        /// <summary>
        /// Resets the drawing chip.
        /// </summary>
        [Description("Resets the drawing chip")]
        Reset = 1u << 15,

        /// <summary>
        /// Destination cache off.
        /// </summary>
        [Description("Destination cache off")]
        NoDestinationCache = 1u << 16,

        /// <summary>
        /// Source cache off.
        /// </summary>
        [Description("Source cache off")]
        NoSourceCache = 1u << 17,

        /// <summary>
        /// Row cache off.
        /// </summary>
        [Description("Row cache off")]
        NoRowCache = 1u << 18,

        /// <summary>
        /// Fast raster operations off.
        /// </summary>
        [Description("Fast raster operations off")]
        NoFastRop = 1u << 19,

        /// <summary>
        /// Version of the chip.
        /// </summary>
        [Description("Version of the chip")]
        Version = 0x00F00000u,

        /// <summary>
        /// 61 (hex) = GX on this board.
        /// </summary>
        [Description("61 (hex) = GX on this board")]
        BoardId = 0xFF000000u,
    }

    /// <summary>
    /// Timing of the picture, and the cursor.
    /// </summary>
    public enum SunCgSixThcRegister
    {
        /// <summary>
        /// Start (bits 22 to 16) and end (6 to 0) of the horizontal sync.
        /// </summary>
        [Description("Start (bits 22 to 16) and end (6 to 0) of the horizontal sync")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalSync = 0x800,

        /// <summary>
        /// Horizontal sync during the vertical sync; bits 10 to 0 give the line drawn now.
        /// </summary>
        [Description("Horizontal sync during the vertical sync; bits 10 to 0 give the line drawn now")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SyncInVertical = 0x804,

        /// <summary>
        /// Start (22 to 16) and end (6 to 0) of the visible part of a line.
        /// </summary>
        [Description("Start (22 to 16) and end (6 to 0) of the visible part of a line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        HorizontalDisplay = 0x808,

        /// <summary>
        /// First (26 to 16) and last (10 to 0) line of the vertical sync.
        /// </summary>
        [Description("First (26 to 16) and last (10 to 0) line of the vertical sync")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalSync = 0x80C,

        /// <summary>
        /// First (26 to 16) and last (10 to 0) visible line.
        /// </summary>
        [Description("First (26 to 16) and last (10 to 0) visible line")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VerticalDisplay = 0x810,

        /// <summary>
        /// Clocks between two memory refreshes, less one.
        /// </summary>
        [Description("Clocks between two memory refreshes, less one")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Refresh = 0x814,

        /// <summary>
        /// Picture, sync and interrupt.
        /// </summary>
        [Description("Picture, sync and interrupt")]
        [ChipRegisterBits(typeof(SunCgSixThcMiscBits), Access = RegisterAccess.ReadWrite)]
        Misc = 0x818,

        /// <summary>
        /// Where the cursor is.
        /// </summary>
        [Description("Where the cursor is")]
        [ChipRegisterBits(typeof(SunCgSixCursorBits), Access = RegisterAccess.ReadWrite)]
        CursorPosition = 0x8FC,

        /// <summary>
        /// Cursor picture, plane A, line 0.
        /// </summary>
        [Description("Cursor picture, plane A, line 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA0 = 0x900,

        /// <summary>
        /// Cursor picture, plane A, line 1.
        /// </summary>
        [Description("Cursor picture, plane A, line 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA1 = 0x904,

        /// <summary>
        /// Cursor picture, plane A, line 2.
        /// </summary>
        [Description("Cursor picture, plane A, line 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA2 = 0x908,

        /// <summary>
        /// Cursor picture, plane A, line 3.
        /// </summary>
        [Description("Cursor picture, plane A, line 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA3 = 0x90C,

        /// <summary>
        /// Cursor picture, plane A, line 4.
        /// </summary>
        [Description("Cursor picture, plane A, line 4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA4 = 0x910,

        /// <summary>
        /// Cursor picture, plane A, line 5.
        /// </summary>
        [Description("Cursor picture, plane A, line 5")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA5 = 0x914,

        /// <summary>
        /// Cursor picture, plane A, line 6.
        /// </summary>
        [Description("Cursor picture, plane A, line 6")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA6 = 0x918,

        /// <summary>
        /// Cursor picture, plane A, line 7.
        /// </summary>
        [Description("Cursor picture, plane A, line 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA7 = 0x91C,

        /// <summary>
        /// Cursor picture, plane A, line 8.
        /// </summary>
        [Description("Cursor picture, plane A, line 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA8 = 0x920,

        /// <summary>
        /// Cursor picture, plane A, line 9.
        /// </summary>
        [Description("Cursor picture, plane A, line 9")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA9 = 0x924,

        /// <summary>
        /// Cursor picture, plane A, line 10.
        /// </summary>
        [Description("Cursor picture, plane A, line 10")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA10 = 0x928,

        /// <summary>
        /// Cursor picture, plane A, line 11.
        /// </summary>
        [Description("Cursor picture, plane A, line 11")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA11 = 0x92C,

        /// <summary>
        /// Cursor picture, plane A, line 12.
        /// </summary>
        [Description("Cursor picture, plane A, line 12")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA12 = 0x930,

        /// <summary>
        /// Cursor picture, plane A, line 13.
        /// </summary>
        [Description("Cursor picture, plane A, line 13")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA13 = 0x934,

        /// <summary>
        /// Cursor picture, plane A, line 14.
        /// </summary>
        [Description("Cursor picture, plane A, line 14")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA14 = 0x938,

        /// <summary>
        /// Cursor picture, plane A, line 15.
        /// </summary>
        [Description("Cursor picture, plane A, line 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA15 = 0x93C,

        /// <summary>
        /// Cursor picture, plane A, line 16.
        /// </summary>
        [Description("Cursor picture, plane A, line 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA16 = 0x940,

        /// <summary>
        /// Cursor picture, plane A, line 17.
        /// </summary>
        [Description("Cursor picture, plane A, line 17")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA17 = 0x944,

        /// <summary>
        /// Cursor picture, plane A, line 18.
        /// </summary>
        [Description("Cursor picture, plane A, line 18")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA18 = 0x948,

        /// <summary>
        /// Cursor picture, plane A, line 19.
        /// </summary>
        [Description("Cursor picture, plane A, line 19")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA19 = 0x94C,

        /// <summary>
        /// Cursor picture, plane A, line 20.
        /// </summary>
        [Description("Cursor picture, plane A, line 20")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA20 = 0x950,

        /// <summary>
        /// Cursor picture, plane A, line 21.
        /// </summary>
        [Description("Cursor picture, plane A, line 21")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA21 = 0x954,

        /// <summary>
        /// Cursor picture, plane A, line 22.
        /// </summary>
        [Description("Cursor picture, plane A, line 22")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA22 = 0x958,

        /// <summary>
        /// Cursor picture, plane A, line 23.
        /// </summary>
        [Description("Cursor picture, plane A, line 23")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA23 = 0x95C,

        /// <summary>
        /// Cursor picture, plane A, line 24.
        /// </summary>
        [Description("Cursor picture, plane A, line 24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA24 = 0x960,

        /// <summary>
        /// Cursor picture, plane A, line 25.
        /// </summary>
        [Description("Cursor picture, plane A, line 25")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA25 = 0x964,

        /// <summary>
        /// Cursor picture, plane A, line 26.
        /// </summary>
        [Description("Cursor picture, plane A, line 26")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA26 = 0x968,

        /// <summary>
        /// Cursor picture, plane A, line 27.
        /// </summary>
        [Description("Cursor picture, plane A, line 27")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA27 = 0x96C,

        /// <summary>
        /// Cursor picture, plane A, line 28.
        /// </summary>
        [Description("Cursor picture, plane A, line 28")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA28 = 0x970,

        /// <summary>
        /// Cursor picture, plane A, line 29.
        /// </summary>
        [Description("Cursor picture, plane A, line 29")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA29 = 0x974,

        /// <summary>
        /// Cursor picture, plane A, line 30.
        /// </summary>
        [Description("Cursor picture, plane A, line 30")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA30 = 0x978,

        /// <summary>
        /// Cursor picture, plane A, line 31.
        /// </summary>
        [Description("Cursor picture, plane A, line 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorA31 = 0x97C,

        /// <summary>
        /// Cursor picture, plane B, line 0.
        /// </summary>
        [Description("Cursor picture, plane B, line 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB0 = 0x980,

        /// <summary>
        /// Cursor picture, plane B, line 1.
        /// </summary>
        [Description("Cursor picture, plane B, line 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB1 = 0x984,

        /// <summary>
        /// Cursor picture, plane B, line 2.
        /// </summary>
        [Description("Cursor picture, plane B, line 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB2 = 0x988,

        /// <summary>
        /// Cursor picture, plane B, line 3.
        /// </summary>
        [Description("Cursor picture, plane B, line 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB3 = 0x98C,

        /// <summary>
        /// Cursor picture, plane B, line 4.
        /// </summary>
        [Description("Cursor picture, plane B, line 4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB4 = 0x990,

        /// <summary>
        /// Cursor picture, plane B, line 5.
        /// </summary>
        [Description("Cursor picture, plane B, line 5")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB5 = 0x994,

        /// <summary>
        /// Cursor picture, plane B, line 6.
        /// </summary>
        [Description("Cursor picture, plane B, line 6")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB6 = 0x998,

        /// <summary>
        /// Cursor picture, plane B, line 7.
        /// </summary>
        [Description("Cursor picture, plane B, line 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB7 = 0x99C,

        /// <summary>
        /// Cursor picture, plane B, line 8.
        /// </summary>
        [Description("Cursor picture, plane B, line 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB8 = 0x9A0,

        /// <summary>
        /// Cursor picture, plane B, line 9.
        /// </summary>
        [Description("Cursor picture, plane B, line 9")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB9 = 0x9A4,

        /// <summary>
        /// Cursor picture, plane B, line 10.
        /// </summary>
        [Description("Cursor picture, plane B, line 10")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB10 = 0x9A8,

        /// <summary>
        /// Cursor picture, plane B, line 11.
        /// </summary>
        [Description("Cursor picture, plane B, line 11")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB11 = 0x9AC,

        /// <summary>
        /// Cursor picture, plane B, line 12.
        /// </summary>
        [Description("Cursor picture, plane B, line 12")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB12 = 0x9B0,

        /// <summary>
        /// Cursor picture, plane B, line 13.
        /// </summary>
        [Description("Cursor picture, plane B, line 13")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB13 = 0x9B4,

        /// <summary>
        /// Cursor picture, plane B, line 14.
        /// </summary>
        [Description("Cursor picture, plane B, line 14")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB14 = 0x9B8,

        /// <summary>
        /// Cursor picture, plane B, line 15.
        /// </summary>
        [Description("Cursor picture, plane B, line 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB15 = 0x9BC,

        /// <summary>
        /// Cursor picture, plane B, line 16.
        /// </summary>
        [Description("Cursor picture, plane B, line 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB16 = 0x9C0,

        /// <summary>
        /// Cursor picture, plane B, line 17.
        /// </summary>
        [Description("Cursor picture, plane B, line 17")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB17 = 0x9C4,

        /// <summary>
        /// Cursor picture, plane B, line 18.
        /// </summary>
        [Description("Cursor picture, plane B, line 18")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB18 = 0x9C8,

        /// <summary>
        /// Cursor picture, plane B, line 19.
        /// </summary>
        [Description("Cursor picture, plane B, line 19")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB19 = 0x9CC,

        /// <summary>
        /// Cursor picture, plane B, line 20.
        /// </summary>
        [Description("Cursor picture, plane B, line 20")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB20 = 0x9D0,

        /// <summary>
        /// Cursor picture, plane B, line 21.
        /// </summary>
        [Description("Cursor picture, plane B, line 21")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB21 = 0x9D4,

        /// <summary>
        /// Cursor picture, plane B, line 22.
        /// </summary>
        [Description("Cursor picture, plane B, line 22")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB22 = 0x9D8,

        /// <summary>
        /// Cursor picture, plane B, line 23.
        /// </summary>
        [Description("Cursor picture, plane B, line 23")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB23 = 0x9DC,

        /// <summary>
        /// Cursor picture, plane B, line 24.
        /// </summary>
        [Description("Cursor picture, plane B, line 24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB24 = 0x9E0,

        /// <summary>
        /// Cursor picture, plane B, line 25.
        /// </summary>
        [Description("Cursor picture, plane B, line 25")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB25 = 0x9E4,

        /// <summary>
        /// Cursor picture, plane B, line 26.
        /// </summary>
        [Description("Cursor picture, plane B, line 26")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB26 = 0x9E8,

        /// <summary>
        /// Cursor picture, plane B, line 27.
        /// </summary>
        [Description("Cursor picture, plane B, line 27")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB27 = 0x9EC,

        /// <summary>
        /// Cursor picture, plane B, line 28.
        /// </summary>
        [Description("Cursor picture, plane B, line 28")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB28 = 0x9F0,

        /// <summary>
        /// Cursor picture, plane B, line 29.
        /// </summary>
        [Description("Cursor picture, plane B, line 29")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB29 = 0x9F4,

        /// <summary>
        /// Cursor picture, plane B, line 30.
        /// </summary>
        [Description("Cursor picture, plane B, line 30")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB30 = 0x9F8,

        /// <summary>
        /// Cursor picture, plane B, line 31.
        /// </summary>
        [Description("Cursor picture, plane B, line 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        CursorB31 = 0x9FC,
    }

    /// <summary>
    /// Bits of the HCMISC register.
    /// </summary>
    [Flags]
    public enum SunCgSixThcMiscBits : uint
    {
        /// <summary>
        /// Load cycles before a memory transfer.
        /// </summary>
        [Description("Load cycles before a memory transfer")]
        TransferCycles = 0x0000000Fu,

        /// <summary>
        /// The vertical blank interrupt came; write a 1 to clear it.
        /// </summary>
        [Description("The vertical blank interrupt came; write a 1 to clear it")]
        Interrupt = 1u << 4,

        /// <summary>
        /// The vertical blank interrupts.
        /// </summary>
        [Description("The vertical blank interrupts")]
        InterruptEnable = 1u << 5,

        /// <summary>
        /// Counts 32 pixels at a time (1600 wide), not 16.
        /// </summary>
        [Description("Counts 32 pixels at a time (1600 wide), not 16")]
        CursorResolution = 1u << 6,

        /// <summary>
        /// The sync output is on.
        /// </summary>
        [Description("The sync output is on")]
        SyncEnable = 1u << 7,

        /// <summary>
        /// 0 while the vertical sync is on.
        /// </summary>
        [Description("0 while the vertical sync is on")]
        VerticalSync = 1u << 8,

        /// <summary>
        /// 0 while the sync is on.
        /// </summary>
        [Description("0 while the sync is on")]
        Sync = 1u << 9,

        /// <summary>
        /// The picture is shown.
        /// </summary>
        [Description("The picture is shown")]
        VideoEnable = 1u << 10,

        /// <summary>
        /// Resets the timing chip.
        /// </summary>
        [Description("Resets the timing chip")]
        Reset = 1u << 12,

        /// <summary>
        /// Version of the chip.
        /// </summary>
        [Description("Version of the chip")]
        Revision = 0x000F0000u,
    }

    /// <summary>
    /// The two halves of the cursor position.
    /// </summary>
    [Flags]
    public enum SunCgSixCursorBits : uint
    {
        /// <summary>
        /// Line, signed.
        /// </summary>
        [Description("Line, signed")]
        Y = 0x0000FFFFu,

        /// <summary>
        /// Column, signed.
        /// </summary>
        [Description("Column, signed")]
        X = 0xFFFF0000u,
    }

    /// <summary>
    /// Registers of the drawing chip.
    /// </summary>
    public enum SunCgSixFbcRegister
    {
        /// <summary>
        /// How it draws, and which buffer.
        /// </summary>
        [Description("How it draws, and which buffer")]
        [ChipRegisterBits(typeof(SunCgSixFbcMiscBits), Access = RegisterAccess.ReadWrite)]
        Misc = 0x004,

        /// <summary>
        /// State of the drawing chip.
        /// </summary>
        [Description("State of the drawing chip")]
        [ChipRegisterBits(typeof(SunCgSixFbcStatusBits), Access = RegisterAccess.ReadWrite)]
        Status = 0x010,

        /// <summary>
        /// A read draws the shape that was entered.
        /// </summary>
        [Description("A read draws the shape that was entered")]
        [ChipRegisterBits(typeof(SunCgSixFbcStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        DrawStatus = 0x014,

        /// <summary>
        /// A read copies the rectangle that was entered.
        /// </summary>
        [Description("A read copies the rectangle that was entered")]
        [ChipRegisterBits(typeof(SunCgSixFbcStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        BlitStatus = 0x018,

        /// <summary>
        /// A write draws a piece of a letter.
        /// </summary>
        [Description("A write draws a piece of a letter")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Font = 0x01C,

        /// <summary>
        /// Point 0, X, signed.
        /// </summary>
        [Description("Point 0, X, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        X0 = 0x080,

        /// <summary>
        /// Point 0, Y, signed.
        /// </summary>
        [Description("Point 0, Y, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Y0 = 0x084,

        /// <summary>
        /// Point 0, Z, signed; used for clipping only.
        /// </summary>
        [Description("Point 0, Z, signed; used for clipping only")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Z0 = 0x088,

        /// <summary>
        /// Point 1, X, signed.
        /// </summary>
        [Description("Point 1, X, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        X1 = 0x090,

        /// <summary>
        /// Point 1, Y, signed.
        /// </summary>
        [Description("Point 1, Y, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Y1 = 0x094,

        /// <summary>
        /// Point 1, Z, signed; used for clipping only.
        /// </summary>
        [Description("Point 1, Z, signed; used for clipping only")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Z1 = 0x098,

        /// <summary>
        /// Point 2, X, signed.
        /// </summary>
        [Description("Point 2, X, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        X2 = 0x0A0,

        /// <summary>
        /// Point 2, Y, signed.
        /// </summary>
        [Description("Point 2, Y, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Y2 = 0x0A4,

        /// <summary>
        /// Point 2, Z, signed; used for clipping only.
        /// </summary>
        [Description("Point 2, Z, signed; used for clipping only")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Z2 = 0x0A8,

        /// <summary>
        /// Point 3, X, signed.
        /// </summary>
        [Description("Point 3, X, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        X3 = 0x0B0,

        /// <summary>
        /// Point 3, Y, signed.
        /// </summary>
        [Description("Point 3, Y, signed")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Y3 = 0x0B4,

        /// <summary>
        /// Point 3, Z, signed; used for clipping only.
        /// </summary>
        [Description("Point 3, Z, signed; used for clipping only")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Z3 = 0x0B8,

        /// <summary>
        /// Added to every X of a drawing.
        /// </summary>
        [Description("Added to every X of a drawing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RasterOffsetX = 0x0C0,

        /// <summary>
        /// Added to every Y of a drawing.
        /// </summary>
        [Description("Added to every Y of a drawing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RasterOffsetY = 0x0C4,

        /// <summary>
        /// Added to X after each piece of a letter.
        /// </summary>
        [Description("Added to X after each piece of a letter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AutoIncrementX = 0x0D0,

        /// <summary>
        /// Added to Y after each piece of a letter.
        /// </summary>
        [Description("Added to Y after each piece of a letter")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        AutoIncrementY = 0x0D4,

        /// <summary>
        /// Left edge of the area that may be drawn.
        /// </summary>
        [Description("Left edge of the area that may be drawn")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ClipMinX = 0x0E0,

        /// <summary>
        /// Top edge of the area that may be drawn.
        /// </summary>
        [Description("Top edge of the area that may be drawn")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ClipMinY = 0x0E4,

        /// <summary>
        /// Right edge of the area that may be drawn.
        /// </summary>
        [Description("Right edge of the area that may be drawn")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ClipMaxX = 0x0F0,

        /// <summary>
        /// Bottom edge of the area that may be drawn.
        /// </summary>
        [Description("Bottom edge of the area that may be drawn")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ClipMaxY = 0x0F4,

        /// <summary>
        /// Colour number for ones, 0 to 255.
        /// </summary>
        [Description("Colour number for ones, 0 to 255")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ForegroundColour = 0x100,

        /// <summary>
        /// Colour number for zeros, 0 to 255.
        /// </summary>
        [Description("Colour number for zeros, 0 to 255")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BackgroundColour = 0x104,

        /// <summary>
        /// How new and old pixels are joined.
        /// </summary>
        [Description("How new and old pixels are joined")]
        [ChipRegisterBits(typeof(SunCgSixRasterOpBits), Access = RegisterAccess.ReadWrite)]
        RasterOperation = 0x108,

        /// <summary>
        /// Which of the 8 bits of a pixel may change.
        /// </summary>
        [Description("Which of the 8 bits of a pixel may change")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PlaneMask = 0x10C,

        /// <summary>
        /// Which of 32 pixels may change, one bit each.
        /// </summary>
        [Description("Which of 32 pixels may change, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        PixelMask = 0x110,

        /// <summary>
        /// Where the pattern starts.
        /// </summary>
        [Description("Where the pattern starts")]
        [ChipRegisterBits(typeof(SunCgSixPatternAlignBits), Access = RegisterAccess.ReadWrite)]
        PatternAlign = 0x11C,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 0 and 1.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 0 and 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern0 = 0x120,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 2 and 3.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 2 and 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern1 = 0x124,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 4 and 5.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 4 and 5")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern2 = 0x128,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 6 and 7.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 6 and 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern3 = 0x12C,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 8 and 9.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 8 and 9")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern4 = 0x130,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 10 and 11.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 10 and 11")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern5 = 0x134,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 12 and 13.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 12 and 13")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern6 = 0x138,

        /// <summary>
        /// Pattern of 16 x 16 pixels, lines 14 and 15.
        /// </summary>
        [Description("Pattern of 16 x 16 pixels, lines 14 and 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Pattern7 = 0x13C,
    }

    /// <summary>
    /// Bits of the MISC register; in the two-bit fields 0 leaves the setting as it is.
    /// </summary>
    [Flags]
    public enum SunCgSixFbcMiscBits : uint
    {
        /// <summary>
        /// Next point that an indexed write sets.
        /// </summary>
        [Description("Next point that an indexed write sets")]
        Index = 0x00000030u,

        /// <summary>
        /// The write also sets the point number.
        /// </summary>
        [Description("The write also sets the point number")]
        ModifyIndex = 1u << 6,

        /// <summary>
        /// Buffer on the screen: 1 = first, 2 = second.
        /// </summary>
        [Description("Buffer on the screen: 1 = first, 2 = second")]
        DisplayBuffer = 0x00000180u,

        /// <summary>
        /// Buffer that is read: 1 = first, 2 = second.
        /// </summary>
        [Description("Buffer that is read: 1 = first, 2 = second")]
        ReadBuffer = 0x00000600u,

        /// <summary>
        /// Drawing in the second buffer: 1 = on, 2 = off.
        /// </summary>
        [Description("Drawing in the second buffer: 1 = on, 2 = off")]
        WriteBuffer1 = 0x00001800u,

        /// <summary>
        /// Drawing in the first buffer: 1 = on, 2 = off.
        /// </summary>
        [Description("Drawing in the first buffer: 1 = on, 2 = off")]
        WriteBuffer0 = 0x00006000u,

        /// <summary>
        /// 1 = draw, 2 = only test if the shape is hit.
        /// </summary>
        [Description("1 = draw, 2 = only test if the shape is hit")]
        Render = 0x00018000u,

        /// <summary>
        /// Pixels: 1 = 8-bit colour, 2 = one bit, 3 = high resolution grey.
        /// </summary>
        [Description("Pixels: 1 = 8-bit colour, 2 = one bit, 3 = high resolution grey")]
        Mode = 0x00060000u,

        /// <summary>
        /// A vertical blank came; write a 1 to clear it.
        /// </summary>
        [Description("A vertical blank came; write a 1 to clear it")]
        VerticalBlank = 1u << 19,

        /// <summary>
        /// Copy whose source crosses the edge: 1 = allowed, 2 = an error.
        /// </summary>
        [Description("Copy whose source crosses the edge: 1 = allowed, 2 = an error")]
        BlitSourceCheck = 0x00300000u,
    }

    /// <summary>
    /// Bits of the three status registers.
    /// </summary>
    [Flags]
    public enum SunCgSixFbcStatusBits : uint
    {
        /// <summary>
        /// The shape is all inside the area.
        /// </summary>
        [Description("The shape is all inside the area")]
        DrawVisible = 1u << 0,

        /// <summary>
        /// The shape crosses the edge of the area.
        /// </summary>
        [Description("The shape crosses the edge of the area")]
        DrawIntersect = 1u << 1,

        /// <summary>
        /// The shape is all outside the area.
        /// </summary>
        [Description("The shape is all outside the area")]
        DrawHidden = 1u << 2,

        /// <summary>
        /// The program must draw the shape itself.
        /// </summary>
        [Description("The program must draw the shape itself")]
        DrawSoftware = 1u << 3,

        /// <summary>
        /// The chip can draw the shape.
        /// </summary>
        [Description("The chip can draw the shape")]
        DrawHardware = 1u << 4,

        /// <summary>
        /// Copy target is all inside the area.
        /// </summary>
        [Description("Copy target is all inside the area")]
        CopyToVisible = 1u << 8,

        /// <summary>
        /// Copy target crosses the edge.
        /// </summary>
        [Description("Copy target crosses the edge")]
        CopyToIntersect = 1u << 9,

        /// <summary>
        /// Copy target is all outside the area.
        /// </summary>
        [Description("Copy target is all outside the area")]
        CopyToHidden = 1u << 10,

        /// <summary>
        /// Copy source is all inside the area.
        /// </summary>
        [Description("Copy source is all inside the area")]
        CopyFromVisible = 1u << 11,

        /// <summary>
        /// Copy source crosses the edge.
        /// </summary>
        [Description("Copy source crosses the edge")]
        CopyFromIntersect = 1u << 12,

        /// <summary>
        /// Copy source is all outside the area.
        /// </summary>
        [Description("Copy source is all outside the area")]
        CopyFromHidden = 1u << 13,

        /// <summary>
        /// The program must copy the rectangle itself.
        /// </summary>
        [Description("The program must copy the rectangle itself")]
        CopySoftware = 1u << 14,

        /// <summary>
        /// The chip can copy the rectangle.
        /// </summary>
        [Description("The chip can copy the rectangle")]
        CopyHardware = 1u << 15,

        /// <summary>
        /// The point is inside the view.
        /// </summary>
        [Description("The point is inside the view")]
        TecVisible = 1u << 16,

        /// <summary>
        /// The shape crosses the edge of the view.
        /// </summary>
        [Description("The shape crosses the edge of the view")]
        TecIntersect = 1u << 17,

        /// <summary>
        /// The shape is outside the view.
        /// </summary>
        [Description("The shape is outside the view")]
        TecHidden = 1u << 18,

        /// <summary>
        /// Something was hit in test mode.
        /// </summary>
        [Description("Something was hit in test mode")]
        Picked = 1u << 20,

        /// <summary>
        /// A sum in the chip got too large.
        /// </summary>
        [Description("A sum in the chip got too large")]
        Overflow = 1u << 21,

        /// <summary>
        /// High resolution grey is set.
        /// </summary>
        [Description("High resolution grey is set")]
        HighResolutionGrey = 1u << 24,

        /// <summary>
        /// The raster operation asks for something the chip cannot do.
        /// </summary>
        [Description("The raster operation asks for something the chip cannot do")]
        UnsupportedAttribute = 1u << 25,

        /// <summary>
        /// The chip is drawing.
        /// </summary>
        [Description("The chip is drawing")]
        Busy = 1u << 28,

        /// <summary>
        /// The registers for points are full.
        /// </summary>
        [Description("The registers for points are full")]
        Full = 1u << 29,

        /// <summary>
        /// The transform chip has an error.
        /// </summary>
        [Description("The transform chip has an error")]
        TecException = 1u << 30,

        /// <summary>
        /// Error in the drawing; in Status a written 1 clears the flags.
        /// </summary>
        [Description("Error in the drawing; in Status a written 1 clears the flags")]
        Exception = 1u << 31,
    }

    /// <summary>
    /// Bits of the RASTEROP register.
    /// </summary>
    [Flags]
    public enum SunCgSixRasterOpBits : uint
    {
        /// <summary>
        /// Operation where both colours have a 0.
        /// </summary>
        [Description("Operation where both colours have a 0")]
        Both0 = 0x0000000Fu,

        /// <summary>
        /// Operation where only the background has a 1.
        /// </summary>
        [Description("Operation where only the background has a 1")]
        Background1 = 0x000000F0u,

        /// <summary>
        /// Operation where only the foreground has a 1.
        /// </summary>
        [Description("Operation where only the foreground has a 1")]
        Foreground1 = 0x00000F00u,

        /// <summary>
        /// Operation where both colours have a 1.
        /// </summary>
        [Description("Operation where both colours have a 1")]
        Both1 = 0x0000F000u,

        /// <summary>
        /// Takes a drawing away again.
        /// </summary>
        [Description("Takes a drawing away again")]
        Unplot = 1u << 16,

        /// <summary>
        /// New and old are added or subtracted as grey values, not joined bit by bit.
        /// </summary>
        [Description("New and old are added or subtracted as grey values, not joined bit by bit")]
        Linear = 1u << 17,

        /// <summary>
        /// Drawing is: 1 = not supported, 2 = supported by the chip.
        /// </summary>
        [Description("Drawing is: 1 = not supported, 2 = supported by the chip")]
        Attributes = 0x00C00000u,

        /// <summary>
        /// Neighbour shapes: 1 = overlap at the edge, 2 = do not.
        /// </summary>
        [Description("Neighbour shapes: 1 = overlap at the edge, 2 = do not")]
        Polygon = 0x03000000u,

        /// <summary>
        /// Pattern: 0 ignore, 1 zeros, 2 ones, 3 the pattern registers.
        /// </summary>
        [Description("Pattern: 0 ignore, 1 zeros, 2 ones, 3 the pattern registers")]
        PatternSelect = 0x0C000000u,

        /// <summary>
        /// Pixel mask: 0 ignore, 1 zeros, 2 ones, 3 the register.
        /// </summary>
        [Description("Pixel mask: 0 ignore, 1 zeros, 2 ones, 3 the register")]
        PixelMaskSelect = 0x30000000u,

        /// <summary>
        /// Plane mask: 0 ignore, 1 zeros, 2 ones, 3 the register.
        /// </summary>
        [Description("Plane mask: 0 ignore, 1 zeros, 2 ones, 3 the register")]
        PlaneMaskSelect = 0xC0000000u,
    }

    /// <summary>
    /// Bits of the PATTALIGN register.
    /// </summary>
    [Flags]
    public enum SunCgSixPatternAlignBits : uint
    {
        /// <summary>
        /// First line of the pattern.
        /// </summary>
        [Description("First line of the pattern")]
        Y = 0x0000000Fu,

        /// <summary>
        /// First column of the pattern.
        /// </summary>
        [Description("First column of the pattern")]
        X = 0x000F0000u,
    }

    /// <summary>
    /// Registers of the transform chip.
    /// </summary>
    public enum SunCgSixTecRegister
    {
        /// <summary>
        /// How a point is turned and moved.
        /// </summary>
        [Description("How a point is turned and moved")]
        [ChipRegisterBits(typeof(SunCgSixMvMatrixBits), Access = RegisterAccess.ReadWrite)]
        MvMatrix = 0x000,

        /// <summary>
        /// Whether the shape lies in the view.
        /// </summary>
        [Description("Whether the shape lies in the view")]
        [ChipRegisterBits(typeof(SunCgSixClipCheckBits), Access = RegisterAccess.ReadWrite)]
        ClipCheck = 0x004,

        /// <summary>
        /// How the result is put on the screen.
        /// </summary>
        [Description("How the result is put on the screen")]
        [ChipRegisterBits(typeof(SunCgSixVdcMatrixBits), Access = RegisterAccess.ReadWrite)]
        VdcMatrix = 0x008,

        /// <summary>
        /// A write multiplies two matrices, elements one apart.
        /// </summary>
        [Description("A write multiplies two matrices, elements one apart")]
        [ChipRegisterBits(typeof(SunCgSixTecCommandBits), Access = RegisterAccess.ReadWrite)]
        Command1 = 0x010,

        /// <summary>
        /// The same, elements two apart.
        /// </summary>
        [Description("The same, elements two apart")]
        [ChipRegisterBits(typeof(SunCgSixTecCommandBits), Access = RegisterAccess.ReadWrite)]
        Command2 = 0x014,

        /// <summary>
        /// The same, elements three apart.
        /// </summary>
        [Description("The same, elements three apart")]
        [ChipRegisterBits(typeof(SunCgSixTecCommandBits), Access = RegisterAccess.ReadWrite)]
        Command3 = 0x018,

        /// <summary>
        /// The same, elements four apart.
        /// </summary>
        [Description("The same, elements four apart")]
        [ChipRegisterBits(typeof(SunCgSixTecCommandBits), Access = RegisterAccess.ReadWrite)]
        Command4 = 0x01C,

        /// <summary>
        /// Matrix element 0, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 0, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data0 = 0x100,

        /// <summary>
        /// Matrix element 1, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 1, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data1 = 0x104,

        /// <summary>
        /// Matrix element 2, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 2, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data2 = 0x108,

        /// <summary>
        /// Matrix element 3, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 3, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data3 = 0x10C,

        /// <summary>
        /// Matrix element 4, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 4, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data4 = 0x110,

        /// <summary>
        /// Matrix element 5, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 5, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data5 = 0x114,

        /// <summary>
        /// Matrix element 6, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 6, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data6 = 0x118,

        /// <summary>
        /// Matrix element 7, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 7, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data7 = 0x11C,

        /// <summary>
        /// Matrix element 8, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 8, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data8 = 0x120,

        /// <summary>
        /// Matrix element 9, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 9, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data9 = 0x124,

        /// <summary>
        /// Matrix element 10, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 10, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data10 = 0x128,

        /// <summary>
        /// Matrix element 11, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 11, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data11 = 0x12C,

        /// <summary>
        /// Matrix element 12, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 12, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data12 = 0x130,

        /// <summary>
        /// Matrix element 13, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 13, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data13 = 0x134,

        /// <summary>
        /// Matrix element 14, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 14, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data14 = 0x138,

        /// <summary>
        /// Matrix element 15, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 15, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data15 = 0x13C,

        /// <summary>
        /// Matrix element 16, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 16, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data16 = 0x140,

        /// <summary>
        /// Matrix element 17, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 17, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data17 = 0x144,

        /// <summary>
        /// Matrix element 18, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 18, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data18 = 0x148,

        /// <summary>
        /// Matrix element 19, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 19, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data19 = 0x14C,

        /// <summary>
        /// Matrix element 20, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 20, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data20 = 0x150,

        /// <summary>
        /// Matrix element 21, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 21, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data21 = 0x154,

        /// <summary>
        /// Matrix element 22, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 22, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data22 = 0x158,

        /// <summary>
        /// Matrix element 23, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 23, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data23 = 0x15C,

        /// <summary>
        /// Matrix element 24, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 24, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data24 = 0x160,

        /// <summary>
        /// Matrix element 25, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 25, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data25 = 0x164,

        /// <summary>
        /// Matrix element 26, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 26, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data26 = 0x168,

        /// <summary>
        /// Matrix element 27, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 27, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data27 = 0x16C,

        /// <summary>
        /// Matrix element 28, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 28, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data28 = 0x170,

        /// <summary>
        /// Matrix element 29, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 29, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data29 = 0x174,

        /// <summary>
        /// Matrix element 30, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 30, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data30 = 0x178,

        /// <summary>
        /// Matrix element 31, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 31, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data31 = 0x17C,

        /// <summary>
        /// Matrix element 32, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 32, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data32 = 0x180,

        /// <summary>
        /// Matrix element 33, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 33, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data33 = 0x184,

        /// <summary>
        /// Matrix element 34, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 34, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data34 = 0x188,

        /// <summary>
        /// Matrix element 35, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 35, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data35 = 0x18C,

        /// <summary>
        /// Matrix element 36, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 36, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data36 = 0x190,

        /// <summary>
        /// Matrix element 37, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 37, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data37 = 0x194,

        /// <summary>
        /// Matrix element 38, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 38, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data38 = 0x198,

        /// <summary>
        /// Matrix element 39, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 39, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data39 = 0x19C,

        /// <summary>
        /// Matrix element 40, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 40, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data40 = 0x1A0,

        /// <summary>
        /// Matrix element 41, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 41, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data41 = 0x1A4,

        /// <summary>
        /// Matrix element 42, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 42, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data42 = 0x1A8,

        /// <summary>
        /// Matrix element 43, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 43, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data43 = 0x1AC,

        /// <summary>
        /// Matrix element 44, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 44, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data44 = 0x1B0,

        /// <summary>
        /// Matrix element 45, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 45, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data45 = 0x1B4,

        /// <summary>
        /// Matrix element 46, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 46, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data46 = 0x1B8,

        /// <summary>
        /// Matrix element 47, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 47, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data47 = 0x1BC,

        /// <summary>
        /// Matrix element 48, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 48, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data48 = 0x1C0,

        /// <summary>
        /// Matrix element 49, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 49, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data49 = 0x1C4,

        /// <summary>
        /// Matrix element 50, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 50, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data50 = 0x1C8,

        /// <summary>
        /// Matrix element 51, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 51, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data51 = 0x1CC,

        /// <summary>
        /// Matrix element 52, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 52, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data52 = 0x1D0,

        /// <summary>
        /// Matrix element 53, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 53, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data53 = 0x1D4,

        /// <summary>
        /// Matrix element 54, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 54, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data54 = 0x1D8,

        /// <summary>
        /// Matrix element 55, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 55, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data55 = 0x1DC,

        /// <summary>
        /// Matrix element 56, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 56, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data56 = 0x1E0,

        /// <summary>
        /// Matrix element 57, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 57, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data57 = 0x1E4,

        /// <summary>
        /// Matrix element 58, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 58, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data58 = 0x1E8,

        /// <summary>
        /// Matrix element 59, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 59, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data59 = 0x1EC,

        /// <summary>
        /// Matrix element 60, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 60, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data60 = 0x1F0,

        /// <summary>
        /// Matrix element 61, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 61, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data61 = 0x1F4,

        /// <summary>
        /// Matrix element 62, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 62, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data62 = 0x1F8,

        /// <summary>
        /// Matrix element 63, in the number form of VdcMatrix.
        /// </summary>
        [Description("Matrix element 63, in the number form of VdcMatrix")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Data63 = 0x1FC,
    }

    /// <summary>
    /// Bits of the MV_MATRIX register.
    /// </summary>
    [Flags]
    public enum SunCgSixMvMatrixBits : uint
    {
        /// <summary>
        /// First element of the matrix.
        /// </summary>
        [Description("First element of the matrix")]
        Pointer = 0x0000003Fu,

        /// <summary>
        /// Number of columns less one.
        /// </summary>
        [Description("Number of columns less one")]
        Columns = 0x00000300u,

        /// <summary>
        /// Rows: 1 = four, 0 = three.
        /// </summary>
        [Description("Rows: 1 = four, 0 = three")]
        FourRows = 1u << 10,

        /// <summary>
        /// Point: 0 = 2D, 1 = 3D, 2 = 2D with W, 3 = 3D with W.
        /// </summary>
        [Description("Point: 0 = 2D, 1 = 3D, 2 = 2D with W, 3 = 3D with W")]
        PointSize = 0x00003000u,

        /// <summary>
        /// The result goes to the drawing chip by itself.
        /// </summary>
        [Description("The result goes to the drawing chip by itself")]
        AutoLoad = 1u << 14,

        /// <summary>
        /// Divides by W, for depth.
        /// </summary>
        [Description("Divides by W, for depth")]
        Divide = 1u << 15,
    }

    /// <summary>
    /// Bits of the CLIPCHECK register.
    /// </summary>
    [Flags]
    public enum SunCgSixClipCheckBits : uint
    {
        /// <summary>
        /// Right edge is checked.
        /// </summary>
        [Description("Right edge is checked")]
        RightOn = 1u << 0,

        /// <summary>
        /// Left edge is checked.
        /// </summary>
        [Description("Left edge is checked")]
        LeftOn = 1u << 1,

        /// <summary>
        /// Last point lies right of the view.
        /// </summary>
        [Description("Last point lies right of the view")]
        RightOf = 1u << 2,

        /// <summary>
        /// Last point lies left of the view.
        /// </summary>
        [Description("Last point lies left of the view")]
        LeftOf = 1u << 3,

        /// <summary>
        /// A point lay right of the view.
        /// </summary>
        [Description("A point lay right of the view")]
        AnyRight = 1u << 4,

        /// <summary>
        /// A point lay between left and right.
        /// </summary>
        [Description("A point lay between left and right")]
        AnyInsideX = 1u << 5,

        /// <summary>
        /// A point lay left of the view.
        /// </summary>
        [Description("A point lay left of the view")]
        AnyLeft = 1u << 6,

        /// <summary>
        /// A point lay behind the eye, left and right.
        /// </summary>
        [Description("A point lay behind the eye, left and right")]
        AnyBehindX = 1u << 7,

        /// <summary>
        /// Top edge is checked.
        /// </summary>
        [Description("Top edge is checked")]
        TopOn = 1u << 8,

        /// <summary>
        /// Bottom edge is checked.
        /// </summary>
        [Description("Bottom edge is checked")]
        BottomOn = 1u << 9,

        /// <summary>
        /// Last point lies above the view.
        /// </summary>
        [Description("Last point lies above the view")]
        Above = 1u << 10,

        /// <summary>
        /// Last point lies below the view.
        /// </summary>
        [Description("Last point lies below the view")]
        Below = 1u << 11,

        /// <summary>
        /// A point lay above the view.
        /// </summary>
        [Description("A point lay above the view")]
        AnyAbove = 1u << 12,

        /// <summary>
        /// A point lay between top and bottom.
        /// </summary>
        [Description("A point lay between top and bottom")]
        AnyInsideY = 1u << 13,

        /// <summary>
        /// A point lay below the view.
        /// </summary>
        [Description("A point lay below the view")]
        AnyBelow = 1u << 14,

        /// <summary>
        /// A point lay behind the eye, top and bottom.
        /// </summary>
        [Description("A point lay behind the eye, top and bottom")]
        AnyBehindY = 1u << 15,

        /// <summary>
        /// Back edge is checked.
        /// </summary>
        [Description("Back edge is checked")]
        BackOn = 1u << 16,

        /// <summary>
        /// Front edge is checked.
        /// </summary>
        [Description("Front edge is checked")]
        FrontOn = 1u << 17,

        /// <summary>
        /// Last point lies behind the back edge.
        /// </summary>
        [Description("Last point lies behind the back edge")]
        BehindBack = 1u << 18,

        /// <summary>
        /// Last point lies before the front edge.
        /// </summary>
        [Description("Last point lies before the front edge")]
        BeforeFront = 1u << 19,

        /// <summary>
        /// A point lay behind the back edge.
        /// </summary>
        [Description("A point lay behind the back edge")]
        AnyBack = 1u << 20,

        /// <summary>
        /// A point lay between front and back.
        /// </summary>
        [Description("A point lay between front and back")]
        AnyInsideZ = 1u << 21,

        /// <summary>
        /// A point lay before the front edge.
        /// </summary>
        [Description("A point lay before the front edge")]
        AnyFront = 1u << 22,

        /// <summary>
        /// A point lay behind the eye, front and back.
        /// </summary>
        [Description("A point lay behind the eye, front and back")]
        AnyBehindZ = 1u << 23,

        /// <summary>
        /// The check is on.
        /// </summary>
        [Description("The check is on")]
        Enable = 1u << 24,

        /// <summary>
        /// The shape is all inside the view.
        /// </summary>
        [Description("The shape is all inside the view")]
        Visible = 1u << 28,

        /// <summary>
        /// The shape crosses the edge of the view.
        /// </summary>
        [Description("The shape crosses the edge of the view")]
        Intersect = 1u << 29,

        /// <summary>
        /// The shape is outside the view.
        /// </summary>
        [Description("The shape is outside the view")]
        Hidden = 1u << 30,

        /// <summary>
        /// An error came up during the check.
        /// </summary>
        [Description("An error came up during the check")]
        Exception = 1u << 31,
    }

    /// <summary>
    /// Bits of the VDC_MATRIX register.
    /// </summary>
    [Flags]
    public enum SunCgSixVdcMatrixBits : uint
    {
        /// <summary>
        /// First element of the matrix.
        /// </summary>
        [Description("First element of the matrix")]
        Pointer = 0x0000003Fu,

        /// <summary>
        /// Z is worked out too.
        /// </summary>
        [Description("Z is worked out too")]
        ThreeD = 1u << 8,

        /// <summary>
        /// This step is done.
        /// </summary>
        [Description("This step is done")]
        Enable = 1u << 12,

        /// <summary>
        /// Number form: 0 whole, 1 fixed point, 2 floating point, 4 and 5 internal.
        /// </summary>
        [Description("Number form: 0 whole, 1 fixed point, 2 floating point, 4 and 5 internal")]
        DataType = 0x0000E000u,
    }

    /// <summary>
    /// Bits of the COMMAND registers.
    /// </summary>
    [Flags]
    public enum SunCgSixTecCommandBits : uint
    {
        /// <summary>
        /// First element of the result.
        /// </summary>
        [Description("First element of the result")]
        Result = 0x0000003Fu,

        /// <summary>
        /// First element of the second matrix.
        /// </summary>
        [Description("First element of the second matrix")]
        PointerB = 0x00003F00u,

        /// <summary>
        /// First element of the first matrix.
        /// </summary>
        [Description("First element of the first matrix")]
        PointerA = 0x003F0000u,

        /// <summary>
        /// Element 4,4 is taken as minus one.
        /// </summary>
        [Description("Element 4,4 is taken as minus one")]
        Negative4 = 1u << 24,

        /// <summary>
        /// Element 3,3 is taken as minus one.
        /// </summary>
        [Description("Element 3,3 is taken as minus one")]
        Negative3 = 1u << 25,

        /// <summary>
        /// Element 2,2 is taken as minus one.
        /// </summary>
        [Description("Element 2,2 is taken as minus one")]
        Negative2 = 1u << 26,

        /// <summary>
        /// Element 1,1 is taken as minus one.
        /// </summary>
        [Description("Element 1,1 is taken as minus one")]
        Negative1 = 1u << 27,

        /// <summary>
        /// Size n less one.
        /// </summary>
        [Description("Size n less one")]
        ColumnsN = 0x30000000u,

        /// <summary>
        /// Size m less one.
        /// </summary>
        [Description("Size m less one")]
        RowsM = 0xC0000000u,
    }
}

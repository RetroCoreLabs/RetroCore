//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The tables of what each variant can do are from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/video/mc6845.cpp
//   license:BSD-3-Clause, copyright-holders:Wilbert Pol, Nigel Barnes
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.Video.MC6845
{
    /// <summary>
    /// The 18 internal registers (R0-R17) of the MC6845 CRT controller, selected
    /// through the address register and accessed through the data register.
    /// </summary>
    /// <remarks>
    /// The MC6845 is an indexed-register-file device: software first writes the
    /// register number to the address register (even bus offset, A0 = 0) and then
    /// reads or writes that register through the data register (odd offset, A0 = 1).
    ///
    /// Register access rules (datasheet + MAME mc6845.c):
    ///  - R0-R11 are write-only — reading them returns 0.
    ///  - R12-R15 are read/write on the original MC6845 / MC6845-1; on the 6545
    ///    and HD6845 the start-address pair (R12/R13) may read back as 0.
    ///  - R16/R17 are the read-only light-pen capture; reading R16 or R17 clears
    ///    the light-pen-latched status.
    ///
    /// 6845 register reference: http://www.tinyvga.com/6845
    /// Variant differences: http://www.6502.org/users/andre/hwinfo/crtc/diffs.html
    /// </remarks>
    public enum CrtcRegister
    {
        /// <summary>R0 — Horizontal Total. Total character times per scanline minus one (display + blanking + sync).</summary>
        [Description("Length of a line, in characters, minus 1")]
        HorizontalTotal = 0x00,

        /// <summary>R1 — Horizontal Displayed. Number of displayed character times per scanline.</summary>
        [Description("Characters shown on a line")]
        HorizontalDisplayed = 0x01,

        /// <summary>R2 — Horizontal Sync Position. Character position at which HSYNC asserts.</summary>
        [Description("Character at which the horizontal sync begins")]
        HorizontalSyncPosition = 0x02,

        /// <summary>R3 — Sync Widths. Low nibble = HSYNC width in chars; high nibble = VSYNC width in scanlines (on chips that support a programmable VSYNC width).</summary>
        [Description("Widths of the sync pulses")]
        [ChipRegisterBits(typeof(CrtcSyncBits))]
        SyncWidths = 0x03,

        /// <summary>R4 — Vertical Total. Total character rows per frame minus one (7-bit).</summary>
        [Description("Height of the picture, in rows, minus 1")]
        VerticalTotal = 0x04,

        /// <summary>R5 — Vertical Total Adjust. Extra scanlines added after the last full character row to fine-tune the frame rate (5-bit).</summary>
        [Description("Extra lines after the last row")]
        VerticalTotalAdjust = 0x05,

        /// <summary>R6 — Vertical Displayed. Number of displayed character rows per frame (7-bit).</summary>
        [Description("Rows shown")]
        VerticalDisplayed = 0x06,

        /// <summary>R7 — Vertical Sync Position. Character row at which VSYNC asserts (7-bit).</summary>
        [Description("Row at which the vertical sync begins")]
        VerticalSyncPosition = 0x07,

        /// <summary>R8 — Interlace and Skew / Mode Control.</summary>
        [Description("Interlace, and on some parts delays")]
        [ChipRegisterBits(typeof(CrtcInterlaceBits))]
        InterlaceMode = 0x08,

        /// <summary>R9 — Maximum Raster Address. Scanlines per character row minus one (5-bit).</summary>
        [Description("Lines in a row, minus 1")]
        MaxRasterAddress = 0x09,

        /// <summary>R10 — Cursor Start Raster. Bits 0-4 = first cursor scanline; bits 5-6 = blink mode (00 solid, 01 off, 10 fast blink, 11 slow blink).</summary>
        [Description("Cursor: first line, and how it blinks")]
        [ChipRegisterBits(typeof(CrtcCursorBits))]
        CursorStart = 0x0A,

        /// <summary>R11 — Cursor End Raster. Last cursor scanline (5-bit).</summary>
        [Description("Cursor: last line")]
        CursorEnd = 0x0B,

        /// <summary>R12 — Display Start Address (high). Top 6 bits of the 14-bit display start address.</summary>
        [Description("Start of the screen in memory, high 6 bits")]
        DisplayStartAddressHigh = 0x0C,

        /// <summary>R13 — Display Start Address (low). Low 8 bits of the 14-bit display start address.</summary>
        [Description("Start of the screen in memory, low byte")]
        DisplayStartAddressLow = 0x0D,

        /// <summary>R14 — Cursor Address (high). Top 6 bits of the 14-bit cursor address.</summary>
        [Description("Cursor address, high 6 bits")]
        CursorAddressHigh = 0x0E,

        /// <summary>R15 — Cursor Address (low). Low 8 bits of the 14-bit cursor address.</summary>
        [Description("Cursor address, low byte")]
        CursorAddressLow = 0x0F,

        /// <summary>R16 — Light Pen (high). Read-only captured top 6 bits; reading clears the light-pen-latched flag.</summary>
        [Description("Light pen address, high 6 bits")]
        LightPenHigh = 0x10,

        /// <summary>R17 — Light Pen (low). Read-only captured low 8 bits; reading clears the light-pen-latched flag.</summary>
        [Description("Light pen address, low byte")]
        LightPenLow = 0x11
    }

    /// <summary>
    /// The pin-compatible members of the 6845 CRTC family. They differ only in a
    /// handful of corner-case behaviours (start-address read-back, programmable
    /// VSYNC width, and which status-register bits exist on the 6545 variants).
    /// </summary>
    /// <remarks>
    /// Source for the capability differences:
    /// http://www.6502.org/users/andre/hwinfo/crtc/diffs.html (mirrored in the
    /// MAME mc6845.c capability tables this port follows).
    ///
    /// The BBC Micro fitted a Hitachi HD6845 or a Synertek SY6845A; either maps to
    /// <see cref="HD6845"/> for our purposes (no status register, programmable
    /// VSYNC width supported).
    /// </remarks>
    public enum CrtcVariant
    {
        /// <summary>Original Motorola MC6845. Fixed 16-line VSYNC width; start address reads back.</summary>
        MC6845 = 0,

        /// <summary>Motorola MC6845-1. Adds programmable VSYNC width; start address reads back.</summary>
        MC6845_1,

        /// <summary>MOS Technology 6545-1. Status register bits D5/D6; no start-address read-back.</summary>
        C6545_1,

        /// <summary>Rockwell / Synertek R6545-1. Status register D5/D6/D7; transparent update mode.</summary>
        R6545_1,

        /// <summary>Hitachi HD46505 (H46505). Fixed VSYNC width; no status register, no start-address read-back.</summary>
        H46505,

        /// <summary>Hitachi HD6845 (used on the BBC Micro). Programmable VSYNC width; no status register.</summary>
        HD6845,

        /// <summary>Synertek SY6545-1. Status register D5/D6/D7; transparent update mode.</summary>
        SY6545_1
    }
}

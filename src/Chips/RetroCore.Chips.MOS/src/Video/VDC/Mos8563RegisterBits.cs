//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VDC
{
    /// <summary>
    /// The two addresses of the 8563: the internal registers are reached through them.
    /// </summary>
    /// <remarks>
    /// Register reference for the VDC 8563/8568, oxyron.de (G. Bauer).
    /// </remarks>
    public enum VdcPort
    {
        /// <summary>
        /// Read: status. Write: number of the internal register to use.
        /// </summary>
        [Description("Read: status. Write: number of the internal register to use")]
        [ChipRegisterBits(typeof(VdcStatusBits), Access = RegisterAccess.ReadOnly)]
        StatusOrAddress = 0x00,

        /// <summary>
        /// The internal register that was picked. Reading or writing register 31 also moves the update address on.
        /// </summary>
        [Description("The internal register that was picked. Reading or writing register 31 also moves the update address on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x01,
    }

    /// <summary>
    /// Bits of the status register.
    /// </summary>
    [Flags]
    public enum VdcStatusBits : byte
    {
        /// <summary>
        /// Version of the chip.
        /// </summary>
        [Description("Version of the chip")]
        Version = 0x07,

        /// <summary>
        /// The beam is above or below the picture.
        /// </summary>
        [Description("The beam is above or below the picture")]
        VerticalBlank = 1 << 5,

        /// <summary>
        /// The light pen position is new; cleared by reading register 16 or 17.
        /// </summary>
        [Description("The light pen position is new; cleared by reading register 16 or 17")]
        LightPen = 1 << 6,

        /// <summary>
        /// Ready for the next access.
        /// </summary>
        [Description("Ready for the next access")]
        Ready = 1 << 7,
    }

    /// <summary>
    /// Fields of register 3.
    /// </summary>
    [Flags]
    public enum VdcSyncWidthBits : byte
    {
        /// <summary>
        /// Width of the horizontal sync, in characters, plus 1.
        /// </summary>
        [Description("Width of the horizontal sync, in characters, plus 1")]
        HorizontalSync = 0x0F,

        /// <summary>
        /// Height of the vertical sync, in lines.
        /// </summary>
        [Description("Height of the vertical sync, in lines")]
        VerticalSync = 0xF0,
    }

    /// <summary>
    /// A register of five bits.
    /// </summary>
    [Flags]
    public enum VdcFiveBits : byte
    {
        /// <summary>
        /// The number; the other bits read 1.
        /// </summary>
        [Description("The number; the other bits read 1")]
        Value = 0x1F,
    }

    /// <summary>
    /// A register of four bits.
    /// </summary>
    [Flags]
    public enum VdcFourBits : byte
    {
        /// <summary>
        /// The number; the other bits read 1.
        /// </summary>
        [Description("The number; the other bits read 1")]
        Value = 0x0F,
    }

    /// <summary>
    /// Fields of register 8.
    /// </summary>
    [Flags]
    public enum VdcInterlaceBits : byte
    {
        /// <summary>
        /// Interlace mode.
        /// </summary>
        [Description("Interlace mode")]
        Interlace = 0x03,
    }

    /// <summary>
    /// Fields of register 10.
    /// </summary>
    [Flags]
    public enum VdcCursorBits : byte
    {
        /// <summary>
        /// First line of the cursor.
        /// </summary>
        [Description("First line of the cursor")]
        FirstLine = 0x1F,

        /// <summary>
        /// Cursor: 0 steady, 1 off, 2 fast blink, 3 slow blink.
        /// </summary>
        [Description("Cursor: 0 steady, 1 off, 2 fast blink, 3 slow blink")]
        Mode = 0x60,
    }

    /// <summary>
    /// Fields of register 22.
    /// </summary>
    [Flags]
    public enum VdcCharacterWidthBits : byte
    {
        /// <summary>
        /// Dots of a character that are shown.
        /// </summary>
        [Description("Dots of a character that are shown")]
        Shown = 0x0F,

        /// <summary>
        /// Width with the gap, minus 1.
        /// </summary>
        [Description("Width with the gap, minus 1")]
        Total = 0xF0,
    }

    /// <summary>
    /// Fields of register 24.
    /// </summary>
    [Flags]
    public enum VdcVerticalScrollBits : byte
    {
        /// <summary>
        /// Vertical scroll in lines.
        /// </summary>
        [Description("Vertical scroll in lines")]
        Scroll = 0x1F,

        /// <summary>
        /// Speed at which characters blink: 1 = slow.
        /// </summary>
        [Description("Speed at which characters blink: 1 = slow")]
        SlowBlink = 1 << 5,

        /// <summary>
        /// Whole screen reversed.
        /// </summary>
        [Description("Whole screen reversed")]
        Reverse = 1 << 6,

        /// <summary>
        /// Register 30 starts: 1 = a copy, 0 = a fill.
        /// </summary>
        [Description("Register 30 starts: 1 = a copy, 0 = a fill")]
        Copy = 1 << 7,
    }

    /// <summary>
    /// Fields of register 25.
    /// </summary>
    [Flags]
    public enum VdcHorizontalScrollBits : byte
    {
        /// <summary>
        /// Horizontal scroll in dots.
        /// </summary>
        [Description("Horizontal scroll in dots")]
        Scroll = 0x0F,

        /// <summary>
        /// Dots of double width (40 columns).
        /// </summary>
        [Description("Dots of double width (40 columns)")]
        DoubleWidth = 1 << 4,

        /// <summary>
        /// The gap between characters is filled.
        /// </summary>
        [Description("The gap between characters is filled")]
        FillGap = 1 << 5,

        /// <summary>
        /// Attributes are used.
        /// </summary>
        [Description("Attributes are used")]
        Attributes = 1 << 6,

        /// <summary>
        /// Bitmap mode (0 = text).
        /// </summary>
        [Description("Bitmap mode (0 = text)")]
        Bitmap = 1 << 7,
    }

    /// <summary>
    /// Fields of register 26.
    /// </summary>
    [Flags]
    public enum VdcColorBits : byte
    {
        /// <summary>
        /// Background colour, 0 to 15.
        /// </summary>
        [Description("Background colour, 0 to 15")]
        Background = 0x0F,

        /// <summary>
        /// Foreground colour when attributes are off.
        /// </summary>
        [Description("Foreground colour when attributes are off")]
        Foreground = 0xF0,
    }

    /// <summary>
    /// Fields of register 28.
    /// </summary>
    [Flags]
    public enum VdcCharacterBaseBits : byte
    {
        /// <summary>
        /// Kind of memory chips: 1 = 64 KB, 0 = 16 KB.
        /// </summary>
        [Description("Kind of memory chips: 1 = 64 KB, 0 = 16 KB")]
        LargeRam = 1 << 4,

        /// <summary>
        /// Character set address, bits 15 to 13.
        /// </summary>
        [Description("Character set address, bits 15 to 13")]
        Base = 0xE0,
    }
}

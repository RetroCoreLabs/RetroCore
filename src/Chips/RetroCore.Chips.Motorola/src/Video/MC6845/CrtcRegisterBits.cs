//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.Video.MC6845
{
    /// <summary>
    /// The two addresses of the MC6845: the internal registers are reached through them.
    /// </summary>
    /// <remarks>
    /// Motorola MC6845 data sheet, table 1.
    /// </remarks>
    public enum CrtcPort
    {
        /// <summary>
        /// Write: number of the register to use. Read: status, on the parts that have one.
        /// </summary>
        [Description("Write: number of the register to use. Read: status, on the parts that have one")]
        [ChipRegisterBits(typeof(CrtcStatusBits), Access = RegisterAccess.ReadOnly)]
        AddressOrStatus = 0x00,

        /// <summary>
        /// The register that was picked; many of them cannot be read. Reading 16 or 17 clears the light pen flag.
        /// </summary>
        [Description("The register that was picked; many of them cannot be read. Reading 16 or 17 clears the light pen flag")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x01,
    }

    /// <summary>
    /// Status, on parts of the 6545 kind; the plain 6845 has none and gives 0.
    /// </summary>
    [Flags]
    public enum CrtcStatusBits : byte
    {
        /// <summary>
        /// The beam is above or below the picture.
        /// </summary>
        [Description("The beam is above or below the picture")]
        VerticalBlank = 1 << 5,

        /// <summary>
        /// The light pen has been seen.
        /// </summary>
        [Description("The light pen has been seen")]
        LightPen = 1 << 6,

        /// <summary>
        /// Ready for the next access.
        /// </summary>
        [Description("Ready for the next access")]
        Ready = 1 << 7,
    }

    /// <summary>
    /// R3.
    /// </summary>
    [Flags]
    public enum CrtcSyncBits : byte
    {
        /// <summary>
        /// Width of the horizontal sync, in characters.
        /// </summary>
        [Description("Width of the horizontal sync, in characters")]
        Horizontal = 0x0F,

        /// <summary>
        /// Height of the vertical sync, in lines; only on some parts.
        /// </summary>
        [Description("Height of the vertical sync, in lines; only on some parts")]
        Vertical = 0xF0,
    }

    /// <summary>
    /// R8.
    /// </summary>
    [Flags]
    public enum CrtcInterlaceBits : byte
    {
        /// <summary>
        /// 0 and 2 = none, 1 = sync only, 3 = sync and picture.
        /// </summary>
        [Description("0 and 2 = none, 1 = sync only, 3 = sync and picture")]
        Interlace = 0x03,

        /// <summary>
        /// Delay of the picture, in characters; only on some parts.
        /// </summary>
        [Description("Delay of the picture, in characters; only on some parts")]
        DisplayDelay = 0x30,

        /// <summary>
        /// Delay of the cursor, in characters; only on some parts.
        /// </summary>
        [Description("Delay of the cursor, in characters; only on some parts")]
        CursorDelay = 0xC0,
    }

    /// <summary>
    /// R10.
    /// </summary>
    [Flags]
    public enum CrtcCursorBits : byte
    {
        /// <summary>
        /// First line of the cursor.
        /// </summary>
        [Description("First line of the cursor")]
        FirstLine = 0x1F,

        /// <summary>
        /// 0 = steady, 1 = off, 2 = fast blink, 3 = slow blink.
        /// </summary>
        [Description("0 = steady, 1 = off, 2 = fast blink, 3 = slow blink")]
        Blink = 0x60,
    }
}

//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Tiki100.Video
{
    /// <summary>
    /// What the video logic of the Tiki-100 holds. A program cannot read it.
    /// </summary>
    /// <remarks>
    /// The sources named in TikiDisplay and TikiEnums.
    /// </remarks>
    public enum TikiDisplayRegister
    {
        /// <summary>
        /// Resolution, and writes to the palette. Write only; shows the value last written.
        /// </summary>
        [Description("Resolution, and writes to the palette. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(TikiModeFields))]
        Mode = 0x00,

        /// <summary>
        /// The colour that goes into the palette. Write only; shows the value last written.
        /// </summary>
        [Description("The colour that goes into the palette. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(TikiColorFields))]
        Palette = 0x01,

        /// <summary>
        /// Vertical scroll, in lines. Write only; shows the value last written.
        /// </summary>
        [Description("Vertical scroll, in lines. Write only; shows the value last written")]
        Scroll = 0x02,

        /// <summary>
        /// Colour 0, as written.
        /// </summary>
        [Description("Colour 0, as written")]
        Color0 = 0x10,

        /// <summary>
        /// Colour 1, as written.
        /// </summary>
        [Description("Colour 1, as written")]
        Color1 = 0x11,

        /// <summary>
        /// Colour 2, as written.
        /// </summary>
        [Description("Colour 2, as written")]
        Color2 = 0x12,

        /// <summary>
        /// Colour 3, as written.
        /// </summary>
        [Description("Colour 3, as written")]
        Color3 = 0x13,

        /// <summary>
        /// Colour 4, as written.
        /// </summary>
        [Description("Colour 4, as written")]
        Color4 = 0x14,

        /// <summary>
        /// Colour 5, as written.
        /// </summary>
        [Description("Colour 5, as written")]
        Color5 = 0x15,

        /// <summary>
        /// Colour 6, as written.
        /// </summary>
        [Description("Colour 6, as written")]
        Color6 = 0x16,

        /// <summary>
        /// Colour 7, as written.
        /// </summary>
        [Description("Colour 7, as written")]
        Color7 = 0x17,

        /// <summary>
        /// Colour 8, as written.
        /// </summary>
        [Description("Colour 8, as written")]
        Color8 = 0x18,

        /// <summary>
        /// Colour 9, as written.
        /// </summary>
        [Description("Colour 9, as written")]
        Color9 = 0x19,

        /// <summary>
        /// Colour 10, as written.
        /// </summary>
        [Description("Colour 10, as written")]
        Color10 = 0x1A,

        /// <summary>
        /// Colour 11, as written.
        /// </summary>
        [Description("Colour 11, as written")]
        Color11 = 0x1B,

        /// <summary>
        /// Colour 12, as written.
        /// </summary>
        [Description("Colour 12, as written")]
        Color12 = 0x1C,

        /// <summary>
        /// Colour 13, as written.
        /// </summary>
        [Description("Colour 13, as written")]
        Color13 = 0x1D,

        /// <summary>
        /// Colour 14, as written.
        /// </summary>
        [Description("Colour 14, as written")]
        Color14 = 0x1E,

        /// <summary>
        /// Colour 15, as written.
        /// </summary>
        [Description("Colour 15, as written")]
        Color15 = 0x1F,
    }

    /// <summary>
    /// Mode register.
    /// </summary>
    [Flags]
    public enum TikiModeFields : byte
    {
        /// <summary>
        /// Palette entry to set.
        /// </summary>
        [Description("Palette entry to set")]
        Slot = 0x0F,

        /// <summary>
        /// 0 = no change, 1 = 1024 dots in 2 colours, 2 = 512 in 4, 3 = 256 in 16.
        /// </summary>
        [Description("0 = no change, 1 = 1024 dots in 2 colours, 2 = 512 in 4, 3 = 256 in 16")]
        Resolution = 0x30,

        /// <summary>
        /// The colour goes into the palette.
        /// </summary>
        [Description("The colour goes into the palette")]
        PaletteWrite = 1 << 7,
    }

    /// <summary>
    /// A colour; each part is turned round.
    /// </summary>
    [Flags]
    public enum TikiColorFields : byte
    {
        /// <summary>
        /// Blue: 3 = none.
        /// </summary>
        [Description("Blue: 3 = none")]
        Blue = 0x03,

        /// <summary>
        /// Green: 7 = none.
        /// </summary>
        [Description("Green: 7 = none")]
        Green = 0x1C,

        /// <summary>
        /// Red: 7 = none.
        /// </summary>
        [Description("Red: 7 = none")]
        Red = 0xE0,
    }

    /// <summary>
    /// System register, port $1C.
    /// </summary>
    [Flags]
    public enum TikiSystemFields : byte
    {
        /// <summary>
        /// Floppy drive 0.
        /// </summary>
        [Description("Floppy drive 0")]
        Drive0 = 1 << 0,

        /// <summary>
        /// Floppy drive 1.
        /// </summary>
        [Description("Floppy drive 1")]
        Drive1 = 1 << 1,

        /// <summary>
        /// What is seen in memory.
        /// </summary>
        [Description("What is seen in memory")]
        Paging = 0x0C,

        /// <summary>
        /// Single density floppy.
        /// </summary>
        [Description("Single density floppy")]
        SingleDensity = 1 << 4,

        /// <summary>
        /// Grafikk lamp: 0 = lit.
        /// </summary>
        [Description("Grafikk lamp: 0 = lit")]
        GraphicsLampOff = 1 << 5,

        /// <summary>
        /// Floppy motor.
        /// </summary>
        [Description("Floppy motor")]
        Motor = 1 << 6,

        /// <summary>
        /// Lock lamp: 0 = lit.
        /// </summary>
        [Description("Lock lamp: 0 = lit")]
        LockLampOff = 1 << 7,
    }
}

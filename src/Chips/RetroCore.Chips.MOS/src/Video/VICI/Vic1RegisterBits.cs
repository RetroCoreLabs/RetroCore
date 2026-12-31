//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// Fields of $9000.
    /// </summary>
    [Flags]
    public enum Vic1OriginXBits : byte
    {
        /// <summary>
        /// Left edge of the picture, in steps of four dots.
        /// </summary>
        [Description("Left edge of the picture, in steps of four dots")]
        OriginX = 0x7F,

        /// <summary>
        /// Interlaced picture (6560 only).
        /// </summary>
        [Description("Interlaced picture (6560 only)")]
        Interlace = 1 << 7,
    }

    /// <summary>
    /// Fields of $9002.
    /// </summary>
    [Flags]
    public enum Vic1ColumnsBits : byte
    {
        /// <summary>
        /// Number of columns.
        /// </summary>
        [Description("Number of columns")]
        Columns = 0x7F,

        /// <summary>
        /// Bit 9 of the screen address.
        /// </summary>
        [Description("Bit 9 of the screen address")]
        ScreenA9 = 1 << 7,
    }

    /// <summary>
    /// Fields of $9003.
    /// </summary>
    [Flags]
    public enum Vic1RowsBits : byte
    {
        /// <summary>
        /// Characters of 16 lines (0 = 8 lines).
        /// </summary>
        [Description("Characters of 16 lines (0 = 8 lines)")]
        TallCharacters = 1 << 0,

        /// <summary>
        /// Number of rows.
        /// </summary>
        [Description("Number of rows")]
        Rows = 0x7E,

        /// <summary>
        /// Bit 0 of the raster line.
        /// </summary>
        [Description("Bit 0 of the raster line")]
        Raster0 = 1 << 7,
    }

    /// <summary>
    /// Fields of $9005.
    /// </summary>
    [Flags]
    public enum Vic1MemoryBits : byte
    {
        /// <summary>
        /// Character set address, bits 13 to 10.
        /// </summary>
        [Description("Character set address, bits 13 to 10")]
        CharacterBase = 0x0F,

        /// <summary>
        /// Screen address, bits 13 to 10.
        /// </summary>
        [Description("Screen address, bits 13 to 10")]
        ScreenBase = 0xF0,
    }

    /// <summary>
    /// Fields of a sound register.
    /// </summary>
    [Flags]
    public enum Vic1SoundBits : byte
    {
        /// <summary>
        /// Pitch: a higher number is a higher tone.
        /// </summary>
        [Description("Pitch: a higher number is a higher tone")]
        Frequency = 0x7F,

        /// <summary>
        /// The voice sounds.
        /// </summary>
        [Description("The voice sounds")]
        On = 1 << 7,
    }

    /// <summary>
    /// Fields of $900E.
    /// </summary>
    [Flags]
    public enum Vic1VolumeBits : byte
    {
        /// <summary>
        /// Volume, 0 to 15.
        /// </summary>
        [Description("Volume, 0 to 15")]
        Volume = 0x0F,

        /// <summary>
        /// Auxiliary colour of multicolour characters.
        /// </summary>
        [Description("Auxiliary colour of multicolour characters")]
        AuxiliaryColor = 0xF0,
    }

    /// <summary>
    /// Fields of $900F.
    /// </summary>
    [Flags]
    public enum Vic1ColorBits : byte
    {
        /// <summary>
        /// Border colour.
        /// </summary>
        [Description("Border colour")]
        Border = 0x07,

        /// <summary>
        /// 1 = normal, 0 = foreground and background change places.
        /// </summary>
        [Description("1 = normal, 0 = foreground and background change places")]
        Normal = 1 << 3,

        /// <summary>
        /// Background colour.
        /// </summary>
        [Description("Background colour")]
        Background = 0xF0,
    }
}

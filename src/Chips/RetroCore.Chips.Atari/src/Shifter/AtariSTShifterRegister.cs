//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Atari.Shifter
{
    /// <summary>
    /// The registers of the Atari ST video, as offsets from $FF8200. The colours are words, high byte first.
    /// </summary>
    /// <remarks>
    /// J. Boulton, The Atari ST Internals, hardware register listing, $FF8201 to $FF8260.
    /// </remarks>
    public enum AtariSTShifterRegister
    {
        /// <summary>
        /// Start of the screen in memory, bits 21 to 16.
        /// </summary>
        [Description("Start of the screen in memory, bits 21 to 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BaseHigh = 0x01,

        /// <summary>
        /// Start of the screen in memory, bits 15 to 8.
        /// </summary>
        [Description("Start of the screen in memory, bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BaseMid = 0x03,

        /// <summary>
        /// Address the picture is read from now, bits 21 to 16.
        /// </summary>
        [Description("Address the picture is read from now, bits 21 to 16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CounterHigh = 0x05,

        /// <summary>
        /// Address the picture is read from now, bits 15 to 8.
        /// </summary>
        [Description("Address the picture is read from now, bits 15 to 8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CounterMid = 0x07,

        /// <summary>
        /// Address the picture is read from now, bits 7 to 0.
        /// </summary>
        [Description("Address the picture is read from now, bits 7 to 0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        CounterLow = 0x09,

        /// <summary>
        /// Picture rate and where the sync comes from.
        /// </summary>
        [Description("Picture rate and where the sync comes from")]
        [ChipRegisterBits(typeof(ShifterSyncBits), Access = RegisterAccess.ReadWrite)]
        SyncMode = 0x0A,

        /// <summary>
        /// Colour 0 (background and border).
        /// </summary>
        [Description("Colour 0 (background and border)")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color0 = 0x40,

        /// <summary>
        /// Colour 1 of the palette of 16.
        /// </summary>
        [Description("Colour 1 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color1 = 0x42,

        /// <summary>
        /// Colour 2 of the palette of 16.
        /// </summary>
        [Description("Colour 2 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color2 = 0x44,

        /// <summary>
        /// Colour 3 of the palette of 16.
        /// </summary>
        [Description("Colour 3 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color3 = 0x46,

        /// <summary>
        /// Colour 4 of the palette of 16.
        /// </summary>
        [Description("Colour 4 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color4 = 0x48,

        /// <summary>
        /// Colour 5 of the palette of 16.
        /// </summary>
        [Description("Colour 5 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color5 = 0x4A,

        /// <summary>
        /// Colour 6 of the palette of 16.
        /// </summary>
        [Description("Colour 6 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color6 = 0x4C,

        /// <summary>
        /// Colour 7 of the palette of 16.
        /// </summary>
        [Description("Colour 7 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color7 = 0x4E,

        /// <summary>
        /// Colour 8 of the palette of 16.
        /// </summary>
        [Description("Colour 8 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color8 = 0x50,

        /// <summary>
        /// Colour 9 of the palette of 16.
        /// </summary>
        [Description("Colour 9 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color9 = 0x52,

        /// <summary>
        /// Colour 10 of the palette of 16.
        /// </summary>
        [Description("Colour 10 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color10 = 0x54,

        /// <summary>
        /// Colour 11 of the palette of 16.
        /// </summary>
        [Description("Colour 11 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color11 = 0x56,

        /// <summary>
        /// Colour 12 of the palette of 16.
        /// </summary>
        [Description("Colour 12 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color12 = 0x58,

        /// <summary>
        /// Colour 13 of the palette of 16.
        /// </summary>
        [Description("Colour 13 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color13 = 0x5A,

        /// <summary>
        /// Colour 14 of the palette of 16.
        /// </summary>
        [Description("Colour 14 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color14 = 0x5C,

        /// <summary>
        /// Colour 15 of the palette of 16.
        /// </summary>
        [Description("Colour 15 of the palette of 16")]
        [ChipRegisterBits(typeof(ShifterColorBits), Access = RegisterAccess.ReadWrite)]
        [ChipRegisterWidth(2)]
        Color15 = 0x5E,

        /// <summary>
        /// Screen resolution.
        /// </summary>
        [Description("Screen resolution")]
        [ChipRegisterBits(typeof(ShifterResolutionBits), Access = RegisterAccess.ReadWrite)]
        Resolution = 0x60,
    }

    /// <summary>
    /// $FF820A.
    /// </summary>
    [Flags]
    public enum ShifterSyncBits : byte
    {
        /// <summary>
        /// Sync comes from outside.
        /// </summary>
        [Description("Sync comes from outside")]
        ExternalSync = 1 << 0,

        /// <summary>
        /// 50 pictures a second (0 = 60).
        /// </summary>
        [Description("50 pictures a second (0 = 60)")]
        Hz50 = 1 << 1,
    }

    /// <summary>
    /// A colour of the ST: three bits for each part.
    /// </summary>
    [Flags]
    public enum ShifterColorBits : ushort
    {
        /// <summary>
        /// Blue, 0 to 7.
        /// </summary>
        [Description("Blue, 0 to 7")]
        Blue = 0x0007,

        /// <summary>
        /// Green, 0 to 7.
        /// </summary>
        [Description("Green, 0 to 7")]
        Green = 0x0070,

        /// <summary>
        /// Red, 0 to 7.
        /// </summary>
        [Description("Red, 0 to 7")]
        Red = 0x0700,
    }

    /// <summary>
    /// $FF8260.
    /// </summary>
    [Flags]
    public enum ShifterResolutionBits : byte
    {
        /// <summary>
        /// 0 = 320x200 in 16 colours, 1 = 640x200 in 4 colours, 2 = 640x400 in black and white.
        /// </summary>
        [Description("0 = 320x200 in 16 colours, 1 = 640x200 in 4 colours, 2 = 640x400 in black and white")]
        Mode = 0x03,
    }
}

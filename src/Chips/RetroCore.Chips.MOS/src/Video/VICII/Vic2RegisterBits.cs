//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Fields of the memory pointer register, $D018.
    /// </summary>
    [Flags]
    public enum VicMemoryPointerBits : byte
    {
        /// <summary>
        /// Character set, in steps of 2 KB; in bitmap mode only the top bit counts, 8 KB.
        /// </summary>
        [Description("Character set, in steps of 2 KB; in bitmap mode only the top bit counts, 8 KB")]
        CharacterBase = 0x0E,

        /// <summary>
        /// Screen memory, in steps of 1 KB.
        /// </summary>
        [Description("Screen memory, in steps of 1 KB")]
        ScreenBase = 0xF0,
    }

    /// <summary>
    /// Bits of the interrupt enable register, $D01A.
    /// </summary>
    [Flags]
    public enum InterruptEnableBits : byte
    {
        /// <summary>
        /// Interrupt at the raster line that is set.
        /// </summary>
        [Description("Interrupt at the raster line that is set")]
        ERST = 1 << 0,

        /// <summary>
        /// Interrupt when a sprite touches the foreground.
        /// </summary>
        [Description("Interrupt when a sprite touches the foreground")]
        EMBC = 1 << 1,

        /// <summary>
        /// Interrupt when two sprites touch.
        /// </summary>
        [Description("Interrupt when two sprites touch")]
        EMMC = 1 << 2,

        /// <summary>
        /// Interrupt from the light pen.
        /// </summary>
        [Description("Interrupt from the light pen")]
        ELP = 1 << 3,
    }

    /// <summary>
    /// One bit for each sprite.
    /// </summary>
    [Flags]
    public enum SpriteNumberBits : byte
    {
        /// <summary>
        /// Sprite 0.
        /// </summary>
        [Description("Sprite 0")]
        Sprite0 = 1 << 0,

        /// <summary>
        /// Sprite 1.
        /// </summary>
        [Description("Sprite 1")]
        Sprite1 = 1 << 1,

        /// <summary>
        /// Sprite 2.
        /// </summary>
        [Description("Sprite 2")]
        Sprite2 = 1 << 2,

        /// <summary>
        /// Sprite 3.
        /// </summary>
        [Description("Sprite 3")]
        Sprite3 = 1 << 3,

        /// <summary>
        /// Sprite 4.
        /// </summary>
        [Description("Sprite 4")]
        Sprite4 = 1 << 4,

        /// <summary>
        /// Sprite 5.
        /// </summary>
        [Description("Sprite 5")]
        Sprite5 = 1 << 5,

        /// <summary>
        /// Sprite 6.
        /// </summary>
        [Description("Sprite 6")]
        Sprite6 = 1 << 6,

        /// <summary>
        /// Sprite 7.
        /// </summary>
        [Description("Sprite 7")]
        Sprite7 = 1 << 7,
    }

    /// <summary>
    /// A colour register: only four bits exist, the others read 1.
    /// </summary>
    [Flags]
    public enum VicColorBits : byte
    {
        /// <summary>
        /// Colour number, 0 to 15 (0 black, 1 white, 2 red, 3 cyan, 4 purple, 5 green, 6 blue, 7 yellow).
        /// </summary>
        [Description("Colour number, 0 to 15 (0 black, 1 white, 2 red, 3 cyan, 4 purple, 5 green, 6 blue, 7 yellow)")]
        Color = 0x0F,
    }
}

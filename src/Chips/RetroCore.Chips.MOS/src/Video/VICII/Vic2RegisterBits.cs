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
    public enum Vic2MemoryPointerBits : byte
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
    public enum Vic2InterruptEnableBits : byte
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
    public enum Vic2SpriteBits : byte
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
    public enum Vic2ColorBits : byte
    {
        /// <summary>
        /// Colour number, 0 to 15 (0 black, 1 white, 2 red, 3 cyan, 4 purple, 5 green, 6 blue, 7 yellow).
        /// </summary>
        [Description("Colour number, 0 to 15 (0 black, 1 white, 2 red, 3 cyan, 4 purple, 5 green, 6 blue, 7 yellow)")]
        Color = 0x0F,
    }

    /// <summary>
    /// Bit layout of control register 1 (<c>$D011</c>, <see cref="Vic2Register.SCROLY_ctrl_1"/>).
    /// </summary>
    [Flags]
    public enum Vic2Control1Bits : byte
    {
        /// <summary>
        /// Row select — 25 rows when set, 24 when clear.
        /// </summary>
        [Description("Screen height: 1 = 25 rows, 0 = 24 rows")]
        RSEL = 1 << 3,

        /// <summary>
        /// Display enable.
        /// </summary>
        [Description("Screen on (0 = only the border colour)")]
        DEN = 1 << 4,

        /// <summary>
        /// Bitmap mode.
        /// </summary>
        [Description("Bitmap mode")]
        BMM = 1 << 5,

        /// <summary>
        /// Extended colour mode.
        /// </summary>
        [Description("Extended colour mode")]
        ECM = 1 << 6,

        /// <summary>
        /// Raster-compare MSB (bit 8 of the compare value).
        /// </summary>
        [Description("Bit 8 of the raster line; written, bit 8 of the line that asks for an interrupt")]
        RST8 = 1 << 7,

        /// <summary>
        /// Vertical scroll, 0 to 7 lines.
        /// </summary>
        [Description("Vertical scroll, 0 to 7 lines")]
        YSCROLL = 0x07,
    }

    /// <summary>
    /// Bit layout of control register 2 (<c>$D016</c>, <see cref="Vic2Register.SCROLX_ctrl_2"/>).
    /// </summary>
    [Flags]
    public enum Vic2Control2Bits : byte
    {
        /// <summary>
        /// Column select — 40 columns when set, 38 when clear.
        /// </summary>
        [Description("Screen width: 1 = 40 columns, 0 = 38 columns")]
        CSEL = 1 << 3,

        /// <summary>
        /// Multicolour mode.
        /// </summary>
        [Description("Multicolour mode")]
        MCM = 1 << 4,

        /// <summary>
        /// Reset (unused on production silicon).
        /// </summary>
        [Description("No effect on these chips (it stopped the first VIC-II)")]
        RES = 1 << 5,

        /// <summary>
        /// Horizontal scroll, 0 to 7 dots.
        /// </summary>
        [Description("Horizontal scroll, 0 to 7 dots")]
        XSCROLL = 0x07,
    }

    /// <summary>
    /// Bit layout of the interrupt latch / mask (<c>$D019/$D01A</c>).
    /// </summary>
    [Flags]
    public enum Vic2InterruptBits : byte
    {
        /// <summary>
        /// Raster-compare interrupt.
        /// </summary>
        [Description("The raster line has reached the line set in $D012 and $D011")]
        RST = 1 << 0,

        /// <summary>
        /// Sprite-to-background (mob/data) collision interrupt.
        /// </summary>
        [Description("A sprite touched the foreground of the screen")]
        MBC = 1 << 1,

        /// <summary>
        /// Sprite-to-sprite (mob/mob) collision interrupt.
        /// </summary>
        [Description("Two sprites touched")]
        MMC = 1 << 2,

        /// <summary>
        /// Light-pen interrupt.
        /// </summary>
        [Description("The light pen saw the beam")]
        LP = 1 << 3,

        /// <summary>
        /// Main IRQ flag (set when any enabled source is pending). Latch only.
        /// </summary>
        [Description("The interrupt line to the processor is pulled")]
        IRQ = 1 << 7
    }
}

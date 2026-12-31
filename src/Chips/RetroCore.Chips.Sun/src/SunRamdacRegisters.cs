//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Brooktree Product Databook 1991, Bt451/457/458, "Internal Registers": command, read mask, blink mask, test and control/test register
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Registers inside the colour chip; the values 0 to 255 of its address port lead to them.
    /// </summary>
    public enum SunRamdacRegister
    {
        /// <summary>
        /// Which bits of a pixel are used, one bit each.
        /// </summary>
        [Description("Which bits of a pixel are used, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadMask = 4,

        /// <summary>
        /// Which bits of a pixel blink, one bit each.
        /// </summary>
        [Description("Which bits of a pixel blink, one bit each")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BlinkMask = 5,

        /// <summary>
        /// Settings of the colour chip.
        /// </summary>
        [Description("Settings of the colour chip")]
        [ChipRegisterBits(typeof(SunRamdacCommandBits), Access = RegisterAccess.ReadOnly)]
        Command = 6,

        /// <summary>
        /// Test register; on the Bt457 it also picks the colour the chip makes.
        /// </summary>
        [Description("Test register; on the Bt457 it also picks the colour the chip makes")]
        [ChipRegisterBits(typeof(SunRamdacTestBits), Access = RegisterAccess.ReadOnly)]
        Test = 7,
    }

    /// <summary>
    /// Bits of the command register.
    /// </summary>
    [Flags]
    public enum SunRamdacCommandBits : byte
    {
        /// <summary>
        /// Overlay input 0 is used.
        /// </summary>
        [Description("Overlay input 0 is used")]
        Overlay0On = 1 << 0,

        /// <summary>
        /// Overlay input 1 is used.
        /// </summary>
        [Description("Overlay input 1 is used")]
        Overlay1On = 1 << 1,

        /// <summary>
        /// Overlay input 0 blinks.
        /// </summary>
        [Description("Overlay input 0 blinks")]
        Overlay0Blink = 1 << 2,

        /// <summary>
        /// Overlay input 1 blinks.
        /// </summary>
        [Description("Overlay input 1 blinks")]
        Overlay1Blink = 1 << 3,

        /// <summary>
        /// Blinking, frames on and off: 0 = 16/48, 1 = 16/16, 2 = 32/32, 3 = 64/64.
        /// </summary>
        [Description("Blinking, frames on and off: 0 = 16/48, 1 = 16/16, 2 = 32/32, 3 = 64/64")]
        BlinkRate = 0x30,

        /// <summary>
        /// Without overlay: 1 = colour table, 0 = overlay colour 0.
        /// </summary>
        [Description("Without overlay: 1 = colour table, 0 = overlay colour 0")]
        PaletteOn = 1 << 6,

        /// <summary>
        /// Pixels taken at once: 1 = five, 0 = four.
        /// </summary>
        [Description("Pixels taken at once: 1 = five, 0 = four")]
        Multiplex5 = 1 << 7,
    }

    /// <summary>
    /// Bits of the test register.
    /// </summary>
    [Flags]
    public enum SunRamdacTestBits : byte
    {
        /// <summary>
        /// Red is picked.
        /// </summary>
        [Description("Red is picked")]
        Red = 1 << 0,

        /// <summary>
        /// Green is picked.
        /// </summary>
        [Description("Green is picked")]
        Green = 1 << 1,

        /// <summary>
        /// Blue is picked.
        /// </summary>
        [Description("Blue is picked")]
        Blue = 1 << 2,

        /// <summary>
        /// Shows the low half of the colour, not the high half.
        /// </summary>
        [Description("Shows the low half of the colour, not the high half")]
        LowHalf = 1 << 3,

        /// <summary>
        /// Four bits of the colour on the output; not modelled.
        /// </summary>
        [Description("Four bits of the colour on the output; not modelled")]
        Colour = 0xF0,
    }
}

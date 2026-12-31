//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun P4 Bus Specification 1.0, 10 July 1987, "P4 Register" and the register tables of the monochrome and colour devices
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The register every P4 card has.
    /// </summary>
    public enum SunP4Register
    {
        /// <summary>
        /// What the card is, and its picture and interrupt.
        /// </summary>
        [Description("What the card is, and its picture and interrupt")]
        [ChipRegisterBits(typeof(SunP4ControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 0,
    }

    /// <summary>
    /// Bits of the P4 register.
    /// </summary>
    [Flags]
    public enum SunP4ControlBits : uint
    {
        /// <summary>
        /// First half of the vertical retrace; here it reads back as written.
        /// </summary>
        [Description("First half of the vertical retrace; here it reads back as written")]
        FirstHalf = 1u << 0,

        /// <summary>
        /// The start of the vertical retrace interrupts.
        /// </summary>
        [Description("The start of the vertical retrace interrupts")]
        InterruptEnable = 1u << 1,

        /// <summary>
        /// An interrupt waits; write a 1 to clear it.
        /// </summary>
        [Description("An interrupt waits; write a 1 to clear it")]
        Interrupt = 1u << 2,

        /// <summary>
        /// The picture is shown.
        /// </summary>
        [Description("The picture is shown")]
        VideoEnable = 1u << 5,

        /// <summary>
        /// Size of the picture: 1 = 1152 x 900.
        /// </summary>
        [Description("Size of the picture: 1 = 1152 x 900")]
        Size = 0x0F000000u,

        /// <summary>
        /// Kind of card: 0 = black and white, 4 = colour, 6 = GX.
        /// </summary>
        [Description("Kind of card: 0 = black and white, 4 = colour, 6 = GX")]
        Type = 0xF0000000u,
    }

    /// <summary>
    /// The four ports of the colour chip.
    /// </summary>
    public enum SunCgFourDacPort
    {
        /// <summary>
        /// Number of the colour or register that is reached; a read starts again at red.
        /// </summary>
        [Description("Number of the colour or register that is reached; a read starts again at red")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Address = 0x0,

        /// <summary>
        /// Red, green and blue of a colour, in turn; every read moves on.
        /// </summary>
        [Description("Red, green and blue of a colour, in turn; every read moves on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Palette = 0x4,

        /// <summary>
        /// The register that the address port names, 4 to 7.
        /// </summary>
        [Description("The register that the address port names, 4 to 7")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Control = 0x8,

        /// <summary>
        /// Red, green and blue of an overlay colour, in turn; every read moves on.
        /// </summary>
        [Description("Red, green and blue of an overlay colour, in turn; every read moves on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Overlay = 0xC,
    }

    /// <summary>
    /// The four ports of the three colour chips, all three in one word.
    /// </summary>
    public enum SunCgEightDacPort
    {
        /// <summary>
        /// Number of the colour or register that is reached; a read starts again at red.
        /// </summary>
        [Description("Number of the colour or register that is reached; a read starts again at red")]
        [ChipRegisterBits(typeof(SunCgEightColourBits), Access = RegisterAccess.ReadHasSideEffects)]
        Address = 0x0,

        /// <summary>
        /// One colour of the colour tables; every read moves on.
        /// </summary>
        [Description("One colour of the colour tables; every read moves on")]
        [ChipRegisterBits(typeof(SunCgEightColourBits), Access = RegisterAccess.ReadHasSideEffects)]
        Palette = 0x4,

        /// <summary>
        /// The register that the address port names, 4 to 7.
        /// </summary>
        [Description("The register that the address port names, 4 to 7")]
        [ChipRegisterBits(typeof(SunCgEightColourBits), Access = RegisterAccess.ReadWrite)]
        Control = 0x8,

        /// <summary>
        /// One overlay colour; every read moves on.
        /// </summary>
        [Description("One overlay colour; every read moves on")]
        [ChipRegisterBits(typeof(SunCgEightColourBits), Access = RegisterAccess.ReadHasSideEffects)]
        Overlay = 0xC,
    }

    /// <summary>
    /// The three colour chips in one word.
    /// </summary>
    [Flags]
    public enum SunCgEightColourBits : uint
    {
        /// <summary>
        /// Byte of the red chip.
        /// </summary>
        [Description("Byte of the red chip")]
        Red = 0x000000FFu,

        /// <summary>
        /// Byte of the green chip.
        /// </summary>
        [Description("Byte of the green chip")]
        Green = 0x0000FF00u,

        /// <summary>
        /// Byte of the blue chip.
        /// </summary>
        [Description("Byte of the blue chip")]
        Blue = 0x00FF0000u,
    }
}

//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The two write only registers of the Video ULA, as offsets from $FE20.
    /// </summary>
    /// <remarks>
    /// Advanced User Guide for the BBC Microcomputer, chapter 19, pages 377 to 383.
    /// </remarks>
    public enum BbcVideoUlaRegister
    {
        /// <summary>
        /// Speed, columns, teletext, cursor width, flash. Write only; shows the value last written.
        /// </summary>
        [Description("Speed, columns, teletext, cursor width, flash. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(BbcVideoUlaControlBits))]
        Control = 0x00,

        /// <summary>
        /// Sets one entry of the palette. Write only; shows the value last written.
        /// </summary>
        [Description("Sets one entry of the palette. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(BbcVideoUlaPaletteBits))]
        Palette = 0x01,
    }

    /// <summary>
    /// The 16 palette entries inside the Video ULA.
    /// </summary>
    public enum BbcVideoUlaPaletteEntry
    {
        /// <summary>
        /// Logical colour 0: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 0: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color0 = 0x00,

        /// <summary>
        /// Logical colour 1: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 1: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color1 = 0x01,

        /// <summary>
        /// Logical colour 2: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 2: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color2 = 0x02,

        /// <summary>
        /// Logical colour 3: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 3: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color3 = 0x03,

        /// <summary>
        /// Logical colour 4: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 4: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color4 = 0x04,

        /// <summary>
        /// Logical colour 5: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 5: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color5 = 0x05,

        /// <summary>
        /// Logical colour 6: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 6: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color6 = 0x06,

        /// <summary>
        /// Logical colour 7: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 7: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color7 = 0x07,

        /// <summary>
        /// Logical colour 8: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 8: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color8 = 0x08,

        /// <summary>
        /// Logical colour 9: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 9: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color9 = 0x09,

        /// <summary>
        /// Logical colour 10: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 10: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color10 = 0x0A,

        /// <summary>
        /// Logical colour 11: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 11: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color11 = 0x0B,

        /// <summary>
        /// Logical colour 12: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 12: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color12 = 0x0C,

        /// <summary>
        /// Logical colour 13: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 13: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color13 = 0x0D,

        /// <summary>
        /// Logical colour 14: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 14: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color14 = 0x0E,

        /// <summary>
        /// Logical colour 15: the colour on the screen, turned round.
        /// </summary>
        [Description("Logical colour 15: the colour on the screen, turned round")]
        [ChipRegisterBits(typeof(BbcVideoUlaEntryBits))]
        Color15 = 0x0F,
    }

    /// <summary>
    /// $FE20.
    /// </summary>
    [Flags]
    public enum BbcVideoUlaControlBits : byte
    {
        /// <summary>
        /// Which of the two flash colours is shown now.
        /// </summary>
        [Description("Which of the two flash colours is shown now")]
        FlashColor = 1 << 0,

        /// <summary>
        /// Picture comes from the teletext chip.
        /// </summary>
        [Description("Picture comes from the teletext chip")]
        Teletext = 1 << 1,

        /// <summary>
        /// Characters on a line: 0 = 10, 1 = 20, 2 = 40, 3 = 80.
        /// </summary>
        [Description("Characters on a line: 0 = 10, 1 = 20, 2 = 40, 3 = 80")]
        Columns = 0x0C,

        /// <summary>
        /// 6845 clock: 1 = 2 MHz (modes 0 to 3), 0 = 1 MHz.
        /// </summary>
        [Description("6845 clock: 1 = 2 MHz (modes 0 to 3), 0 = 1 MHz")]
        FastClock = 1 << 4,

        /// <summary>
        /// Which parts of the cursor are shown.
        /// </summary>
        [Description("Which parts of the cursor are shown")]
        CursorWidth = 0xE0,
    }

    /// <summary>
    /// $FE21.
    /// </summary>
    [Flags]
    public enum BbcVideoUlaPaletteBits : byte
    {
        /// <summary>
        /// Red: 0 = on.
        /// </summary>
        [Description("Red: 0 = on")]
        NotRed = 1 << 0,

        /// <summary>
        /// Green: 0 = on.
        /// </summary>
        [Description("Green: 0 = on")]
        NotGreen = 1 << 1,

        /// <summary>
        /// Blue: 0 = on.
        /// </summary>
        [Description("Blue: 0 = on")]
        NotBlue = 1 << 2,

        /// <summary>
        /// The colour flashes.
        /// </summary>
        [Description("The colour flashes")]
        Flash = 1 << 3,

        /// <summary>
        /// Which entry is set.
        /// </summary>
        [Description("Which entry is set")]
        LogicalColor = 0xF0,
    }

    /// <summary>
    /// One palette entry.
    /// </summary>
    [Flags]
    public enum BbcVideoUlaEntryBits : byte
    {
        /// <summary>
        /// Red: 0 = on.
        /// </summary>
        [Description("Red: 0 = on")]
        NotRed = 1 << 0,

        /// <summary>
        /// Green: 0 = on.
        /// </summary>
        [Description("Green: 0 = on")]
        NotGreen = 1 << 1,

        /// <summary>
        /// Blue: 0 = on.
        /// </summary>
        [Description("Blue: 0 = on")]
        NotBlue = 1 << 2,

        /// <summary>
        /// The colour flashes.
        /// </summary>
        [Description("The colour flashes")]
        Flash = 1 << 3,
    }
}

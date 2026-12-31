//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// What the memory controller of the Commodore LCD holds. It cannot be read by a program.
    /// </summary>
    /// <remarks>
    /// Commodore LCD schematics and memory controller specification, as named in CommodoreLcdMmu.
    /// </remarks>
    public enum CommodoreLcdMmuRegister
    {
        /// <summary>
        /// Memory map in force.
        /// </summary>
        [Description("Memory map in force")]
        [ChipRegisterBits(typeof(CommodoreLcdMmuModeBits))]
        Mode = 0x00,

        /// <summary>
        /// Memory map that was saved.
        /// </summary>
        [Description("Memory map that was saved")]
        [ChipRegisterBits(typeof(CommodoreLcdMmuModeBits))]
        SavedMode = 0x01,

        /// <summary>
        /// Moves the window at $1000, in steps of 1 KB.
        /// </summary>
        [Description("Moves the window at $1000, in steps of 1 KB")]
        Offset1 = 0x02,

        /// <summary>
        /// Moves the window at $4000, in steps of 1 KB.
        /// </summary>
        [Description("Moves the window at $4000, in steps of 1 KB")]
        Offset2 = 0x03,

        /// <summary>
        /// Moves the window at $8000, in steps of 1 KB.
        /// </summary>
        [Description("Moves the window at $8000, in steps of 1 KB")]
        Offset3 = 0x04,

        /// <summary>
        /// Moves the window at $C000, in steps of 1 KB.
        /// </summary>
        [Description("Moves the window at $C000, in steps of 1 KB")]
        Offset4 = 0x05,

        /// <summary>
        /// Moves the window at $4000 while the KERNAL runs, in steps of 1 KB.
        /// </summary>
        [Description("Moves the window at $4000 while the KERNAL runs, in steps of 1 KB")]
        Offset5 = 0x06,
    }

    /// <summary>
    /// A memory map.
    /// </summary>
    [Flags]
    public enum CommodoreLcdMmuModeBits : byte
    {
        /// <summary>
        /// 0 = KERNAL, 1 = program, 2 = RAM, 3 = test.
        /// </summary>
        [Description("0 = KERNAL, 1 = program, 2 = RAM, 3 = test")]
        Mode = 0x03,
    }

    /// <summary>
    /// The four registers of the display, written through $FF80 to $FF83.
    /// </summary>
    public enum CommodoreLcdDisplayRegister
    {
        /// <summary>
        /// First column of the text. Write only; shows the value last written.
        /// </summary>
        [Description("First column of the text. Write only; shows the value last written")]
        ScrollX = 0x00,

        /// <summary>
        /// Start of the screen in memory, steps of 128 bytes. Write only; shows the value last written.
        /// </summary>
        [Description("Start of the screen in memory, steps of 128 bytes. Write only; shows the value last written")]
        ScrollY = 0x01,

        /// <summary>
        /// Text or graphics, and the character set. Write only; shows the value last written.
        /// </summary>
        [Description("Text or graphics, and the character set. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(CommodoreLcdDisplayModeBits))]
        Mode = 0x02,

        /// <summary>
        /// Width of a character. Write only; shows the value last written.
        /// </summary>
        [Description("Width of a character. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(CommodoreLcdDisplaySizeBits))]
        Size = 0x03,
    }

    /// <summary>
    /// $FF82.
    /// </summary>
    [Flags]
    public enum CommodoreLcdDisplayModeBits : byte
    {
        /// <summary>
        /// Second character set.
        /// </summary>
        [Description("Second character set")]
        SecondFont = 1 << 0,

        /// <summary>
        /// Graphics (0 = text).
        /// </summary>
        [Description("Graphics (0 = text)")]
        Graphics = 1 << 1,
    }

    /// <summary>
    /// $FF83.
    /// </summary>
    [Flags]
    public enum CommodoreLcdDisplaySizeBits : byte
    {
        /// <summary>
        /// Characters 8 dots wide, 60 on a line (0 = 6 dots, 80).
        /// </summary>
        [Description("Characters 8 dots wide, 60 on a line (0 = 6 dots, 80)")]
        Wide = 1 << 2,
    }
}
